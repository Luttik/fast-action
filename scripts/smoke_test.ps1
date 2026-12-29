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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    private static IntPtr Find(int processId, string titlePrefix, string className)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, param) =>
        {
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            if (owner != processId) return true;
            var text = new StringBuilder(256);
            if (titlePrefix != null) GetWindowText(hwnd, text, 256); else GetClassName(hwnd, text, 256);
            bool match = titlePrefix != null
                ? text.ToString().StartsWith(titlePrefix)
                : text.ToString() == className && IsWindowVisible(hwnd);
            if (match) found = hwnd;
            return !match;
        }, IntPtr.Zero);
        return found;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(
        IntPtr hwnd, uint message, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    // What Windows Settings sends after changing between light and dark.
    public static void AnnounceThemeChange()
    {
        IntPtr result;
        SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 2000, out result);
    }

    public static int[] TopLeft(IntPtr hwnd)
    {
        Rect rect;
        GetWindowRect(hwnd, out rect);
        return new[] { rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top };
    }

    public static void CloseMenu(IntPtr menu)
    {
        PostMessage(menu, 0x100, (IntPtr)0x1B, IntPtr.Zero);
        System.Threading.Thread.Sleep(500);
    }

    public static IntPtr OpenTrayMenu(int processId)
    {
        IntPtr tray = Find(processId, "H.NotifyIcon_", null);
        if (tray == IntPtr.Zero) throw new Exception("No tray icon.");
        PostMessage(tray, 0x400, IntPtr.Zero, (IntPtr)0x205);
        IntPtr menu = IntPtr.Zero;
        for (int i = 0; i < 50 && menu == IntPtr.Zero; i++)
        {
            System.Threading.Thread.Sleep(100);
            menu = Find(processId, null, "#32768");
        }
        if (menu == IntPtr.Zero) throw new Exception("The tray menu did not open.");
        System.Threading.Thread.Sleep(500);
        return menu;
    }

    // Right-clicks the tray icon and picks the nth item with the keyboard, like a user would.
    public static void PickTrayItem(int processId, int position)
    {
        IntPtr menu = OpenTrayMenu(processId);
        for (int i = 0; i < position; i++) PostMessage(menu, 0x100, (IntPtr)0x28, IntPtr.Zero);
        PostMessage(menu, 0x100, (IntPtr)0x0D, IntPtr.Zero);
        System.Threading.Thread.Sleep(2000);
    }

    private static Rect LargestWindow(int processId)
    {
        Rect largest = new Rect();
        EnumWindows((hwnd, param) =>
        {
            uint owner;
            Rect rect;
            GetWindowThreadProcessId(hwnd, out owner);
            if (owner == processId && IsWindowVisible(hwnd) && GetWindowRect(hwnd, out rect)
                && rect.Bottom - rect.Top > largest.Bottom - largest.Top) largest = rect;
            return true;
        }, IntPtr.Zero);
        return largest;
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, IntPtr extra);

    public static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(200);
        mouse_event(2, 0, 0, 0, IntPtr.Zero);
        mouse_event(4, 0, 0, 0, IntPtr.Zero);
        System.Threading.Thread.Sleep(1500);
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    // Real mouse input; SetCursorPos alone doesn't reach apps that use pointer input.
    private static void MoveMouse(int x, int y)
    {
        uint absoluteX = (uint)((x * 65536 + 32768) / GetSystemMetrics(0));
        uint absoluteY = (uint)((y * 65536 + 32768) / GetSystemMetrics(1));
        mouse_event(0x8001, absoluteX, absoluteY, 0, IntPtr.Zero);
    }

    public static void Drag(int x, int y, int toX, int toY)
    {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(200);
        mouse_event(2, 0, 0, 0, IntPtr.Zero);
        for (int i = 1; i <= 10; i++)
        {
            MoveMouse(x + (toX - x) * i / 10, y + (toY - y) * i / 10);
            System.Threading.Thread.Sleep(30);
        }
        System.Threading.Thread.Sleep(200);
        mouse_event(4, 0, 0, 0, IntPtr.Zero);
        System.Threading.Thread.Sleep(500);
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);

    // "Animation effects" in Windows Settings, which can be off on a server.
    public static void SetAnimations(bool on)
    {
        SystemParametersInfo(0x1043, 0, (IntPtr)(on ? 1 : 0), 2);
    }

    // Press a key and return the window height every few milliseconds after it.
    public static int[] PressAndWatch(int processId, byte key)
    {
        var heights = new System.Collections.Generic.List<int>();
        keybd_event(key, 0, 0, IntPtr.Zero);
        keybd_event(key, 0, 2, IntPtr.Zero);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 1500)
        {
            int height = Height(processId);
            if (heights.Count == 0 || heights[heights.Count - 1] != height) heights.Add(height);
            System.Threading.Thread.Sleep(5);
        }
        return heights.ToArray();
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);

    public static void Press(byte key, bool shift)
    {
        if (shift) keybd_event(0x10, 0, 0, IntPtr.Zero);
        keybd_event(key, 0, 0, IntPtr.Zero);
        keybd_event(key, 0, 2, IntPtr.Zero);
        if (shift) keybd_event(0x10, 0, 2, IntPtr.Zero);
        System.Threading.Thread.Sleep(1500);
    }

    public static int[] Bounds(int processId)
    {
        Rect rect = LargestWindow(processId);
        return new[] { rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top };
    }

    public static int Height(int processId)
    {
        Rect rect = LargestWindow(processId);
        return rect.Bottom - rect.Top;
    }

    public static int[] BottomLeft(int processId)
    {
        Rect rect = LargestWindow(processId);
        return new[] { rect.Left, rect.Bottom };
    }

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

    # Tray menu: 1 Open overlay, 2 Settings, 3 Open config folder, 4 Reload config, 5 Start with Windows, 6 Exit
    $gridHeight = [OverlayProbe]::Height($first.Id)
    [OverlayProbe]::PickTrayItem($first.Id, 2)
    $settingsHeight = [OverlayProbe]::Height($first.Id)
    if ($settingsHeight -le $gridHeight) { throw "Tray > Settings did nothing ($gridHeight -> $settingsHeight)." }
    Write-Output "PASS tray: Settings"

    if ((Get-Content (Join-Path $data "config.yaml") -Raw) -notmatch "(?m)^\s*opacity: 80") {
        throw "Opening the app changed the opacity setting."
    }
    Write-Output "PASS settings unchanged by opening them"

    [OverlayProbe]::PickTrayItem($first.Id, 5)
    $run = Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
    if ($run.PSObject.Properties.Name -contains "FastAction") { throw "Tray > Start with Windows did nothing." }
    if ((Get-Content (Join-Path $data "config.yaml") -Raw) -notmatch "(?i)runOnStartup: false") {
        throw "Tray > Start with Windows was not saved."
    }
    Write-Output "PASS tray: Start with Windows"

    [OverlayProbe]::PickTrayItem($first.Id, 6)
    if (-not $first.WaitForExit(10000)) { throw "Tray > Exit did nothing." }
    Write-Output "PASS tray: Exit"
}
finally {
    if (-not $first.HasExited) { $first.Kill(); $first.WaitForExit() }
}

