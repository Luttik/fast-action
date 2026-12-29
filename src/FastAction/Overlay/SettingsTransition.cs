using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI.ViewManagement;

namespace FastAction.Overlay;

/// <summary>
/// Slides the settings open and closed. The window and the settings card grow together, so the tiles
/// glide along instead of jumping.
/// </summary>
internal sealed class SettingsTransition(
    AppWindow window, Border pane, FrameworkElement content, ScrollViewer scroller, Action moved)
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(180);

    private readonly Thickness _margin = pane.Margin;
    private readonly UISettings _uiSettings = new();
    private readonly Stopwatch _clock = new();
    private RectInt32 _from;
    private RectInt32 _to;
    private double _revealFrom;
    private double _reveal;
    private double _paneHeight;
    private double _contentWidth;
    private bool _opening;

    public bool IsRunning { get; private set; }

    /// <summary>Follows "Animation effects" in the Windows settings.</summary>
    public bool IsEnabled => _uiSettings.AnimationsEnabled;

    /// <param name="opening">False when the settings close.</param>
    /// <param name="to">Where the window ends up.</param>
    /// <param name="paneWidth">Final width of the card in DIPs, so its contents don't reflow on the way.</param>
    /// <param name="paneHeight">Full height of the card in DIPs.</param>
    public void Start(bool opening, RectInt32 to, double paneWidth, double paneHeight)
    {
        // Turning around halfway continues from there.
        _revealFrom = IsRunning ? _reveal : opening ? 0 : 1;
        _reveal = _revealFrom;
        _opening = opening;
        _from = new RectInt32(window.Position.X, window.Position.Y, window.Size.Width, window.Size.Height);
        _to = to;
        _paneHeight = paneHeight;
        _contentWidth = Math.Max(
            0,
            paneWidth - pane.Padding.Left - pane.Padding.Right - pane.BorderThickness.Left - pane.BorderThickness.Right);
        _clock.Reset();
        pane.Visibility = Visibility.Visible;
        if (!IsRunning)
        {
            IsRunning = true;
            CompositionTarget.Rendering += OnRendering;
        }

        Apply();
    }

    /// <summary>The final size turned out different while running.</summary>
    public void Retarget(RectInt32 to)
    {
        _to = to;
        Apply();
    }

    /// <summary>Give the card its normal size back, to measure it. Call <see cref="Retarget"/> afterwards.</summary>
    public void ReleasePane()
    {
        pane.MaxHeight = double.PositiveInfinity;
        pane.Margin = _margin;
        content.Width = double.NaN;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Opacity = 1;
    }

    /// <summary>Jump to the end.</summary>
    public void Finish()
    {
        if (IsRunning)
        {
            Stop();
            window.MoveAndResize(_to);
            moved();
        }
    }

    /// <summary>End without moving the window.</summary>
    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        CompositionTarget.Rendering -= OnRendering;
        ReleasePane();
        scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        pane.Visibility = _opening ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRendering(object? sender, object e)
    {
        // Count from the first frame: laying out the settings takes a moment.
        if (!_clock.IsRunning)
        {
            _clock.Start();
            return;
        }

        if (_clock.Elapsed >= Duration)
        {
            Finish();
            return;
        }

        var eased = Ease();
        _reveal = _revealFrom + (((_opening ? 1 : 0) - _revealFrom) * eased);
        window.MoveAndResize(new RectInt32(
            Lerp(_from.X, _to.X, eased),
            Lerp(_from.Y, _to.Y, eased),
            Lerp(_from.Width, _to.Width, eased),
            Lerp(_from.Height, _to.Height, eased)));
        moved();
        Apply();
    }

    private void Apply()
    {
        // Hidden: the scroll bar would flash while the card is taller than the window.
        scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        pane.MaxHeight = _paneHeight * _reveal;
        pane.Margin = new Thickness(_margin.Left, _margin.Top * _reveal, _margin.Right, _margin.Bottom);
        content.Width = _contentWidth;
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.Opacity = _reveal;
    }

    private double Ease() => 1 - Math.Pow(1 - (_clock.Elapsed / Duration), 3);

    private static int Lerp(int from, int to, double progress) => (int)Math.Round(from + ((to - from) * progress));
}
