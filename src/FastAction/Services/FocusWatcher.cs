using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace FastAction.Services;

/// <summary>
/// Reports when the user leaves a window. Windows sends "deactivated" only once and sometimes too
/// early to act on (while dragging, or for a menu of our own), so keep looking until it's clear.
/// </summary>
public sealed class FocusWatcher
{
    private readonly IntPtr _hwnd;
    private readonly Func<bool> _isBusy;
    private readonly Action<bool> _left;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    /// <param name="window">The window to watch.</param>
    /// <param name="isBusy">While true, wait before deciding.</param>
    /// <param name="left">Called with true for another app, or false for another window of this app.</param>
    public FocusWatcher(Window window, Func<bool> isBusy, Action<bool> left)
    {
        _hwnd = WindowNative.GetWindowHandle(window);
        _isBusy = isBusy;
        _left = left;
        _timer.Tick += (_, _) => Check();
        window.Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        };
    }

    public void Stop() => _timer.Stop();

    private void Check()
    {
        var foreground = GetForegroundWindow();
        // Zero: Windows is still switching.
        if (foreground == IntPtr.Zero || foreground == _hwnd || _isBusy())
        {
            return;
        }

        _ = GetWindowThreadProcessId(foreground, out var processId);
        var otherApp = processId != (uint)Environment.ProcessId;
        if (otherApp)
        {
            _timer.Stop();
        }

        _left(otherApp);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