# A theme that differs from Windows has to be right from the first frame.
$config = Join-Path $data "config.yaml"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
function Get-Brightness([int] $X, [int] $Y) {
    $pixel = New-Object System.Drawing.Bitmap 1, 1
    $graphics = [System.Drawing.Graphics]::FromImage($pixel)
    $graphics.CopyFromScreen($X, $Y, 0, 0, $pixel.Size)
    $pixel.GetPixel(0, 0).GetBrightness()
    $graphics.Dispose()
    $pixel.Dispose()
}

# Without acrylic the background is exactly this color, whatever the opacity.
$solid = @{ dark = 32 / 255; light = 243 / 255 }
foreach ($case in "dark true", "light true", "dark false", "light false") {
    $theme, $acrylic = $case -split " "
    (Get-Content $config -Raw) -replace "(?m)^(\s*)theme:.*$", "`$1theme: $theme" `
        -replace "(?m)^(\s*)acrylic:.*$", "`$1acrylic: $acrylic" | Set-Content $config -Encoding utf8
    $app = Start-Process $Exe -PassThru
    try {
        Start-Sleep -Seconds 4
        [OverlayProbe]::PickTrayItem($app.Id, 1)
        $corner = [OverlayProbe]::BottomLeft($app.Id)
        $brightness = Get-Brightness ($corner[0] + 14) ($corner[1] - 8)
        if (($brightness -lt 0.5) -ne ($theme -eq "dark")) { throw "The $theme theme has the wrong background ($brightness)." }
        if ($acrylic -eq "false" -and [Math]::Abs($brightness - $solid[$theme]) -gt 0.01) {
            throw "The $theme theme without acrylic should be $($solid[$theme]), not $brightness."
        }
        Write-Output "PASS $theme theme (acrylic: $acrylic)"
    }
    finally {
        if (-not $app.HasExited) { $app.Kill(); $app.WaitForExit() }
    }
}

