using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FastAction.Services;

/// <summary>One entry in the tray context menu. Use <see cref="Separator"/> for a divider.</summary>
public sealed class TrayMenuItem
{
    public TrayMenuItem(string text, Action onClick)
    {
        Text = text;
        OnClick = onClick;
    }

    private TrayMenuItem()
    {
        Text = string.Empty;
        IsSeparator = true;
    }

    public static TrayMenuItem Separator => new();

    public string Text { get; }

    public Action? OnClick { get; }

    public bool IsChecked { get; set; }

    public bool IsSeparator { get; }
}

/// <summary>
/// Notification-area icon built directly on Shell_NotifyIcon, with a native popup menu
/// and balloon notifications. Must be created and used on the UI thread.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = WmApp + 1;
    private const uint IconId = 1;

    private static int _instanceCount;

    private readonly WndProc _wndProc;
    private readonly string _className;
    private readonly IntPtr _hInstance;
    private readonly uint _taskbarCreatedMessage;
    private readonly string _toolTip;
    private IntPtr _hwnd;
    private IntPtr _hIcon;
    private bool _ownsIcon;
    private bool _disposed;

    public TrayIcon(string iconPath, string toolTip, IReadOnlyList<TrayMenuItem> menuItems)
    {
        _toolTip = toolTip;
        MenuItems = menuItems;
        _wndProc = WindowProc;
        _hInstance = GetModuleHandle(null);
        _className = $"FastAction.TrayIcon.{Environment.ProcessId}.{Interlocked.Increment(ref _instanceCount)}";
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

        var windowClass = new WndClassEx
        {
            CbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            HInstance = _hInstance,
            LpszClassName = _className,
        };
        if (RegisterClassEx(ref windowClass) == 0)
        {
            throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastWin32Error()}");
        }

        _hwnd = CreateWindowEx(0, _className, string.Empty, 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, _hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
        }

        LoadIcon(iconPath);
        AddIcon();
    }

    /// <summary>Raised on left click (or keyboard selection) of the tray icon.</summary>
    public event EventHandler? Activated;

    public IReadOnlyList<TrayMenuItem> MenuItems { get; }

    public void ShowNotification(string title, string message)
    {
        var data = CreateData(NifInfo);
        data.SzInfoTitle = Truncate(title, 63);
        data.SzInfo = Truncate(message, 255);
        data.DwInfoFlags = NiifInfo;
        Shell_NotifyIcon(NimModify, ref data);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var data = CreateData(0);
        Shell_NotifyIcon(NimDelete, ref data);

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        UnregisterClass(_className, _hInstance);

        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
        }

        _hIcon = IntPtr.Zero;
    }

    private void LoadIcon(string iconPath)
    {
        var size = GetSystemMetrics(SmCxSmIcon);
        _hIcon = File.Exists(iconPath)
            ? LoadImage(IntPtr.Zero, iconPath, ImageIcon, size, size, LrLoadFromFile)
            : IntPtr.Zero;
        _ownsIcon = _hIcon != IntPtr.Zero;
        if (!_ownsIcon)
        {
            Debug.WriteLine($"Tray icon '{iconPath}' could not be loaded; using default.");
            _hIcon = LoadIconW(IntPtr.Zero, IdiApplication);
        }
    }

    private void AddIcon()
    {
        var data = CreateData(NifMessage | NifIcon | NifTip | NifShowTip);
        data.UCallbackMessage = CallbackMessage;
        data.HIcon = _hIcon;
        data.SzTip = Truncate(_toolTip, 127);
        if (!Shell_NotifyIcon(NimAdd, ref data))
        {
            Debug.WriteLine("Shell_NotifyIcon(NIM_ADD) failed.");
            return;
        }

        data.UVersion = NotifyIconVersion4;
        Shell_NotifyIcon(NimSetVersion, ref data);
    }

    private NotifyIconData CreateData(uint flags) => new()
    {
        CbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
        HWnd = _hwnd,
        UId = IconId,
        UFlags = flags,
        SzTip = string.Empty,
        SzInfo = string.Empty,
        SzInfoTitle = string.Empty,
    };

    private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == CallbackMessage)
        {
            // NOTIFYICON_VERSION_4: LOWORD(lParam) is the event, wParam holds the anchor point.
            switch ((uint)(lParam.ToInt64() & 0xFFFF))
            {
                case NinSelect:
                case NinKeySelect:
                    Activated?.Invoke(this, EventArgs.Empty);
                    break;
                case WmContextMenu:
                    var x = (short)(wParam.ToInt64() & 0xFFFF);
                    var y = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                    ShowMenu(x, y);
                    break;
            }

            return IntPtr.Zero;
        }

        if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            // Explorer restarted; the notification area forgot our icon.
            AddIcon();
            return IntPtr.Zero;
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            for (var i = 0; i < MenuItems.Count; i++)
            {
                var item = MenuItems[i];
                if (item.IsSeparator)
                {
                    AppendMenu(menu, MfSeparator, UIntPtr.Zero, null);
                    continue;
                }

                var flags = MfString | (item.IsChecked ? MfChecked : 0);
                AppendMenu(menu, flags, (UIntPtr)(uint)(i + 1), item.Text);
            }

            // Without foreground activation the menu won't close when clicking elsewhere.
            SetForegroundWindow(_hwnd);
            var command = TrackPopupMenuEx(
                menu,
                TpmReturnCmd | TpmRightButton | TpmNoNotify | GetMenuAlignment(),
                x,
                y,
                _hwnd,
                IntPtr.Zero);
            PostMessage(_hwnd, WmNull, IntPtr.Zero, IntPtr.Zero);

            if (command > 0 && command <= MenuItems.Count)
            {
                MenuItems[command - 1].OnClick?.Invoke();
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static uint GetMenuAlignment() =>
        GetSystemMetrics(SmMenuDropAlignment) != 0 ? TpmRightAlign : TpmLeftAlign;

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private const uint WmNull = 0x0000;
    private const uint WmContextMenu = 0x007B;
    private const uint WmUser = 0x0400;
    private const uint WmApp = 0x8000;
    private const uint NinSelect = WmUser;
    private const uint NinKeySelect = WmUser + 1;

    private const uint NimAdd = 0x0;
    private const uint NimModify = 0x1;
    private const uint NimDelete = 0x2;
    private const uint NimSetVersion = 0x4;
    private const uint NifMessage = 0x01;
    private const uint NifIcon = 0x02;
    private const uint NifTip = 0x04;
    private const uint NifInfo = 0x10;
    private const uint NifShowTip = 0x80;
    private const uint NiifInfo = 0x1;
    private const uint NotifyIconVersion4 = 4;

    private const uint MfString = 0x0000;
    private const uint MfChecked = 0x0008;
    private const uint MfSeparator = 0x0800;
    private const uint TpmLeftAlign = 0x0000;
    private const uint TpmRightAlign = 0x0008;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmNoNotify = 0x0080;
    private const uint TpmReturnCmd = 0x0100;

    private const int SmCxSmIcon = 49;
    private const int SmMenuDropAlignment = 40;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x10;
    private static readonly IntPtr IdiApplication = 32512;
    private static readonly IntPtr HwndMessage = -3;

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint CbSize;
        public uint Style;
        public IntPtr LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public IntPtr HInstance;
        public IntPtr HIcon;
        public IntPtr HCursor;
        public IntPtr HbrBackground;
        public string? LpszMenuName;
        public string LpszClassName;
        public IntPtr HIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint CbSize;
        public IntPtr HWnd;
        public uint UId;
        public uint UFlags;
        public uint UCallbackMessage;
        public IntPtr HIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string SzTip;
        public uint DwState;
        public uint DwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string SzInfo;
        public uint UVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string SzInfoTitle;
        public uint DwInfoFlags;
        public Guid GuidItem;
        public IntPtr HBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegisterClassExW")]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "UnregisterClassW")]
    private static extern bool UnregisterClass(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateWindowExW")]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadImageW")]
    private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIdNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
