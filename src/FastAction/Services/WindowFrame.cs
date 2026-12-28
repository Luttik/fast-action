using System.Runtime.InteropServices;

namespace FastAction.Services;

/// <summary>Replaces the classic Windows frame of a borderless window with a soft, themed outline.</summary>
public static class WindowFrame
{
    private const uint WmSize = 0x0005;
    private const uint WmNcCalcSize = 0x0083;
    private const uint WmNcPaint = 0x0085;
    private const uint WmNcActivate = 0x0086;

    // SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED
    private const uint RefreshFrame = 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020;

    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmCornerRound = 2;
    private const int CornerRadius = 8;
    private static readonly bool WindowsRoundsCorners = Environment.OSVersion.Version.Build >= 22000;

    // COLORREF, 0x00BBGGRR
    private const int DarkOutline = 0x003D3D3D;
    private const int LightOutline = 0x00D6D6D6;

    // Kept in a field so the garbage collector doesn't free it while Windows still calls it.
    private static readonly SubclassProc FramelessProc = HandleFrameMessages;

    /// <summary>
    /// SetBorderAndTitleBar(false, false) leaves WS_DLGFRAME on a window that can't be resized, and
    /// puts it back when removed. Windows then draws a white 3D edge that also takes space away from
    /// the content. So keep the style, but tell Windows that the content covers the whole window.
    /// </summary>
    public static void Remove(IntPtr hwnd)
    {
        _ = SetWindowSubclass(hwnd, FramelessProc, 1, IntPtr.Zero);
        _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, RefreshFrame);
    }

    private static IntPtr HandleFrameMessages(
        IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, IntPtr data) => message switch
        {
            WmNcCalcSize when wParam != IntPtr.Zero => IntPtr.Zero,
            WmNcPaint => IntPtr.Zero,
            // -1: update the active state without repainting the frame.
            WmNcActivate => DefSubclassProc(hwnd, message, wParam, new IntPtr(-1)),
            WmSize when !WindowsRoundsCorners => RoundCorners(hwnd, message, wParam, lParam),
            _ => DefSubclassProc(hwnd, message, wParam, lParam),
        };

    /// <summary>Windows 10 can't round a window itself, so cut the corners off.</summary>
    private static IntPtr RoundCorners(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        var size = lParam.ToInt64();
        var width = (int)(size & 0xFFFF);
        var height = (int)((size >> 16) & 0xFFFF);
        var diameter = (int)(2 * CornerRadius * GetDpiForWindow(hwnd) / 96);
        if (width > 0 && height > 0)
        {
            // Windows owns the region from here on.
            _ = SetWindowRgn(hwnd, CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter), true);
        }

        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    /// <summary>Rounded corners, shadow and outline. Windows 10 ignores these; see <see cref="RoundCorners"/>.</summary>
    public static void ApplyOutline(IntPtr hwnd, bool dark)
    {
        var corner = DwmCornerRound;
        _ = DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref corner, sizeof(int));
        var color = dark ? DarkOutline : LightOutline;
        _ = DwmSetWindowAttribute(hwnd, DwmBorderColor, ref color, sizeof(int));
    }

    private delegate IntPtr SubclassProc(
        IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc callback, nuint id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
