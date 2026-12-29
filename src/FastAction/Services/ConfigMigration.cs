namespace FastAction.Services;

/// <summary>Carries an installer user's setup over to the Store build on its first launch.</summary>
public static class ConfigMigration
{
    private const string ConfigFileName = "config.yaml";

    /// <summary>Copies config.yaml and custom SVG icons. The source is left untouched.</summary>
    /// <returns>True when a config was copied.</returns>
    public static bool CopyIfMissing(string sourceDirectory, string targetDirectory)
    {
        var sourceConfig = Path.Combine(sourceDirectory, ConfigFileName);
        var targetConfig = Path.Combine(targetDirectory, ConfigFileName);
        if (File.Exists(targetConfig) || !File.Exists(sourceConfig))
        {
            return false;
        }

        Directory.CreateDirectory(targetDirectory);
        foreach (var icon in Directory.EnumerateFiles(sourceDirectory, "*.svg", SearchOption.AllDirectories))
        {
            var target = Path.Combine(targetDirectory, Path.GetRelativePath(sourceDirectory, icon));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(icon, target, overwrite: true);
        }

        // Last, so an interrupted copy is retried on the next launch.
        File.Copy(sourceConfig, targetConfig);
        return true;
    }
}
