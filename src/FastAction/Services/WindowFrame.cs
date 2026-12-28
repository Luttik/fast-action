using System.Runtime.InteropServices;

namespace FastAction.Services;

/// <summary>Replaces the classic Windows frame of a borderless window with a soft, themed outline.</summary>
public static class WindowFrame
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;

    // WS_BORDER | WS_DLGFRAME | WS_THICKFRAME
    private const int FrameStyles = 0x00800000 | 0x00400000 | 0x00040000;

    // WS_EX_DLGMODALFRAME | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE
    private const int FrameExStyles = 0x00000001 | 0x00000100 | 0x00000200 | 0x00020000;

    // SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED
    private const uint RefreshFrame = 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020;

    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmCornerRound = 2;

    // COLORREF, 0x00BBGGRR
    private const int DarkOutline = 0x003D3D3D;
    private const int LightOutline = 0x00D6D6D6;

    /// <summary>
    /// SetBorderAndTitleBar(false, false) leaves WS_DLGFRAME on a window that can't be resized.
    /// Windows then draws a white 3D edge, which also takes space away from the content.
    /// </summary>
    public static void Remove(IntPtr hwnd)
    {
        var style = GetWindowLong(hwnd, GwlStyle);
        var exStyle = GetWindowLong(hwnd, GwlExStyle);
        if ((style & FrameStyles) == 0 && (exStyle & FrameExStyles) == 0)
        {
            return;
        }

        _ = SetWindowLong(hwnd, GwlStyle, style & ~FrameStyles);
        _ = SetWindowLong(hwnd, GwlExStyle, exStyle & ~FrameExStyles);
        _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, RefreshFrame);
    }

    /// <summary>Rounded corners, shadow and outline. Windows 10 ignores these.</summary>
    public static void ApplyOutline(IntPtr hwnd, bool dark)
    {
        var corner = DwmCornerRound;
        _ = DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref corner, sizeof(int));
        var color = dark ? DarkOutline : LightOutline;
        _ = DwmSetWindowAttribute(hwnd, DwmBorderColor, ref color, sizeof(int));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
