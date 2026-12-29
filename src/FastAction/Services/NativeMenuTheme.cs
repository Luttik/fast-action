using System.Runtime.InteropServices;

namespace FastAction.Services;

/// <summary>
/// Gives classic Windows menus, such as the tray menu, a dark or light look. Windows has no
/// documented call for this. The tray library does the same in its next version (2.5).
/// </summary>
public static class NativeMenuTheme
{
    // The entry points below mean something else before Windows 10 version 1903.
    private const int FirstSupportedBuild = 18362;
    private const int ForceDark = 2;
    private const int ForceLight = 3;

    public static void Apply(bool dark)
    {
        if (Environment.OSVersion.Version.Build < FirstSupportedBuild)
        {
            return;
        }

        try
        {
            _ = SetPreferredAppMode(dark ? ForceDark : ForceLight);
            FlushMenuThemes();
        }
        catch (EntryPointNotFoundException)
        {
            // Cosmetic only: the menu keeps its default look.
        }
    }

    [DllImport("uxtheme.dll", EntryPoint = "#135", ExactSpelling = true)]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#136", ExactSpelling = true)]
    private static extern void FlushMenuThemes();
}
