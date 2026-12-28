using FastAction.Models;
using FastAction.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI;

namespace FastAction.Overlay;

public sealed partial class TileEditPanel : UserControl
{
    private static readonly string[] IconTypes = ["lucide", "app", "svg"];
    private static readonly string[] ActionTypes = ["shell", "grid", "hotkey"];

    public enum EditResult
    {
        Cancel,
        Saved,
        Cleared,
    }

    private readonly IconResolver _iconResolver;
    private readonly string _key;
    private readonly bool _canClear;
    private readonly AppWindow _appWindow;
    private readonly DispatcherTimer _previewTimer;
    private readonly HotkeyCapture _hotkeyCapture;
    private bool _isClosed;
    private bool _isBrowsing;
    private bool _suppressPreview;
    private int _previewGeneration;
    private HotkeyConfig? _recordedHotkey;
    private string _lucideColor = LucidePalette.Auto;

    private readonly bool _dark;

    /// <summary>The user is done. The owner closes the panel.</summary>
    public event Action<EditResult, ActionItemConfig?>? Finished;

    /// <summary>Other fields are shown, so the panel may need another height.</summary>
    public event Action? FieldsChanged;

    public TileEditPanel(
        IconResolver iconResolver,
        bool dark,
        string key,
        ActionItemConfig? existing,
        AppWindow appWindow)
    {
        _iconResolver = iconResolver;
        _dark = dark;
        _key = key;
        _canClear = existing is not null;
        _appWindow = appWindow;
        _hotkeyCapture = new HotkeyCapture(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        _hotkeyCapture.Captured += OnHotkeyCaptured;
        _hotkeyCapture.Cancelled += OnHotkeyCaptureCancelled;

        InitializeComponent();

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            if (_isClosed)
            {
                return;
            }

            _ = RefreshPreviewAsync();
        };

        Populate(existing);

        _ = RefreshPreviewAsync();
    }

    private string SelectedIconType => IconTypes[Math.Max(0, IconTypeBox.SelectedIndex)];

    private string SelectedActionType => ActionTypes[Math.Max(0, ActionTypeBox.SelectedIndex)];

    public string Key => _key;

    public bool IsBrowsing => _isBrowsing;

    public void FocusFirstField() => NameBox.Focus(FocusState.Programmatic);

    /// <summary>Stops timers and keyboard hooks. The panel can't be used after this.</summary>
    public void Close()
    {
        if (_isClosed)
        {
            return;
        }

        _isClosed = true;
        _previewTimer.Stop();
        _previewGeneration++;
        _hotkeyCapture.Captured -= OnHotkeyCaptured;
        _hotkeyCapture.Cancelled -= OnHotkeyCaptureCancelled;
        _hotkeyCapture.Dispose();
    }

    private void Populate(ActionItemConfig? existing)
    {
        _suppressPreview = true;
        try
        {
            TitleText.Text = existing is null ? "Add action" : "Edit action";
            KeyText.Text = $"Key {_key}";

            NameBox.Text = existing?.Name ?? string.Empty;

            var iconType = existing?.Icon.Type?.ToLowerInvariant() ?? "lucide";
            IconTypeBox.SelectedIndex = Math.Max(0, Array.IndexOf(IconTypes, iconType));
            IconValueBox.Text = iconType is "app" or "svg"
                ? existing?.Icon.Path ?? string.Empty
                : existing?.Icon.Name ?? "circle";
            _lucideColor = LucidePalette.Normalize(existing?.Icon.Color);
            BuildLucideColorSwatches();

            var actionType = existing?.Action.Type?.ToLowerInvariant() ?? "shell";
            ActionTypeBox.SelectedIndex = Math.Max(0, Array.IndexOf(ActionTypes, actionType));
            if (string.Equals(actionType, "grid", StringComparison.OrdinalIgnoreCase))
            {
                _recordedHotkey = null;
                HotkeyChordBox.Text = string.Empty;
                CommandBox.Text = existing?.Action.GridId ?? string.Empty;
                ArgsBox.Text = string.Empty;
            }
            else if (string.Equals(actionType, "hotkey", StringComparison.OrdinalIgnoreCase))
            {
                _recordedHotkey = new HotkeyConfig
                {
                    Key = existing?.Action.Key ?? string.Empty,
                    Modifiers = existing?.Action.Modifiers?.ToList() ?? [],
                };
                HotkeyChordBox.Text = HotkeyChord.Format(_recordedHotkey);
                CommandBox.Text = string.Empty;
                ArgsBox.Text = string.Empty;
            }
            else
            {
                _recordedHotkey = null;
                HotkeyChordBox.Text = string.Empty;
                CommandBox.Text = existing?.Action.Command ?? string.Empty;
                ArgsBox.Text = CommandLineArgs.Join(existing?.Action.Args);
            }

            CwdBox.Text = existing?.Action.WorkingDirectory ?? string.Empty;

            ClearButton.Visibility = _canClear ? Visibility.Visible : Visibility.Collapsed;

            SyncActionFields();
            SyncBrowseVisibility();
        }
        finally
        {
            _suppressPreview = false;
        }
    }

