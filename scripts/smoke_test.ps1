#Requires -Version 5.1
<#
.SYNOPSIS
  Launch the built app for real and check that the main flows work. Used by CI.

.DESCRIPTION
  Uses the real %LOCALAPPDATA%\FastAction folder, so it refuses to run where a
  config already exists.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [string] $ScreenshotPath
)

$ErrorActionPreference = "Stop"
$data = Join-Path $env:LOCALAPPDATA "FastAction"
if (Test-Path (Join-Path $data "config.yaml")) {
    throw "Found an existing config in $data. This script is meant for a clean machine."
}

function Invoke-SelfTest([string] $Name) {
    $process = Start-Process $Exe -ArgumentList "--$Name" -PassThru
    if (-not $process.WaitForExit(60000)) {
        $process.Kill()
        throw "$Name did not finish within 60 seconds."
    }

    $result = Get-Content (Join-Path $data "$Name-result.txt") -Raw
    if (-not $result.StartsWith("PASS")) { throw "${Name}: $result" }
    Write-Output "PASS $Name"
}

function Save-Screenshot([string] $Path) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save($Path)
    $graphics.Dispose()
    $bitmap.Dispose()
}

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class OverlayProbe
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);

    // Largest visible window of the process: "frameWidth frameHeight style exStyle", or null.
    public static string Describe(int processId)
    {
        string result = null;
        int largest = 10000;
        EnumWindows((hwnd, param) =>
        {
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            Rect window, client;
            if (owner != processId || !IsWindowVisible(hwnd)) return true;
            GetWindowRect(hwnd, out window);
            GetClientRect(hwnd, out client);
            int width = window.Right - window.Left, height = window.Bottom - window.Top;
            if (width * height <= largest) return true;
            largest = width * height;
            result = String.Format("{0} {1} 0x{2:X8} 0x{3:X8}", width - client.Right, height - client.Bottom,
                GetWindowLong(hwnd, -16), GetWindowLong(hwnd, -20));
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
"@

# First launch on a clean machine, then a second launch while it runs.
$first = Start-Process $Exe -PassThru
try {
    Start-Sleep -Seconds 6
    if ($first.HasExited) { throw "The app exited right after its first launch." }
    if (-not (Test-Path (Join-Path $data "config.yaml"))) { throw "First launch did not create config.yaml." }

    $second = Start-Process $Exe -PassThru
    if (-not $second.WaitForExit(15000)) {
        $second.Kill()
        throw "A second copy kept running."
    }
    if ($first.HasExited) { throw "The first copy stopped when a second one was launched." }
    Write-Output "PASS single copy"

    Start-Sleep -Seconds 2
    if ($ScreenshotPath) { Save-Screenshot $ScreenshotPath }

    # Any difference between the window and its content is a frame drawn by Windows.
    $frame = [OverlayProbe]::Describe($first.Id)
    if (-not $frame) { throw "The overlay is not visible." }
    if (-not $frame.StartsWith("0 0 ")) { throw "Windows draws a frame around the overlay (width height style exstyle): $frame" }
    Write-Output "PASS no window frame"
}
finally {
    if (-not $first.HasExited) { $first.Kill(); $first.WaitForExit() }
}

Invoke-SelfTest "smoke-icons"
Invoke-SelfTest "smoke-edit"

$crashLog = Join-Path $data "crash.log"
if (Test-Path $crashLog) { throw "The app logged a crash:`n$(Get-Content $crashLog -Raw)" }
Write-Output "PASS no crashes logged"
