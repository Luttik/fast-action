using FastAction.Models;
using FastAction.Services;
using FastAction.ViewModels;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using WinRT;
using WinRT.Interop;

namespace FastAction.Overlay;

public sealed partial class OverlayWindow : Window
{
    private readonly ConfigService _configService;
    private readonly IconResolver _iconResolver;
    private readonly ThemeService _themeService;
    private readonly WindowsSystemDispatcherQueueHelper _dispatcherQueueHelper = new();
    private readonly Stack<string> _gridStack = new();

    private DesktopAcrylicController? _acrylicController;
    private SystemBackdropConfiguration? _configurationSource;
    private bool _isVisible;
    private bool _isDragging;
    private TileEditPanel? _editor;
    private bool _waitForModifierRelease;
    private int _bindGeneration;
    private DateTime _shownAtUtc;
    private PointInt32 _dragStartCursor;
    private PointInt32 _dragStartWindow;
    // The middle of the grid and settings, in pixels. Opening settings or the editor doesn't change it.
    private int _centerX;
    private int _centerY;
    private int _mainWidth;
    private int _mainHeight;
    private int _tilesHeight;
    private double _settingsHeight;
    private PointInt32 _placedAt;
    private DispatcherTimer? _statusTimer;
    private DispatcherTimer? _opacitySaveTimer;
    // On until the first sync: loading the XAML already raises ValueChanged, which saved 20% opacity.
    private bool _suppressSettingsEvents = true;
    private bool _settingsOpen;
    private readonly HotkeyCapture _hotkeyCapture;
    private readonly FocusWatcher _focusWatcher;
    private readonly SettingsTransition _settingsTransition;

    public event EventHandler<FeedbackEventArgs>? FeedbackRequested;