# The tray menu follows Windows, also when it changes while the app runs.
$personalize = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
if (-not (Test-Path $personalize)) { New-Item $personalize -Force | Out-Null }
$before = (Get-ItemProperty $personalize).AppsUseLightTheme
$app = Start-Process $Exe -PassThru
try {
    Start-Sleep -Seconds 4
    foreach ($theme in "dark", "light", "dark") {
        Set-ItemProperty $personalize AppsUseLightTheme ([int]($theme -eq "light")) -Type DWord
        [OverlayProbe]::AnnounceThemeChange()
        Start-Sleep -Seconds 2
        $menu = [OverlayProbe]::OpenTrayMenu($app.Id)
        $bounds = [OverlayProbe]::TopLeft($menu)
        $brightness = Get-Brightness ($bounds[0] + 10) ($bounds[1] + 10)
        [OverlayProbe]::CloseMenu($menu)
        if (($brightness -lt 0.5) -ne ($theme -eq "dark")) { throw "The tray menu is not $theme ($brightness)." }
        Write-Output "PASS $theme tray menu"
    }
}
finally {
    if (-not $app.HasExited) { $app.Kill(); $app.WaitForExit() }
    if ($null -eq $before) { Remove-ItemProperty $personalize AppsUseLightTheme }
    else { Set-ItemProperty $personalize AppsUseLightTheme $before -Type DWord }
    [OverlayProbe]::AnnounceThemeChange()
}

function Get-Center([int[]] $Bounds) { $Bounds[0] + [int][Math]::Floor($Bounds[2] / 2) }

# Clicks a tile in the first column and returns the new window bounds. Tries two heights, further
# apart than the gap between rows, because the settings scroll on a small screen.
function Open-TileEditor([int] $ProcessId, [int[]] $Settings) {
    foreach ($fromBottom in 60, 40) {
        [OverlayProbe]::Click((Get-Center $Settings) - 130, $Settings[1] + $Settings[3] - $fromBottom)
        $bounds = [OverlayProbe]::Bounds($ProcessId)
        if ($bounds[2] -gt $Settings[2]) { break }
    }
    $bounds
}

[OverlayProbe]::SetAnimations($true)

