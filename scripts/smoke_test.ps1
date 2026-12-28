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
}
finally {
    if (-not $first.HasExited) { $first.Kill(); $first.WaitForExit() }
}

Invoke-SelfTest "smoke-icons"
Invoke-SelfTest "smoke-edit"

$crashLog = Join-Path $data "crash.log"
if (Test-Path $crashLog) { throw "The app logged a crash:`n$(Get-Content $crashLog -Raw)" }
Write-Output "PASS no crashes logged"
