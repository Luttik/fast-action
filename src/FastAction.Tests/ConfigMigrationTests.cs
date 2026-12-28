using FastAction.Services;
using Xunit;

namespace FastAction.Tests;

public sealed class ConfigMigrationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fast-action-tests").FullName;
    private readonly string _source;
    private readonly string _target;

    public ConfigMigrationTests()
    {
        _source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        _target = Path.Combine(_root, "target");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void CopiesConfigAndIcons_ButNotLogs()
    {
        Directory.CreateDirectory(Path.Combine(_source, "icons"));
        File.WriteAllText(Path.Combine(_source, "config.yaml"), "mine");
        File.WriteAllText(Path.Combine(_source, "icons", "my.svg"), "<svg/>");
        File.WriteAllText(Path.Combine(_source, "crash.log"), "old");

        Assert.True(ConfigMigration.CopyIfMissing(_source, _target));

        Assert.Equal("mine", File.ReadAllText(Path.Combine(_target, "config.yaml")));
        Assert.True(File.Exists(Path.Combine(_target, "icons", "my.svg")));
        Assert.False(File.Exists(Path.Combine(_target, "crash.log")));
    }

    [Fact]
    public void NeverReplacesAnExistingConfig()
    {
        Directory.CreateDirectory(_target);
        File.WriteAllText(Path.Combine(_source, "config.yaml"), "old");
        File.WriteAllText(Path.Combine(_target, "config.yaml"), "current");

        Assert.False(ConfigMigration.CopyIfMissing(_source, _target));
        Assert.Equal("current", File.ReadAllText(Path.Combine(_target, "config.yaml")));
    }

    [Fact]
    public void DoesNothingWithoutAnEarlierInstall() =>
        Assert.False(ConfigMigration.CopyIfMissing(Path.Combine(_root, "missing"), _target));
}
