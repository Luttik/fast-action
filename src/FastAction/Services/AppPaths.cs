using System.Runtime.InteropServices;

namespace FastAction.Services;

public static class AppPaths
{
    private const int AppModelErrorNoPackage = 15700;

    /// <summary>True for the Microsoft Store (MSIX) build, false for the WinGet/installer build.</summary>
    public static bool IsPackaged { get; } = DetectPackage();

    /// <summary>
    /// Where the installer build keeps config.yaml. An MSIX app's new files here are silently
    /// redirected to a private folder that Explorer doesn't show, so the Store build uses its own.
    /// </summary>
    public static string UnpackagedDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FastAction");

    /// <summary>Folder holding config.yaml, custom icons and logs.</summary>
    public static string DataDirectory { get; } = IsPackaged
        ? Windows.Storage.ApplicationData.Current.LocalFolder.Path
        : UnpackagedDataDirectory;

    private static bool DetectPackage()
    {
        var length = 0;
        return GetCurrentPackageFullName(ref length, IntPtr.Zero) != AppModelErrorNoPackage;
    }

    [DllImport("kernel32.dll")]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, IntPtr packageFullName);
}