# Closing on focus loss, keyboard shortcuts, staying in place, and the editor next to the grid.
$app = Start-Process $Exe -PassThru
try {
    Start-Sleep -Seconds 4
    # Twice, because Windows sends other events when a window is shown again.
    foreach ($time in 1, 2) {
        [OverlayProbe]::PickTrayItem($app.Id, 1)
        if (-not [OverlayProbe]::Describe($app.Id)) { throw "Tray > Open overlay did nothing (time $time)." }
        [OverlayProbe]::Click(5, 5)
        if ([OverlayProbe]::Describe($app.Id)) { throw "The overlay stayed open after clicking elsewhere (time $time)." }
    }
    Write-Output "PASS overlay closes when it loses focus"

    [OverlayProbe]::PickTrayItem($app.Id, 1)
    $start = [OverlayProbe]::Bounds($app.Id)
    [OverlayProbe]::Drag($start[0] + 40, $start[1] + 18, $start[0] - 20, $start[1] - 82)
    $grid = [OverlayProbe]::Bounds($app.Id)
    if ($grid[0] -gt $start[0] - 40 -or $grid[1] -gt $start[1] - 80) { throw "Dragging failed: $start -> $grid" }

    # Slash and question mark, on the US layout that CI uses.
    [OverlayProbe]::Press(0xBF, $false)
    $settings = [OverlayProbe]::Bounds($app.Id)
    if ($settings[3] -le $grid[3]) { throw "/ did not open the settings." }
    # Grows around its center, but stays on the screen.
    $work = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $top = $grid[1] + [int][Math]::Floor($grid[3] / 2) - [int][Math]::Floor($settings[3] / 2)
    $top = [Math]::Max($work.Top, [Math]::Min($top, $work.Bottom - $settings[3]))
    if ([Math]::Abs((Get-Center $settings) - (Get-Center $grid)) -gt 1 -or [Math]::Abs($settings[1] - $top) -gt 1) {
        throw "The settings did not open around the grid: $grid -> $settings (expected top $top)"
    }
    [OverlayProbe]::Press(0xBF, $true)
    $closed = [OverlayProbe]::Bounds($app.Id)
    if ("$closed" -ne "$grid") { throw "Closing the settings with ? did not restore the window: $grid -> $closed" }
    Write-Output "PASS / and ? toggle the settings without moving the window"

    foreach ($step in "opening", "closing") {
        $heights = [OverlayProbe]::PressAndWatch($app.Id, 0xBF)
        if ($heights.Count -lt 4) { throw "No transition when $step the settings: $heights" }
        $sorted = $heights | Sort-Object -Descending:($step -eq "closing")
        if ("$heights" -ne "$sorted") { throw "The window jumps back and forth when $step the settings: $heights" }
        Write-Output "PASS transition when $step the settings ($heights)"
    }
    $closed = [OverlayProbe]::Bounds($app.Id)
    if ("$closed" -ne "$grid") { throw "The transition did not restore the window: $grid -> $closed" }

    [OverlayProbe]::Press(0xBF, $false)
    $settings = [OverlayProbe]::Bounds($app.Id)
    $editing = Open-TileEditor $app.Id $settings
    if ($editing[2] -lt $settings[2] + 300) { throw "Clicking a tile in settings did not open the editor: $settings -> $editing" }
    Write-Output "PASS clicking a tile in settings opens the editor next to the grid"

    [OverlayProbe]::Press(0x1B, $false)
    $closed = [OverlayProbe]::Bounds($app.Id)
    if ("$closed" -ne "$settings") { throw "Esc did not close only the editor: $settings -> $closed" }
    Write-Output "PASS Esc closes the editor first"

    $editing = Open-TileEditor $app.Id $settings
    if ($editing[2] -lt $settings[2] + 300) { throw "The editor did not open a second time: $settings -> $editing" }
    [OverlayProbe]::Click(5, 5)
    if ([OverlayProbe]::Describe($app.Id)) { throw "The overlay stayed open after leaving the editor." }
    Write-Output "PASS overlay with editor closes when it loses focus"
}
finally {
    if (-not $app.HasExited) { $app.Kill(); $app.WaitForExit() }
}

Invoke-SelfTest "smoke-icons"
Invoke-SelfTest "smoke-edit"

$crashLog = Join-Path $data "crash.log"
if (Test-Path $crashLog) { throw "The app logged a crash:`n$(Get-Content $crashLog -Raw)" }
Write-Output "PASS no crashes logged"
