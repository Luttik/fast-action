using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace FastAction.Services;

/// <summary>
/// Reports when the user moves from a window to another app. Looks at the foreground window instead of
/// using Window.Activated, because that event doesn't always come after a window is hidden and shown again.
/// </summary>
public sealed class FocusWatcher
{
    private readonly IntPtr _hwnd;
    private readonly Func<bool> _isBusy;
    private readonly Action _left;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool _hadFocus;

    /// <param name="window">The window to watch.</param>
    /// <param name="isBusy">While true, wait before deciding.</param>
    /// <param name="left">Called once when another app has the focus.</param>
    public FocusWatcher(Window window, Func<bool> isBusy, Action left)
    {
        _hwnd = WindowNative.GetWindowHandle(window);
        _isBusy = isBusy;
        _left = left;
        _timer.Tick += (_, _) => Check();
    }

    /// <summary>Call when the window is shown.</summary>
    public void Start()
    {
        _hadFocus = false;
        _timer.Start();
    }

    /// <summary>Call when the window is hidden.</summary>
    public void Stop() => _timer.Stop();

    private void Check()
    {
        // Windows can end the app at sign-out too: then the window disappears without a call to Stop.
        if (!IsWindowVisible(_hwnd))
        {
            Stop();
            return;
        }

        var foreground = GetForegroundWindow();
        if (foreground == _hwnd)
        {
            _hadFocus = true;
            return;
        }

        // Zero: Windows is still switching.
        if (!_hadFocus || foreground == IntPtr.Zero || _isBusy())
        {
            return;
        }

        // Our own tray menu or file picker doesn't count as leaving.
        _ = GetWindowThreadProcessId(foreground, out var processId);
        if (processId != (uint)Environment.ProcessId)
        {
            Stop();
            _left();
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