    private void SyncActionFields()
    {
        var actionType = SelectedActionType;
        if (actionType != "hotkey")
        {
            StopHotkeyCapture();
        }

        switch (actionType)
        {
            case "grid":
                HotkeyPanel.Visibility = Visibility.Collapsed;
                CommandBox.Visibility = Visibility.Visible;
                CommandBox.Header = "Grid id";
                CommandBox.PlaceholderText = "devtools";
                ArgsBox.Visibility = Visibility.Collapsed;
                CwdBox.Visibility = Visibility.Collapsed;
                break;
            case "hotkey":
                HotkeyPanel.Visibility = Visibility.Visible;
                CommandBox.Visibility = Visibility.Collapsed;
                ArgsBox.Visibility = Visibility.Collapsed;
                CwdBox.Visibility = Visibility.Collapsed;
                UpdateRecordButtonUi();
                break;
            default:
                HotkeyPanel.Visibility = Visibility.Collapsed;
                CommandBox.Visibility = Visibility.Visible;
                CommandBox.Header = "Command";
                CommandBox.PlaceholderText = "wt.exe · cursor · https://…";
                ArgsBox.Header = "Arguments (optional, quote values with spaces)";
                ArgsBox.PlaceholderText = "\"C:\\My folder\" --flag";
                ArgsBox.Visibility = Visibility.Visible;
                CwdBox.Visibility = Visibility.Visible;
                break;
        }
    }

