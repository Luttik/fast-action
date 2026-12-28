namespace FastAction.Services;

public static class AppPaths
{
    /// <summary>Folder holding config.yaml, custom icons and logs.</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FastAction");
}
