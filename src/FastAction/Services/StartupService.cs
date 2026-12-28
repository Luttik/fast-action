using Microsoft.Win32;
using Windows.ApplicationModel;

namespace FastAction.Services;

/// <summary>
/// Launch at sign-in. The installer build uses the per-user Run key (value name must match
/// installer/FastAction.iss). MSIX keeps registry writes private to the app, so the Store
/// build uses the StartupTask declared in Package.appxmanifest.
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FastAction";
    private const string StartupTaskId = "FastActionStartup";

    /// <summary>Idempotently applies the setting.</summary>
    /// <returns>The state Windows ended up in, which the user or a policy can override.</returns>
    public static async Task<bool> SetEnabledAsync(bool enabled)
    {
        if (!AppPaths.IsPackaged)
        {
            SetRunKey(enabled);
            return enabled;
        }

        var task = await StartupTask.GetAsync(StartupTaskId);
        if (enabled && task.State == StartupTaskState.Disabled)
        {
            await task.RequestEnableAsync();
        }
        else if (!enabled && task.State == StartupTaskState.Enabled)
        {
            task.Disable();
        }

        return task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
    }

    private static void SetRunKey(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("Could not open the startup registry key.");

        if (enabled)
        {
            key.SetValue(ValueName, $"\"{GetExecutablePath()}\"");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static string GetExecutablePath() =>
        Environment.ProcessPath
        ?? throw new InvalidOperationException("Could not determine the current executable path.");
}