    private void RecordHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hotkeyCapture.IsListening)
        {
            StopHotkeyCapture();
            return;
        }

        ErrorBar.IsOpen = false;
        _hotkeyCapture.Start();
        UpdateRecordButtonUi();
    }

    private void ClearHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        StopHotkeyCapture();
        _recordedHotkey = null;
        HotkeyChordBox.Text = string.Empty;
    }

    private void OnHotkeyCaptured(object? sender, HotkeyConfig config)
    {
        if (_isClosed)
        {
            return;
        }

        _recordedHotkey = config;
        HotkeyChordBox.Text = HotkeyChord.Format(config);
        UpdateRecordButtonUi();
    }

    private void OnHotkeyCaptureCancelled(object? sender, EventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        UpdateRecordButtonUi();
    }

    private void StopHotkeyCapture()
    {
        if (_hotkeyCapture.IsListening)
        {
            _hotkeyCapture.Stop();
        }

        UpdateRecordButtonUi();
    }

    private void UpdateRecordButtonUi()
    {
        if (RecordHotkeyButton is null)
        {
            return;
        }

        if (_hotkeyCapture.IsListening)
        {
            RecordHotkeyButton.Content = "Listening… (Esc cancels)";
            HotkeyHintText.Text = "Hold modifiers, then press the key. Esc cancels.";
        }
        else
        {
            RecordHotkeyButton.Content = string.IsNullOrWhiteSpace(HotkeyChordBox.Text)
                ? "Record shortcut"
                : "Re-record shortcut";
            HotkeyHintText.Text = "Press Record, then the combination once. Esc cancels recording.";
        }
    }

    private void SyncBrowseVisibility()
    {
        var type = SelectedIconType;
        BrowseButton.Visibility = type is "app" or "svg" ? Visibility.Visible : Visibility.Collapsed;
        LucideColorPanel.Visibility = type == "lucide" ? Visibility.Visible : Visibility.Collapsed;
        IconValueBox.Header = type switch
        {
            "app" => "App path / executable",
            "svg" => "SVG path",
            _ => "Lucide icon name",
        };
        IconValueBox.PlaceholderText = type switch
        {
            "app" => "notepad.exe or C:\\…\\app.exe",
            "svg" => "icons/my.svg",
            _ => "wrench · terminal · settings",
        };
    }

    private void ActionTypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncActionFields();
        FieldsChanged?.Invoke();
    }

    private void IconTypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncBrowseVisibility();
        FieldsChanged?.Invoke();
        SchedulePreviewRefresh();
    }

    private void IconValueBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SchedulePreviewRefresh();
    }

    private void SchedulePreviewRefresh()
    {
        if (_suppressPreview || _isClosed)
        {
            return;
        }

        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private async Task RefreshPreviewAsync()
    {
        if (_isClosed)
        {
            return;
        }

        var generation = ++_previewGeneration;
        var icon = BuildIconConfig();
        PreviewStatus.Text = "Loading preview…";

        ImageSource? source = null;
        try
        {
            source = await _iconResolver.ResolveAsync(icon);
        }
        catch
        {
            source = null;
        }

        if (_isClosed || generation != _previewGeneration)
        {
            return;
        }

        PreviewImage.Source = source;
        var hasSource = source is not null;
        PreviewImage.Visibility = hasSource ? Visibility.Visible : Visibility.Collapsed;
        PreviewPlaceholder.Visibility = hasSource ? Visibility.Collapsed : Visibility.Visible;
        PreviewStatus.Text = hasSource
            ? $"Preview · {icon.Type}"
            : "Icon not found — check name or path";
    }

    private IconConfig BuildIconConfig()
    {
        var iconType = SelectedIconType;
        var iconValue = IconValueBox.Text.Trim();
        return new IconConfig
        {
            Type = iconType,
            Name = iconType == "lucide"
                ? (string.IsNullOrWhiteSpace(iconValue) ? "circle" : iconValue)
                : null,
            Path = iconType is "app" or "svg" ? iconValue : null,
            Color = iconType == "lucide" ? _lucideColor : null,
        };
    }

    private void BuildLucideColorSwatches()
    {
        LucideColorHost.Children.Clear();
        var selected = LucidePalette.Swatches.FirstOrDefault(s => s.Id == _lucideColor)
            ?? LucidePalette.Swatches[0];
        LucideColorValue.Text = selected.Label;
        var autoHex = _dark ? "#F2F2F2" : "#2B2B2B";

        foreach (var swatch in LucidePalette.Swatches)
        {
            var captured = swatch;
            var hex = string.IsNullOrEmpty(swatch.Hex) ? autoHex : swatch.Hex;
            var color = Color.FromArgb(255, 242, 242, 242);
            if (LucidePalette.TryParseRgb(hex, out var r, out var g, out var b))
            {
                color = Color.FromArgb(255, r, g, b);
            }

            var button = new Button
            {
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(color),
                BorderThickness = new Thickness(_lucideColor == swatch.Id ? 2 : 1),
                BorderBrush = new SolidColorBrush(
                    _lucideColor == swatch.Id
                        ? Color.FromArgb(255, 96, 205, 255)
                        : Color.FromArgb(80, 255, 255, 255)),
            };
            ToolTipService.SetToolTip(button, swatch.Label);
            AutomationProperties.SetName(button, $"Icon color {swatch.Label}");
            button.Click += (_, _) =>
            {
                _lucideColor = captured.Id;
                BuildLucideColorSwatches();
                SchedulePreviewRefresh();
            };
            LucideColorHost.Children.Add(button);
        }
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e) => _ = BrowseAsync();

    private async Task BrowseAsync()
    {
        var type = SelectedIconType;
        var presenter = _appWindow.Presenter as OverlappedPresenter;
        var wasAlwaysOnTop = presenter?.IsAlwaysOnTop ?? false;

        _isBrowsing = true;
        try
        {
            ErrorLog.Write($"browse-open type={type}");

            // Always-on-top parents can hide the shell picker behind the overlay,
            // which looks like a freeze/crash.
            if (presenter is not null)
            {
                presenter.IsAlwaysOnTop = false;
            }

            var picker = new FileOpenPicker(_appWindow.Id)
            {
                ViewMode = PickerViewMode.List,
            };

            if (type == "svg")
            {
                picker.FileTypeFilter.Add(".svg");
            }
            else
            {
                // Do not add "*" — the WinAppSDK picker rejects some wildcard filters.
                picker.FileTypeFilter.Add(".exe");
                picker.FileTypeFilter.Add(".lnk");

                var startMenuPrograms = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    "Programs");
                if (Directory.Exists(startMenuPrograms))
                {
                    picker.SuggestedFolder = startMenuPrograms;
                }
            }

            var file = await picker.PickSingleFileAsync();
            ErrorLog.Write($"browse-done cancelled={file is null}");
            if (file is null || _isClosed)
            {
                return;
            }

            IconValueBox.Text = file.Path;
            await RefreshPreviewAsync();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("browse-failed", ex);
            if (!_isClosed)
            {
                ErrorBar.Title = "Couldn’t browse";
                ErrorBar.Message = ex.Message;
                ErrorBar.IsOpen = true;
            }
        }
        finally
        {
            _isBrowsing = false;
            if (presenter is not null)
            {
                presenter.IsAlwaysOnTop = wasAlwaysOnTop;
            }
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorBar.IsOpen = false;
        try
        {
            var item = BuildItem();
            Finished?.Invoke(EditResult.Saved, item);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "Can’t save";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        Finished?.Invoke(EditResult.Cleared, null);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Finished?.Invoke(EditResult.Cancel, null);
    }

    public ActionItemConfig BuildItem()
    {
        var actionType = SelectedActionType;
        var primary = CommandBox.Text.Trim();
        var name = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = _key;
        }

        var action = new ActionConfig { Type = actionType };
        switch (actionType)
        {
            case "grid":
                if (string.IsNullOrWhiteSpace(primary))
                {
                    throw new InvalidOperationException("Grid id is required.");
                }

                action.GridId = primary;
                break;
            case "hotkey":
                StopHotkeyCapture();
                if (_recordedHotkey is null || string.IsNullOrWhiteSpace(_recordedHotkey.Key))
                {
                    throw new InvalidOperationException("Record a shortcut before saving.");
                }

                action.Key = _recordedHotkey.Key;
                action.Modifiers = _recordedHotkey.Modifiers is { Count: > 0 }
                    ? _recordedHotkey.Modifiers.ToList()
                    : null;
                if (!HotkeyChord.TryParse(
                        new HotkeyConfig { Modifiers = action.Modifiers ?? [], Key = action.Key },
                        out _,
                        out _))
                {
                    throw new InvalidOperationException(
                        "Invalid hotkey — use modifiers Alt/Ctrl/Shift/Win and a key like S, Space, or F5.");
                }

                break;
            default:
                if (string.IsNullOrWhiteSpace(primary))
                {
                    throw new InvalidOperationException("Command is required.");
                }

                action.Command = primary;
                action.Args = ParseArgs(ArgsBox.Text);
                action.WorkingDirectory = !string.IsNullOrWhiteSpace(CwdBox.Text)
                    ? CwdBox.Text.Trim()
                    : null;
                break;
        }

        return new ActionItemConfig
        {
            Key = _key,
            Name = name,
            Icon = BuildIconConfig(),
            Action = action,
        };
    }

    private static List<string>? ParseArgs(string text)
    {
        var parts = CommandLineArgs.Split(text);
        return parts.Count == 0 ? null : parts;
    }
}