    public OverlayWindow(
        ConfigService configService,
        IconResolver iconResolver,
        ThemeService themeService)
    {
        _configService = configService;
        _iconResolver = iconResolver;
        _themeService = themeService;

        InitializeComponent();
        _hotkeyCapture = new HotkeyCapture(DispatcherQueue);
        _hotkeyCapture.Captured += OnOpenHotkeyCaptured;
        _hotkeyCapture.Cancelled += (_, _) => SyncOpenHotkeyUi();
        ConfigureWindow();
        _themeService.Attach(this, () => _configService.Config.Appearance?.Theme ?? "system");
        ApplyBackdrop();
        _iconResolver.SetDarkMode(IsDarkTheme());
        _themeService.DarkModeChanged += (_, _) =>
        {
            _ = DispatcherQueue.TryEnqueue(() =>
            {
                _iconResolver.SetDarkMode(IsDarkTheme());
                _ = RefreshCurrentGridAsync();
            });
        };
        RootGrid.Loaded += (_, _) =>
        {
            TryFocusOverlay();
            SyncSettingsPane();
        };
        RootGrid.ActualThemeChanged += (_, _) =>
        {
            SetConfigurationSourceTheme();
            ApplyBackdrop();
            _iconResolver.SetDarkMode(IsDarkTheme());
            _ = RefreshCurrentGridAsync();
        };
        // Catch keys even after a tile button marks KeyDown handled.
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), true);
        RootGrid.CharacterReceived += RootGrid_CharacterReceived;
        RootGrid.PointerPressed += RootGrid_PointerPressed;
        RootGrid.PointerMoved += RootGrid_PointerMoved;
        RootGrid.PointerReleased += RootGrid_PointerReleased;
        RootGrid.PointerCaptureLost += RootGrid_PointerCaptureLost;
        Activated += OnWindowActivated;
        _settingsTransition = new SettingsTransition(SettingsPane, RowsHost);
        _focusWatcher = new FocusWatcher(
            this,
            isBusy: () => _isDragging || _editor is { IsBrowsing: true }
                || DateTime.UtcNow - _shownAtUtc < TimeSpan.FromMilliseconds(300),
            left: HideOverlay);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _configService.ConfigChanged += OnConfigChanged;
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(RootGrid).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (IsInteractiveElement(e.OriginalSource))
        {
            return;
        }

        if (_settingsTransition.IsClosing)
        {
            PlaceWindow();
        }

        NativeMethods.GetCursorPos(out var cursor);
        var pos = AppWindow.Position;
        _dragStartCursor = new PointInt32(cursor.X, cursor.Y);
        _dragStartWindow = new PointInt32(pos.X, pos.Y);
        _isDragging = true;
        RootGrid.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        NativeMethods.GetCursorPos(out var cursor);
        var x = _dragStartWindow.X + (cursor.X - _dragStartCursor.X);
        var y = _dragStartWindow.Y + (cursor.Y - _dragStartCursor.Y);
        AppWindow.Move(new PointInt32(x, y));
        e.Handled = true;
    }

    private void RootGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        EndDrag(e.Pointer);
        e.Handled = true;
    }

    private void RootGrid_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging)
        {
            EndDrag(e.Pointer);
        }
    }

    private void EndDrag(Pointer pointer)
    {
        _isDragging = false;
        _shownAtUtc = DateTime.UtcNow;
        try
        {
            RootGrid.ReleasePointerCapture(pointer);
        }
        catch
        {
            // Capture may already be released.
        }

        TryFocusOverlay();
    }

    private static bool IsInteractiveElement(object? source)
    {
        for (var current = source as DependencyObject;
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is Button
                or ComboBox
                or NumberBox
                or RepeatButton
                or ToggleButton
                or ToggleSwitch
                or Slider
                or TextBox)
            {
                return true;
            }
        }

        return false;
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        var isActive = args.WindowActivationState != WindowActivationState.Deactivated;

        if (_configurationSource is not null)
        {
            _configurationSource.IsInputActive = isActive;
        }

        if (isActive)
        {
            TryFocusOverlay();
        }
    }

    public bool IsOverlayVisible => _isVisible;

    public void ShowOverlay()
    {
        CloseEditor();
        _gridStack.Clear();
        var root = _configService.GetRootGrid();
        if (root is null)
        {
            NotifyFeedback(
                "No actions configured",
                "Add a root grid in config.yaml, then reload.",
                InfoBarSeverity.Error,
                forceTray: true);
            return;
        }

        _gridStack.Push(root.Id);
        _ = BindGridAsync(root);
        ClearStatus();
        SyncSettingsPane();

        CenterOnCursorMonitor();
        _shownAtUtc = DateTime.UtcNow;
        // Opening chord is Win+Shift+Space; ignore tile keys until those modifiers are up.
        _waitForModifierRelease = AnyModifierDown();
        if (_configurationSource is not null)
        {
            _configurationSource.IsInputActive = true;
        }

        AppWindow.Show();
        _isVisible = true;
        _focusWatcher.Start();
        // Hidden windows often report stale DPI; correct size after show on the target monitor.
        CenterOnCursorMonitor();
        ForceForeground();
        TryFocusOverlay();

        // Re-assert focus and size after the window is fully shown / DPI settles.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isVisible)
            {
                return;
            }

            CenterOnCursorMonitor();
            ForceForeground();
            TryFocusOverlay();
        });
    }

    /// <summary>First launch: open the overlay once so people know the app exists and how to get back to it.</summary>
    public void ShowWelcome()
    {
        ShowOverlay();
        ShowStatus(
            "Welcome to Fast Actions",
            $"Press {HotkeyChord.Format(_configService.Config.Hotkey)} to open this anywhere. "
            + "Right-click a tile to change it. The app stays in the system tray.",
            InfoBarSeverity.Informational,
            autoClose: false);
    }

    public void HideOverlay()
    {
        StopOpenHotkeyCapture();
        _focusWatcher.Stop();
        // Start with the actions next time: with settings open, clicking a tile edits it.
        _settingsOpen = false;
        _settingsTransition.Finish();
        SettingsPane.Visibility = Visibility.Collapsed;
        _bindGeneration++;
        ClearStatus();
        AppWindow.Hide();
        _isVisible = false;
        CloseEditor();
        _waitForModifierRelease = false;
        _gridStack.Clear();
    }

    public void ShowStatus(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Error, bool autoClose = true)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;

        _statusTimer?.Stop();
        if (autoClose && severity == InfoBarSeverity.Informational)
        {
            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _statusTimer.Tick += (_, _) =>
            {
                _statusTimer.Stop();
                StatusBar.IsOpen = false;
            };
            _statusTimer.Start();
        }
    }

    private void ClearStatus()
    {
        _statusTimer?.Stop();
        StatusBar.IsOpen = false;
        StatusBar.Title = string.Empty;
        StatusBar.Message = string.Empty;
    }

    private void NotifyFeedback(
        string title,
        string message,
        InfoBarSeverity severity,
        bool forceTray = false)
    {
        if (_isVisible && !forceTray)
        {
            ShowStatus(title, message, severity);
            return;
        }

        FeedbackRequested?.Invoke(this, new FeedbackEventArgs(title, message, severity));
    }

    private void TryFocusOverlay()
    {
        // Keep the focus in the editor while it's open.
        if (!_isVisible || _editor is not null)
        {
            return;
        }

        RootGrid.Focus(FocusState.Programmatic);
    }

    private void ForceForeground()
    {
        if (!_isVisible)
        {
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        Activate();

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == hwnd)
        {
            return;
        }

        var foreThread = NativeMethods.GetWindowThreadProcessId(foreground, IntPtr.Zero);
        var appThread = NativeMethods.GetCurrentThreadId();
        if (foreThread != appThread)
        {
            _ = NativeMethods.AttachThreadInput(foreThread, appThread, true);
        }

        _ = NativeMethods.SetForegroundWindow(hwnd);
        _ = NativeMethods.BringWindowToTop(hwnd);

        if (foreThread != appThread)
        {
            _ = NativeMethods.AttachThreadInput(foreThread, appThread, false);
        }

        Activate();
    }

    public void ToggleOverlay()
    {
        if (_isVisible)
        {
            HideOverlay();
        }
        else
        {
            ShowOverlay();
        }
    }

    public void ShowOverlaySettings()
    {
        if (!_isVisible)
        {
            ShowOverlay();
        }
        else
        {
            ForceForeground();
        }

        SetSettingsOpen(true, animate: false);
    }

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        OverlappedPresenter presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Hide();

        var hwnd = WindowNative.GetWindowHandle(this);
        WindowFrame.Remove(hwnd);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Title = "Fast Actions";

        Closed += OnClosed;
    }

    private void ApplyBackdrop()
    {
        var appearance = _configService.Config.Appearance ?? new AppearanceConfig();
        var dark = IsDarkTheme();
        WindowFrame.ApplyOutline(WindowNative.GetWindowHandle(this), dark);
        var baseColor = dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243);
        var opacity = AppearanceConfig.NormalizeOpacity(appearance.Opacity) / 100.0;
        var useAcrylic = appearance.Acrylic && DesktopAcrylicController.IsSupported();

        if (!useAcrylic)
        {
            _acrylicController?.Dispose();
            _acrylicController = null;
            _configurationSource = null;
            SystemBackdrop = appearance.Acrylic ? new DesktopAcrylicBackdrop() : null;
            // Always solid: without acrylic there is only black behind the window, so opacity would darken it.
            RootGrid.Background = new SolidColorBrush(baseColor);
            return;
        }

        RootGrid.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        _dispatcherQueueHelper.EnsureWindowsSystemDispatcherQueueController();

        _configurationSource ??= new SystemBackdropConfiguration { IsInputActive = true };
        SetConfigurationSourceTheme();

        if (_acrylicController is null)
        {
            _acrylicController = new DesktopAcrylicController();
            _acrylicController.AddSystemBackdropTarget(this.As<Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop>());
            _acrylicController.SetSystemBackdropConfiguration(_configurationSource);
        }

        _acrylicController.TintColor = baseColor;
        _acrylicController.FallbackColor = baseColor;
        _acrylicController.TintOpacity = (float)opacity;
        _acrylicController.LuminosityOpacity = (float)Math.Clamp(opacity + 0.05, 0.2, 1.0);
        _acrylicController.Kind = AppearanceConfig.NormalizeAcrylicBlur(appearance.AcrylicBlur) == "soft"
            ? DesktopAcrylicKind.Thin
            : DesktopAcrylicKind.Default;
    }

    // Not RootGrid.ActualTheme: that still has the system theme while the window starts up.
    private bool IsDarkTheme() => _themeService.UsesDarkTheme;

    private void SetConfigurationSourceTheme() =>
        _configurationSource?.Theme = IsDarkTheme() ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;

    private void OnClosed(object sender, WindowEventArgs args)
    {
        // Closing also takes the focus away; the handlers must not touch the window any more.
        _isVisible = false;
        _settingsTransition.Finish();
        _focusWatcher.Stop();
        _editor?.Close();
        Activated -= OnWindowActivated;
        _configService.ConfigChanged -= OnConfigChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _hotkeyCapture.Dispose();
        _acrylicController?.Dispose();
        _acrylicController = null;
        _configurationSource = null;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Monitor plug/unplug: re-place while visible, or next show will also recompute.
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            if (_isVisible)
            {
                CenterOnCursorMonitor();
            }
        });
    }

    private const int TileSpacing = OverlayMetrics.TileSpacing;
    private const int GridPadX = OverlayMetrics.GridPadX;
    private const int GridPadTop = OverlayMetrics.GridPadTop;
    private const int GridPadBottom = OverlayMetrics.GridPadBottom;
    private const int OriginKeySize = 26;

    /// <summary>Center the grid on the monitor with the cursor. Later size changes stay in place.</summary>
    private void CenterOnCursorMonitor()
    {
        var cursor = GetCursorPoint();
        var work = GetWorkArea(cursor);
        _centerX = work.X + (work.Width / 2);
        _centerY = work.Y + (work.Height / 2);
        _tilesHeight = 0;
        _placedAt = AppWindow.Position;
        PlaceWindow();
    }

    /// <summary>Fit the window to its content, growing around its center.</summary>
    private void PlaceWindow()
    {
        if (_settingsTransition.IsClosing)
        {
            _settingsTransition.Finish();
        }

        if (MeasurePlacement() is { } target)
        {
            AppWindow.MoveAndResize(target);
            _placedAt = AppWindow.Position;
        }
    }

    private RectInt32? MeasurePlacement()
    {
        // The user dragged it, by the title bar area or anywhere else.
        var position = AppWindow.Position;
        if (position.X != _placedAt.X || position.Y != _placedAt.Y)
        {
            _centerX = position.X + (_mainWidth / 2);
            _centerY = position.Y + (_mainHeight / 2);
            _placedAt = position;
        }

        var anchor = new PointInt32(_centerX, _centerY);
        var work = GetWorkArea(anchor);
        if (work.Width <= 0 || work.Height <= 0)
        {
            return null;
        }

        var main = MeasureMain(_settingsOpen);
        var width = main.Width;
        var height = main.Height;
        if (_editor is not null)
        {
            var editor = MeasureNaturalSize(_editor);
            width += editor.Width;
            height = Math.Max(height, MenuHeight + editor.Height);
        }

        // Size for the monitor the window goes to — not the (often stale) HWND/XamlRoot DPI
        // after dock/undock or while the overlay is still hidden.
        var scale = GetScaleForPoint(anchor);
        _mainWidth = (int)Math.Ceiling(main.Width * scale);
        _mainHeight = Math.Min((int)Math.Ceiling(main.Height * scale), work.Height);

        // Changing the rows or tile size in the settings adds height below, so the control you are
        // clicking stays under the mouse.
        var tilesHeight = (int)Math.Ceiling(MeasureTilesHeight() * scale);
        if (_settingsOpen && _tilesHeight > 0)
        {
            _centerY += (tilesHeight - _tilesHeight) / 2;
        }

        _tilesHeight = tilesHeight;

        // Clamp so a bad DPI reading cannot create a tiny or huge window.
        // Keep the floor low so a 2–3 column grid can still hug the tiles.
        var pixelWidth = Math.Clamp((int)Math.Ceiling(width * scale), 80, work.Width);
        var pixelHeight = Math.Clamp((int)Math.Ceiling(height * scale), 120, work.Height);
        var (x, y) = OverlayMetrics.Place(
            _centerX,
            _centerY,
            _mainWidth,
            _mainHeight,
            pixelWidth,
            pixelHeight,
            (work.X, work.Y, work.Width, work.Height));
        return new RectInt32(x, y, pixelWidth, pixelHeight);
    }

    private void PlaceWindowWithTransition()
    {
        var position = AppWindow.Position;
        var size = AppWindow.Size;
        // Before measuring: closing leaves the card out.
        var settingsHeight = SettingsPane.ActualHeight;
        if (MeasurePlacement() is not { } target)
        {
            return;
        }

        if (_settingsOpen)
        {
            settingsHeight = _settingsHeight;
        }

        var scale = GetScaleForPoint(new PointInt32(_centerX, _centerY));
        var x = (target.X + (target.Width / 2.0) - position.X - (size.Width / 2.0)) / scale;
        var y = (target.Y - position.Y) / scale;
        settingsHeight += SettingsPane.Margin.Top;
        if (_settingsOpen)
        {
            AppWindow.MoveAndResize(target);
            _placedAt = AppWindow.Position;
            _settingsTransition.Open(new Point(-x, -y - settingsHeight));
        }
        else
        {
            _settingsTransition.Close(new Point(x, y - settingsHeight + MainScroller.VerticalOffset), PlaceWindow);
        }
    }

    private double MenuHeight => MenuRow.ActualHeight > 1 ? MenuRow.ActualHeight : 40;

    /// <summary>Everything except the editor, in DIPs.</summary>
    private Size MeasureMain(bool withSettings)
    {
        var layout = _configService.GetLayout();
        var appearance = _configService.Config.Appearance ?? new AppearanceConfig();
        var tileSize = AppearanceConfig.NormalizeTileSize(appearance.TileSize);
        const int menuWidth = 8 + 32 + 4 + 32 + 8;
        var settingsHeight = 0.0;
        var settingsWidth = 0.0;
        if (withSettings)
        {
            // The measured size includes the margins, except below the card.
            var settings = MeasureNaturalSize(SettingsPane);
            _settingsHeight = Math.Max(0, settings.Height - SettingsPane.Margin.Top - SettingsPane.Margin.Bottom);
            settingsHeight = (settings.Height <= 1 ? 280 : settings.Height) + 8;
            settingsWidth = settings.Width <= 1 ? 420 : settings.Width + 24;
        }

        var width = OverlayMetrics.WindowWidth(
            Math.Max(1, layout.ColumnCount), tileSize, menuWidth, (int)Math.Ceiling(settingsWidth));
        return new Size(width, MenuHeight + settingsHeight + GridPadTop + MeasureTilesHeight() + GridPadBottom);
    }

    private int MeasureTilesHeight()
    {
        var appearance = _configService.Config.Appearance ?? new AppearanceConfig();
        return OverlayMetrics.TilesHeight(
            Math.Max(1, _configService.GetLayout().RowCount),
            AppearanceConfig.NormalizeTileSize(appearance.TileSize));
    }

    private static RectInt32 GetWorkArea(PointInt32 point)
    {
        try
        {
            return DisplayArea.GetFromPoint(point, DisplayAreaFallback.Nearest).WorkArea;
        }
        catch
        {
            return DisplayArea.Primary.WorkArea;
        }
    }

    private static Size MeasureNaturalSize(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = element.DesiredSize;
        // Let the next layout pass measure it again with the space it really gets.
        element.InvalidateMeasure();
        return size;
    }

    private static double GetScaleForPoint(PointInt32 point)
    {
        var monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.Point { X = point.X, Y = point.Y },
            NativeMethods.MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero
            && NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MdtEffectiveDpi, out var dpiX, out _) == 0
            && dpiX > 0)
        {
            return dpiX / 96.0;
        }

        return 1.0;
    }

    private static PointInt32 GetCursorPoint()
    {
        NativeMethods.GetCursorPos(out var point);
        return new PointInt32(point.X, point.Y);
    }

    private async Task BindGridAsync(GridConfig grid)
    {
        var generation = ++_bindGeneration;
        var layout = _configService.GetLayout();
        var itemMap = (grid.Items ?? [])
            .Where(i => !string.IsNullOrWhiteSpace(i.Key) && layout.IsValidKey(i.Key))
            .GroupBy(i => KeyboardLayout.NormalizeKey(i.Key), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var rows = new List<GridRowViewModel>();

        for (var r = 0; r < layout.Rows.Count; r++)
        {
            var tiles = new List<ActionTileViewModel>();
            foreach (var key in layout.Rows[r])
            {
                itemMap.TryGetValue(key, out var item);
                var tile = new ActionTileViewModel
                {
                    Key = key,
                    Name = item?.Name,
                    Item = item,
                };

                if (item is not null)
                {
                    tile.Icon = await _iconResolver.ResolveAsync(item.Icon, darkTheme: IsDarkTheme());
                }

                if (generation != _bindGeneration)
                {
                    return;
                }

                tiles.Add(tile);
            }

            rows.Add(new GridRowViewModel
            {
                Tiles = tiles,
                LeadingOffset = 0,
            });
        }

        if (generation != _bindGeneration)
        {
            return;
        }

        BuildRows(rows);
        PlaceWindow();
    }

    private void BuildRows(IReadOnlyList<GridRowViewModel> rows)
    {
        RowsHost.Children.Clear();

        foreach (var row in rows)
        {
            var rowPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = TileSpacing,
                HorizontalAlignment = HorizontalAlignment.Center,
            };

            foreach (var tile in row.Tiles)
            {
                rowPanel.Children.Add(CreateTileButton(tile));
            }

            RowsHost.Children.Add(rowPanel);
        }

        MarkEditedTile();
    }

    private Grid CreateTileButton(ActionTileViewModel tile)
    {
        var appearance = _configService.Config.Appearance ?? new AppearanceConfig();
        var tileSize = AppearanceConfig.NormalizeTileSize(appearance.TileSize);
        var corner = AppearanceConfig.NormalizeCornerRadius(appearance.CornerRadius);

        var wrapper = new Grid
        {
            Width = tileSize,
            Height = tileSize,
        };

        var content = new StackPanel
        {
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(new Image
        {
            Width = tileSize * 0.34,
            Height = tileSize * 0.34,
            Stretch = Stretch.Uniform,
            Source = tile.Icon,
        });
        if (!string.IsNullOrWhiteSpace(tile.Name))
        {
            content.Children.Add(new TextBlock
            {
                Text = tile.Name,
                FontSize = tileSize <= AppearanceConfig.CompactTileSize ? 10 : 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
                TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                MaxLines = 1,
                Width = tileSize - 10,
                Opacity = 0.92,
            });
        }

        var button = new Button
        {
            Width = tileSize,
            Height = tileSize,
            Padding = new Thickness(4, 16, 4, 6),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Tag = tile,
            IsEnabled = true,
            Opacity = tile.IsEmpty ? 0.35 : 1,
            CornerRadius = new CornerRadius(corner),
            Content = content,
        };
        if (!appearance.TileBackground)
        {
            button.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            button.BorderThickness = new Thickness(0);
        }

        if (content.Children.OfType<TextBlock>().FirstOrDefault() is { } nameLabel)
        {
            // Only useful when the name doesn't fit; otherwise it just covers the tile.
            nameLabel.IsTextTrimmedChanged += (sender, _) =>
                ToolTipService.SetToolTip(button, sender.IsTextTrimmed ? tile.Name : null);
        }

        AutomationProperties.SetName(
            button,
            tile.IsEmpty ? $"{tile.Key}, empty" : $"{tile.Key}, {tile.Name}");
        button.Click += Tile_Click;
        button.RightTapped += Tile_RightTapped;

        // Letter sits on the tile chrome, not inside the centered button content.
        var keyLabel = new TextBlock
        {
            Text = tile.Key,
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Opacity = tile.IsEmpty ? 0.45 : 0.7,
            Margin = new Thickness(8, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        };

        wrapper.Children.Add(button);
        wrapper.Children.Add(keyLabel);
        wrapper.Children.Add(new Border
        {
            BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(corner),
            IsHitTestVisible = false,
            Tag = tile.Key,
            Visibility = Visibility.Collapsed,
        });
        return wrapper;
    }

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ActionTileViewModel tile })
        {
            ActivateOrEditTile(tile);
        }
    }

    /// <summary>With settings or the editor open, tiles are there to be changed, not run.</summary>
    private void ActivateOrEditTile(ActionTileViewModel tile)
    {
        if (_settingsOpen || _editor is not null)
        {
            OpenEditor(tile.Key, tile.Item);
        }
        else
        {
            ActivateTile(tile);
        }
    }

    private void Tile_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { Tag: ActionTileViewModel tile })
        {
            return;
        }

        if (!_configService.Config.EditOnRightClick)
        {
            ShowStatus(
                "Editing disabled",
                "Set editOnRightClick: true in config.yaml to edit tiles.",
                InfoBarSeverity.Informational);
            return;
        }

        OpenEditor(tile.Key, tile.Item);
    }

    /// <summary>Edit a tile in the panel next to the grid. Replaces an editor that is already open.</summary>
    private void OpenEditor(string key, ActionItemConfig? existing)
    {
        if (_gridStack.Count == 0)
        {
            return;
        }

        StopOpenHotkeyCapture();
        ClearStatus();
        _settingsTransition.Finish();
        _editor?.Close();

        var gridId = _gridStack.Peek();
        ErrorLog.Write($"edit-open key={key} grid={gridId}");
        _editor = new TileEditPanel(_iconResolver, IsDarkTheme(), key, existing, AppWindow);
        _editor.Finished += (result, item) => _ = FinishEditAsync(gridId, key, result, item);
        _editor.FieldsChanged += PlaceWindow;
        EditorHost.Child = _editor;
        EditorHost.Visibility = Visibility.Visible;
        MarkEditedTile();
        PlaceWindow();
        // The fields only accept focus once they are laid out.
        DispatcherQueue.TryEnqueue(() => _editor?.FocusFirstField());
    }

    private void CloseEditor()
    {
        if (_editor is null)
        {
            return;
        }

        _editor.Close();
        _editor = null;
        EditorHost.Child = null;
        EditorHost.Visibility = Visibility.Collapsed;
        MarkEditedTile();
        if (_isVisible)
        {
            PlaceWindow();
            TryFocusOverlay();
        }
    }

    private async Task FinishEditAsync(
        string gridId, string key, TileEditPanel.EditResult result, ActionItemConfig? item)
    {
        try
        {
            ErrorLog.Write($"edit-closed result={result} itemNull={item is null}");
            CloseEditor();
            await ApplyEditResultAsync(gridId, key, result, item);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("edit-failed", ex);
            ShowStatus("Couldn’t save", ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>Outline the tile that the editor is about.</summary>
    private void MarkEditedTile()
    {
        foreach (var outline in RowsHost.Children.OfType<StackPanel>()
            .SelectMany(row => row.Children.OfType<Grid>())
            .SelectMany(wrapper => wrapper.Children.OfType<Border>()))
        {
            outline.Visibility = _editor is not null && outline.Tag is string key && key == _editor.Key
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private async Task ApplyEditResultAsync(
        string gridId,
        string key,
        TileEditPanel.EditResult result,
        ActionItemConfig? item)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            var tcs = new TaskCompletionSource();
            if (!DispatcherQueue.TryEnqueue(() => tcs.SetResult()))
            {
                throw new InvalidOperationException("Failed to marshal to UI thread.");
            }

            await tcs.Task;
        }

        switch (result)
        {
            case TileEditPanel.EditResult.Saved when item is not null:
                ErrorLog.Write("edit-upsert-begin");
                _configService.UpsertItem(gridId, item);
                ErrorLog.Write("edit-upsert-done");
                _iconResolver.ClearCache();
                ErrorLog.Write("edit-refresh-begin");
                await RefreshCurrentGridAsync();
                ErrorLog.Write("edit-refresh-done");
                break;
            case TileEditPanel.EditResult.Cleared:
                ErrorLog.Write("edit-clear-begin");
                _configService.ClearItem(gridId, key);
                _iconResolver.ClearCache();
                await RefreshCurrentGridAsync();
                break;
            default:
                ErrorLog.Write("edit-cancelled");
                break;
        }
    }

    /// <summary>Agent/self-test: resolve every lucide icon used by the root grid.</summary>
    public async Task SmokeTestIconsAsync()
    {
        ErrorLog.Reset();
        ErrorLog.Write("smoke-icons-start");
        if (!_isVisible)
        {
            ShowOverlay();
            await Task.Delay(300);
        }

        var grid = _configService.GetRootGrid()
            ?? throw new InvalidOperationException("No root grid.");
        var missing = new List<string>();
        foreach (var item in grid.Items ?? [])
        {
            if (!string.Equals(item.Icon?.Type, "lucide", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var source = await _iconResolver.ResolveAsync(item.Icon);
            if (source is null)
            {
                missing.Add($"{item.Key}:{item.Icon?.Name}");
            }
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException("Missing lucide icons: " + string.Join(", ", missing));
        }

        ErrorLog.Write($"smoke-icons-pass count={grid.Items?.Count}");
    }

    /// <summary>Agent/self-test: show overlay, save via editor window, refresh.</summary>
    public async Task SmokeTestEditAsync()
    {
        ErrorLog.Reset();
        ErrorLog.Write("smoke-start");
        if (!_isVisible)
        {
            ShowOverlay();
            await Task.Delay(300);
        }

        if (_gridStack.Count == 0)
        {
            throw new InvalidOperationException("Overlay has no grid stack after ShowOverlay.");
        }

        var gridId = _gridStack.Peek();
        const string key = "1";
        var existing = _configService.GetGrid(gridId)?.Items?
            .FirstOrDefault(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase));

        ErrorLog.Write("smoke-open-editor");
        OpenEditor(key, existing);
        await Task.Delay(300);
        var item = (_editor ?? throw new InvalidOperationException("The editor closed by itself.")).BuildItem();
        ErrorLog.Write("smoke-commit-save");
        CloseEditor();
        await ApplyEditResultAsync(gridId, key, TileEditPanel.EditResult.Saved, item);
        ErrorLog.Write("smoke-pass");
    }

    private async Task RefreshCurrentGridAsync()
    {
        if (_gridStack.Count == 0)
        {
            return;
        }

        var grid = _configService.GetGrid(_gridStack.Peek());
        if (grid is not null)
        {
            await BindGridAsync(grid);
        }
    }

    private void EscapeAccelerator_Invoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_editor is not null)
        {
            // Later, so that this key press doesn't also close the overlay.
            DispatcherQueue.TryEnqueue(CloseEditor);
            return;
        }

        HideOverlay();
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isVisible || _editor is not null)
        {
            return;
        }

        if (e.Key == VirtualKey.Escape)
        {
            HideOverlay();
            e.Handled = true;
            return;
        }

        // Never mark modifier key events Handled — swallowing Win/Shift after the
        // open hotkey can leave the keyboard/UI feeling frozen.
        if (IsModifierKey(e.Key))
        {
            if (_waitForModifierRelease && !AnyModifierDown())
            {
                _waitForModifierRelease = false;
            }

            return;
        }

        if (_waitForModifierRelease)
        {
            if (AnyModifierDown())
            {
                return;
            }

            _waitForModifierRelease = false;
        }

        // Ignore chorded input (Ctrl/Shift/Alt/Win + key), but do not swallow it.
        if (AnyModifierDown())
        {
            return;
        }

        if (e.Key == VirtualKey.Back)
        {
            if (_gridStack.Count > 1)
            {
                GoBackOrHide();
                e.Handled = true;
            }

            return;
        }

        // Typing a number of columns or rows.
        if (e.OriginalSource is TextBox)
        {
            return;
        }

        var key = VirtualKeyToGridKey(e.Key);
        if (key is null)
        {
            return;
        }

        foreach (var row in RowsHost.Children.OfType<StackPanel>())
        {
            foreach (var wrapper in row.Children.OfType<Grid>())
            {
                var button = wrapper.Children.OfType<Button>().FirstOrDefault();
                if (button?.Tag is ActionTileViewModel tile
                    && string.Equals(tile.Key, key, StringComparison.OrdinalIgnoreCase)
                    && (_settingsOpen || !tile.IsEmpty))
                {
                    ActivateOrEditTile(tile);
                    e.Handled = true;
                    return;
                }
            }
        }
    }

    /// <summary>By character instead of key, because / and ? sit elsewhere on other keyboard layouts.</summary>
    private void RootGrid_CharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (e.Character is '/' or '?' && _editor is null && e.OriginalSource is not TextBox)
        {
            SetSettingsOpen(!_settingsOpen);
            e.Handled = true;
        }
    }

    private static bool IsModifierKey(VirtualKey key) =>
        key is VirtualKey.Control
            or VirtualKey.LeftControl
            or VirtualKey.RightControl
            or VirtualKey.Shift
            or VirtualKey.LeftShift
            or VirtualKey.RightShift
            or VirtualKey.Menu
            or VirtualKey.LeftMenu
            or VirtualKey.RightMenu
            or VirtualKey.LeftWindows
            or VirtualKey.RightWindows;

    private static bool AnyModifierDown()
    {
        static bool Down(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

        // Generic + left/right variants so sticky side keys are covered.
        return Down(0x10) // VK_SHIFT
            || Down(0x11) // VK_CONTROL
            || Down(0x12) // VK_MENU (Alt)
            || Down(0xA0) // VK_LSHIFT
            || Down(0xA1) // VK_RSHIFT
            || Down(0xA2) // VK_LCONTROL
            || Down(0xA3) // VK_RCONTROL
            || Down(0xA4) // VK_LMENU
            || Down(0xA5) // VK_RMENU
            || Down(0x5B) // VK_LWIN
            || Down(0x5C); // VK_RWIN
    }

    private void ActivateTile(ActionTileViewModel tile)
    {
        if (tile.Item is null)
        {
            ShowStatus("Empty slot", $"No action bound to key {tile.Key}.", InfoBarSeverity.Informational);
            return;
        }

        var action = tile.Item.Action;
        if (string.Equals(action.Type, "grid", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(action.GridId))
            {
                ShowStatus(
                    "Invalid action",
                    $"“{tile.Item.Name}” is a grid action but has no gridId.",
                    InfoBarSeverity.Error);
                return;
            }

            var existed = _configService.GetGrid(action.GridId) is not null;
            var next = _configService.GetOrCreateGrid(action.GridId);
            ClearStatus();
            _gridStack.Push(next.Id);
            _ = BindGridAsync(next);
            if (!existed)
            {
                ShowStatus(
                    "New grid",
                    $"Created empty grid “{next.Id}”. Right-click tiles to add actions.",
                    InfoBarSeverity.Informational);
            }

            return;
        }

        if (string.Equals(action.Type, "shell", StringComparison.OrdinalIgnoreCase))
        {
            if (ActionRunner.TryRunShell(action, out var error))
            {
                HideOverlay();
                return;
            }

            var detail = string.IsNullOrWhiteSpace(error)
                ? $"Could not start “{action.Command}”."
                : error;
            ShowStatus($"Couldn’t run {tile.Item.Name}", detail, InfoBarSeverity.Error);
            return;
        }

        if (string.Equals(action.Type, "hotkey", StringComparison.OrdinalIgnoreCase))
        {
            // Hide first so the previously focused app receives the chord.
            HideOverlay();
            _ = SendHotkeyAfterHideAsync(tile.Item.Name, action);
            return;
        }

        ShowStatus(
            "Unknown action",
            $"Action type “{action.Type}” is not supported.",
            InfoBarSeverity.Error);
    }

    private async Task SendHotkeyAfterHideAsync(string name, ActionConfig action)
    {
        await Task.Delay(80);
        if (ActionRunner.TryRunHotkey(action, out var error))
        {
            return;
        }

        var detail = string.IsNullOrWhiteSpace(error)
            ? "Could not send the hotkey."
            : error;
        NotifyFeedback($"Couldn’t run {name}", detail, InfoBarSeverity.Error, forceTray: true);
    }

    private void GoBackOrHide()
    {
        if (_gridStack.Count > 1)
        {
            _gridStack.Pop();
            var parentId = _gridStack.Peek();
            var parent = _configService.GetGrid(parentId);
            if (parent is not null)
            {
                _ = BindGridAsync(parent);
                return;
            }
        }

        HideOverlay();
    }

    private void OnConfigChanged(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnConfigChanged(sender, e));
            return;
        }

        _themeService.Apply();
        _iconResolver.ClearCache();
        ApplyBackdrop();
        SyncSettingsPane();
        if (_isVisible)
        {
            _ = RefreshCurrentGridAsync();
        }
    }

    private void SettingsToggleButton_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsOpen(!_settingsOpen);
    }

    private void CloseOverlayButton_Click(object sender, RoutedEventArgs e) => HideOverlay();

    private void SetSettingsOpen(bool open, bool animate = true)
    {
        // With the editor open the window has two columns, so the settings just appear.
        animate = animate && _isVisible && _editor is null && open != _settingsOpen && _settingsTransition.IsEnabled;
        _settingsTransition.Finish();
        _settingsOpen = open;
        if (!open)
        {
            StopOpenHotkeyCapture();
        }

        // When closing with a transition, the card disappears at the end of it.
        if (open || !animate)
        {
            SettingsPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        }

        if (open)
        {
            SyncSettingsPane();
            BuildOriginPicker();
        }

        if (animate)
        {
            PlaceWindowWithTransition();
        }
        else
        {
            PlaceWindow();
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isVisible && !_settingsTransition.IsClosing)
            {
                PlaceWindow();
            }
        });
        TryFocusOverlay();
    }

    private void RecordOpenHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hotkeyCapture.IsListening)
        {
            StopOpenHotkeyCapture();
            return;
        }

        _hotkeyCapture.Start();
        SyncOpenHotkeyUi();
    }

    private void OnOpenHotkeyCaptured(object? sender, HotkeyConfig hotkey)
    {
        try
        {
            _configService.UpdateHotkey(hotkey);
            ClearStatus();
        }
        catch (Exception ex)
        {
            ShowStatus($"Can’t use {HotkeyChord.Format(hotkey)}", ex.Message, InfoBarSeverity.Error);
        }

        SyncOpenHotkeyUi();
    }

    private void StopOpenHotkeyCapture()
    {
        if (_hotkeyCapture.IsListening)
        {
            _hotkeyCapture.Stop();
            SyncOpenHotkeyUi();
        }
    }

    private void SyncOpenHotkeyUi() =>
        RecordOpenHotkeyButton.Content = _hotkeyCapture.IsListening
            ? "Press the new shortcut… (Esc cancels)"
            : HotkeyChord.Format(_configService.Config.Hotkey);

    private void SizeBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_suppressSettingsEvents || !_settingsOpen)
        {
            return;
        }

        if (double.IsNaN(ColumnsBox.Value) || double.IsNaN(RowsBox.Value))
        {
            return;
        }

        var columns = (int)Math.Round(ColumnsBox.Value);
        var rows = (int)Math.Round(RowsBox.Value);
        var current = _configService.GetLayout();
        if (columns == current.RequestedColumns && rows == current.RequestedRows)
        {
            return;
        }

        _configService.UpdateLayout(current.StartKey, columns, rows);
    }

    private void AppearanceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingsEvents)
        {
            return;
        }

        var theme = ThemeBox.SelectedIndex switch
        {
            1 => "light",
            2 => "dark",
            _ => "system",
        };
        var tileSize = TileSizeBox.SelectedIndex switch
        {
            0 => AppearanceConfig.CompactTileSize,
            2 => AppearanceConfig.LargeTileSize,
            _ => AppearanceConfig.DefaultTileSize,
        };
        var corner = CornerBox.SelectedIndex switch
        {
            0 => AppearanceConfig.SharpCornerRadius,
            2 => AppearanceConfig.PillCornerRadius,
            _ => AppearanceConfig.RoundedCornerRadius,
        };
        var blur = BlurBox.SelectedIndex == 1 ? "soft" : "standard";
        var appearance = _configService.Config.Appearance ?? new AppearanceConfig();
        if (theme == AppearanceConfig.NormalizeTheme(appearance.Theme)
            && tileSize == AppearanceConfig.NormalizeTileSize(appearance.TileSize)
            && corner == AppearanceConfig.NormalizeCornerRadius(appearance.CornerRadius)
            && blur == AppearanceConfig.NormalizeAcrylicBlur(appearance.AcrylicBlur))
        {
            return;
        }

        _configService.UpdateAppearance(theme, tileSize, corner, acrylicBlur: blur);
    }

    private void AcrylicSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingsEvents)
        {
            return;
        }

        _configService.UpdateAppearance(acrylic: AcrylicSwitch.IsOn);
    }

    private void TileBackgroundSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_suppressSettingsEvents)
        {
            _configService.UpdateAppearance(tileBackground: TileBackgroundSwitch.IsOn);
        }
    }

    private void OpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressSettingsEvents)
        {
            return;
        }

        var opacity = AppearanceConfig.NormalizeOpacity((int)Math.Round(OpacitySlider.Value));
        OpacityLabel.Text = $"Opacity: {opacity}%";
        _opacitySaveTimer?.Stop();
        _opacitySaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _opacitySaveTimer.Tick += (_, _) =>
        {
            _opacitySaveTimer.Stop();
            _configService.UpdateAppearance(opacity: opacity);
        };
        _opacitySaveTimer.Start();
    }

    private void SyncSettingsPane()
    {
        _suppressSettingsEvents = true;
        try
        {
            var layout = _configService.GetLayout();
            var appearance = _configService.Config.Appearance ?? new AppearanceConfig();
            SyncOpenHotkeyUi();
            ColumnsBox.Value = layout.RequestedColumns;
            RowsBox.Value = layout.RequestedRows;
            ThemeBox.SelectedIndex = appearance.Theme switch
            {
                "light" => 1,
                "dark" => 2,
                _ => 0,
            };
            TileSizeBox.SelectedIndex = appearance.TileSize switch
            {
                AppearanceConfig.CompactTileSize => 0,
                AppearanceConfig.LargeTileSize => 2,
                _ => 1,
            };
            CornerBox.SelectedIndex = appearance.CornerRadius switch
            {
                AppearanceConfig.SharpCornerRadius => 0,
                AppearanceConfig.PillCornerRadius => 2,
                _ => 1,
            };
            AcrylicSwitch.IsOn = appearance.Acrylic;
            TileBackgroundSwitch.IsOn = appearance.TileBackground;
            OpacitySlider.Value = AppearanceConfig.NormalizeOpacity(appearance.Opacity);
            OpacityLabel.Text = $"Opacity: {AppearanceConfig.NormalizeOpacity(appearance.Opacity)}%";
            BlurBox.IsEnabled = appearance.Acrylic;
            OpacitySlider.IsEnabled = appearance.Acrylic;
            BlurBox.SelectedIndex = AppearanceConfig.NormalizeAcrylicBlur(appearance.AcrylicBlur) == "soft" ? 1 : 0;
            OriginHint.Text = "Click a key to make it the top-left tile.";
            if (_settingsOpen)
            {
                BuildOriginPicker();
            }
        }
        finally
        {
            _suppressSettingsEvents = false;
        }
    }

    private void BuildOriginPicker()
    {
        OriginPickerHost.Children.Clear();
        var layout = _configService.GetLayout();
        for (var r = 0; r < KeyboardLayout.PhysicalRows.Length; r++)
        {
            var rowPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 3,
            };
            var physicalRow = KeyboardLayout.PhysicalRows[r];
            for (var c = 0; c < physicalRow.Length; c++)
            {
                var key = physicalRow[c];
                var inSlice = layout.ContainsPhysicalCell(r, c);
                var isOrigin = string.Equals(key, layout.StartKey, StringComparison.OrdinalIgnoreCase);
                var button = new Button
                {
                    Width = OriginKeySize,
                    Height = OriginKeySize,
                    Padding = new Thickness(0),
                    Content = key,
                    Tag = key,
                    FontSize = 11,
                    CornerRadius = new CornerRadius(4),
                    Opacity = inSlice ? 1 : 0.45,
                };
                if (isOrigin
                    && Application.Current.Resources.TryGetValue("AccentButtonStyle", out var styleObj)
                    && styleObj is Style accentStyle)
                {
                    button.Style = accentStyle;
                }

                button.Click += OriginKey_Click;
                rowPanel.Children.Add(button);
            }

            OriginPickerHost.Children.Add(rowPanel);
        }
    }

    private void OriginKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key })
        {
            return;
        }

        var layout = _configService.GetLayout();
        _configService.UpdateLayout(key, layout.RequestedColumns, layout.RequestedRows);
    }

    private static string? VirtualKeyToGridKey(VirtualKey key)
    {
        if (key is >= VirtualKey.A and <= VirtualKey.Z)
        {
            return ((char)('A' + (key - VirtualKey.A))).ToString();
        }

        if (key is >= VirtualKey.Number0 and <= VirtualKey.Number9)
        {
            return ((char)('0' + (key - VirtualKey.Number0))).ToString();
        }

        if (key is >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad9)
        {
            return ((char)('0' + (key - VirtualKey.NumberPad0))).ToString();
        }

        return null;
    }

    private static class NativeMethods
    {
        public const uint MonitorDefaultToNearest = 2;
        public const int MdtEffectiveDpi = 0;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool GetCursorPos(out Point point);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

        [System.Runtime.InteropServices.DllImport("Shcore.dll")]
        public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct Point
        {
            public int X;
            public int Y;
        }
    }
}
