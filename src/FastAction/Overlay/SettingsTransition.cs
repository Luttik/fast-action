using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace FastAction.Overlay;

/// <summary>
/// Fades the settings in and out while the tiles slide between their old and new place on the screen.
/// The window itself changes size in one step: resizing it every frame leaves blank edges, because the
/// contents are drawn later than the window.
/// </summary>
internal sealed class SettingsTransition
{
    private const int SlideMilliseconds = 200;
    private const int FadeMilliseconds = 120;

    private readonly UIElement _pane;
    private readonly TranslateTransform _tilesOffset = new();
    private readonly UISettings _uiSettings = new();
    private Storyboard? _storyboard;

    public SettingsTransition(UIElement pane, UIElement tiles)
    {
        _pane = pane;
        tiles.RenderTransform = _tilesOffset;
    }

    /// <summary>The settings are fading out and the window still has its old size.</summary>
    public bool IsClosing { get; private set; }

    /// <summary>Follows "Animation effects" in the Windows settings.</summary>
    public bool IsEnabled => _uiSettings.AnimationsEnabled;

    /// <param name="tilesFrom">Where the tiles were, relative to where they are now.</param>
    public void Open(Point tilesFrom)
    {
        Finish();
        // Also set the start values directly, so no frame shows the end result first.
        _pane.Opacity = 0;
        _tilesOffset.X = tilesFrom.X;
        _tilesOffset.Y = tilesFrom.Y;
        Begin(tilesFrom, default, 0, 1, fadeDelay: SlideMilliseconds - FadeMilliseconds, () => Finish());
    }

    /// <param name="tilesTo">Where the tiles will be, relative to where they are now.</param>
    /// <param name="closed">Called when the window can get its new size, but not after <see cref="Finish"/>.</param>
    public void Close(Point tilesTo, Action closed)
    {
        Finish();
        IsClosing = true;
        Begin(default, tilesTo, 1, 0, fadeDelay: 0, () =>
        {
            Finish();
            closed();
        });
    }

    /// <summary>Jump to the end. After closing, the caller still has to resize the window.</summary>
    public void Finish()
    {
        _storyboard?.Stop();
        _storyboard = null;
        if (IsClosing)
        {
            IsClosing = false;
            _pane.Visibility = Visibility.Collapsed;
        }

        _pane.Opacity = 1;
        _tilesOffset.X = 0;
        _tilesOffset.Y = 0;
    }

    private void Begin(Point from, Point to, double opacityFrom, double opacityTo, int fadeDelay, Action completed)
    {
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = At(0), Value = opacityFrom });
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = At(fadeDelay), Value = opacityFrom });
        fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = At(fadeDelay + FadeMilliseconds), Value = opacityTo });

        var storyboard = new Storyboard();
        Add(storyboard, fade, _pane, "Opacity");
        Add(storyboard, Slide(from.X, to.X), _tilesOffset, "X");
        Add(storyboard, Slide(from.Y, to.Y), _tilesOffset, "Y");
        storyboard.Completed += (_, _) =>
        {
            if (ReferenceEquals(storyboard, _storyboard))
            {
                completed();
            }
        };
        _storyboard = storyboard;
        storyboard.Begin();
    }

    private static DoubleAnimation Slide(double from, double to) => new()
    {
        From = from,
        To = to,
        Duration = new Duration(TimeSpan.FromMilliseconds(SlideMilliseconds)),
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
    };

    private static void Add(Storyboard storyboard, Timeline animation, DependencyObject target, string property)
    {
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }

    private static KeyTime At(int milliseconds) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds));
}
