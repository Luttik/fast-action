using FastAction.Models;
using FastAction.Services;
using Xunit;

namespace FastAction.Tests;

public sealed class ConfigServiceTests : IDisposable
{
    private const string BrokenYaml = "grids:\n  - id: home\n    items: [ my precious setup";

    private readonly string _directory = Directory.CreateTempSubdirectory("fast-action-tests").FullName;
    private readonly ConfigService _service;

    public ConfigServiceTests() => _service = new ConfigService(_directory);

    public void Dispose()
    {
        _service.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void FirstRun_CreatesAWorkingConfig()
    {
        _service.Initialize();

        Assert.True(_service.IsFirstRun);
        Assert.Null(_service.LoadError);
        Assert.True(File.Exists(_service.ConfigPath));
    }

    [Fact]
    public void BrokenConfig_IsLeftAloneAtStartup()
    {
        File.WriteAllText(_service.ConfigPath, BrokenYaml);

        _service.Initialize();

        Assert.NotNull(_service.LoadError);
        Assert.NotEmpty(_service.Config.Grids);
        Assert.Equal(BrokenYaml, File.ReadAllText(_service.ConfigPath));
    }

    [Fact]
    public void BrokenConfig_IsBackedUpBeforeTheFirstSave()
    {
        File.WriteAllText(_service.ConfigPath, BrokenYaml);
        _service.Initialize();

        _service.UpdateAppearance(theme: "dark");
        _service.UpdateAppearance(theme: "light");

        var backup = Assert.Single(Directory.GetFiles(_directory, "config.invalid-*.yaml"));
        Assert.Equal(BrokenYaml, File.ReadAllText(backup));
        Assert.Null(_service.LoadError);
    }

    [Fact]
    public void TileBackground_IsOnByDefaultAndIsSaved()
    {
        File.WriteAllText(
            _service.ConfigPath,
            "appearance:\n  theme: dark\ngrids:\n  - id: home\n    items: []\n");
        _service.Initialize();
        Assert.True(_service.Config.Appearance.TileBackground);

        _service.UpdateAppearance(tileBackground: false);
        _service.Reload();

        Assert.False(_service.Config.Appearance.TileBackground);
        Assert.Equal("dark", _service.Config.Appearance.Theme);
    }

    [Fact]
    public void FailedReload_KeepsTheLastGoodConfig()
    {
        _service.Initialize();
        var before = _service.Config;
        File.WriteAllText(_service.ConfigPath, "grids:");

        Assert.ThrowsAny<Exception>(_service.Reload);
        Assert.Same(before, _service.Config);
    }

    [Fact]
    public async Task BrokenLiveEdit_IsReported()
    {
        _service.Initialize();
        var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.LoadFailed += (_, args) => failed.TrySetResult(args.Message);

        await File.WriteAllTextAsync(_service.ConfigPath, BrokenYaml);

        Assert.NotEmpty(await failed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void SavedItem_SurvivesAReload()
    {
        _service.Initialize();
        _service.UpsertItem("home", new ActionItemConfig
        {
            Key = "q",
            Name = "Folder",
            Action = new ActionConfig { Command = "explorer.exe", Args = [@"C:\my folder"] },
        });

        _service.Reload();

        var item = Assert.Single(_service.GetGrid("home")!.Items, i => i.Key == "Q");
        Assert.Equal([@"C:\my folder"], item.Action.Args);
    }

    [Fact]
    public void UpdateHotkey_RejectsPlainLetters()
    {
        _service.Initialize();

        Assert.Throws<InvalidOperationException>(() => _service.UpdateHotkey(new HotkeyConfig { Modifiers = [], Key = "A" }));
    }

    [Fact]
    public void ShippedConfig_OnlyUsesThingsThatExist()
    {
        _service.Initialize();
        var icons = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", "lucide");

        foreach (var item in _service.Config.Grids.SelectMany(g => g.Items))
        {
            if (item.Icon.Type == "lucide")
            {
                Assert.True(File.Exists(Path.Combine(icons, item.Icon.Name + ".svg")), $"Missing icon {item.Icon.Name}");
            }

            if (item.Action.Type == "grid")
            {
                Assert.NotNull(_service.GetGrid(item.Action.GridId!));
            }

            if (item.Action.Type == "hotkey")
            {
                Assert.True(HotkeyChord.TryParse(
                    new HotkeyConfig { Modifiers = item.Action.Modifiers ?? [], Key = item.Action.Key! }, out _, out _));
            }
        }
    }
}
