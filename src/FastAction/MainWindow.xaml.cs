using FastAction.Overlay;
using FastAction.Services;
using Microsoft.UI.Xaml;

namespace FastAction;

public sealed partial class MainWindow : Window
{
    private readonly ConfigService _configService;
    private readonly HotkeyService _hotkeyService;
    private readonly StartupService _startupService;
    private OverlayWindow? _overlay;
    private TrayIcon? _trayIcon;
    private TrayMenuItem? _startupMenuItem;

    public MainWindow(ConfigService configService, HotkeyService hotkeyService, StartupService startupService)
    {
        _configService = configService;
        _hotkeyService = hotkeyService;
        _startupService = startupService;

        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        AppWindow.IsShownInSwitchers = false;

        try
        {
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        }
        catch
        {
            // Icon is optional for the hidden host.
        }

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1, 1));
        Activated += OnActivated;
        SetupTrayIcon();
    }

    private void SetupTrayIcon()
    {
        _startupMenuItem = new TrayMenuItem("Start with Windows", ToggleStartup)
        {
            IsChecked = _configService.Config.RunOnStartup,
        };

        TrayMenuItem[] menuItems =
        [
            new("Open overlay", ShowOverlay),
            new("Open config folder", _configService.OpenConfigFolder),
            new("Reload config", ReloadConfig),
            TrayMenuItem.Separator,
            _startupMenuItem,
            TrayMenuItem.Separator,
            new("Exit", Exit),
        ];

        // Multi-size ICO so the shell picks a crisp tray size.
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        _trayIcon = new TrayIcon(iconPath, "Fast Action", menuItems);
        _trayIcon.Activated += (_, _) => ShowOverlay();
    }

    private void ReloadConfig()
    {
        try
        {
            _configService.Reload();
            ShowTrayFeedback("Config reloaded", "Changes applied.");
        }
        catch (Exception ex)
        {
            ShowTrayFeedback("Config reload failed", ex.Message);
        }
    }

    private void ToggleStartup()
    {
        if (_startupMenuItem is null)
        {
            return;
        }

        var enabled = !_startupMenuItem.IsChecked;
        try
        {
            _startupService.SetEnabled(enabled);
            _configService.SetRunOnStartup(enabled);
            _startupMenuItem.IsChecked = enabled;
        }
        catch (Exception ex)
        {
            ShowTrayFeedback("Couldn’t update startup setting", ex.Message);
        }
    }

    private void Exit()
    {
        _trayIcon?.Dispose();
        _hotkeyService.Dispose();
        _configService.Dispose();
        Application.Current.Exit();
    }

    public void AttachOverlay(OverlayWindow overlay)
    {
        _overlay = overlay;
        _overlay.FeedbackRequested += (_, args) =>
        {
            DispatcherQueue.TryEnqueue(() =>
                ShowTrayFeedback(args.Title, args.Message));
        };
    }

    public void InitializeHotkeys()
    {
        _hotkeyService.Attach(this);
        _hotkeyService.HotkeyPressed += (_, _) => ShowOverlay();
        ApplyHotkeyFromConfig();
        _configService.ConfigChanged += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    ApplyHotkeyFromConfig();
                }
                catch (Exception ex)
                {
                    ShowTrayFeedback("Hotkey update failed", ex.Message);
                }
            });
        };
    }

    private void ApplyHotkeyFromConfig()
    {
        _hotkeyService.Apply(_configService.Config.Hotkey);
    }

    /// <summary>Syncs the Windows startup registration with config.yaml, in case the
    /// exe path moved (rebuild) or the setting was edited outside the tray menu.</summary>
    public void InitializeStartup()
    {
        ApplyStartupFromConfig();
        _configService.ConfigChanged += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(ApplyStartupFromConfig);
        };
    }

    private void ApplyStartupFromConfig()
    {
        var enabled = _configService.Config.RunOnStartup;
        try
        {
            _startupService.SetEnabled(enabled);
        }
        catch (Exception ex)
        {
            ShowTrayFeedback("Startup registration failed", ex.Message);
        }

        if (_startupMenuItem is not null)
        {
            _startupMenuItem.IsChecked = enabled;
        }
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() => AppWindow.Hide());

    private void ShowOverlay() => _overlay?.ToggleOverlay();

    private void ShowTrayFeedback(string title, string message)
    {
        try
        {
            _trayIcon?.ShowNotification(title, message);
        }
        catch
        {
            // Notification APIs can fail on some shells; ignore.
        }
    }
}
