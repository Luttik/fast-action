#Requires -Version 5.1
<#
.SYNOPSIS
  Install the unsigned Store package on a clean machine and check that it works. Used by CI.

.DESCRIPTION
  Turns on developer mode, so an unpacked package can be registered without a
  certificate. Meant for throwaway machines only.
#>
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $Package)

$ErrorActionPreference = "Stop"
$installerData = Join-Path $env:LOCALAPPDATA "FastAction"
if (Test-Path $installerData) {
    throw "Found existing data in $installerData. This script is meant for a clean machine."
}

$unlock = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock"
New-Item $unlock -Force | Out-Null
Set-ItemProperty $unlock AllowDevelopmentWithoutDevLicense 1 -Type DWord

$unpacked = Join-Path ([IO.Path]::GetTempPath()) "fast-action-package"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($Package, $unpacked)
$manifestPath = Join-Path $unpacked "AppxManifest.xml"

# Pretend the installer version was used before, with a recognisable config.
New-Item -ItemType Directory $installerData | Out-Null
(Get-Content (Join-Path $unpacked "Assets\config.example.yaml") -Raw).Replace("title: Home", "title: Carried over") |
    Set-Content (Join-Path $installerData "config.yaml") -Encoding utf8

Add-AppxPackage -Register $manifestPath
$name = ([xml](Get-Content $manifestPath -Raw)).Package.Identity.Name
$installed = Get-AppxPackage -Name $name
if (-not $installed) { throw "The package was not registered." }

try {
    Start-Process "shell:AppsFolder\$($installed.PackageFamilyName)!App"
    Start-Sleep -Seconds 10
    if (-not (Get-Process FastAction -ErrorAction SilentlyContinue)) { throw "The packaged app is not running." }
    Write-Output "PASS packaged app runs"

    $data = Join-Path $env:LOCALAPPDATA "Packages\$($installed.PackageFamilyName)\LocalState"
    $config = Join-Path $data "config.yaml"
    if (-not (Test-Path $config)) { throw "No config.yaml in $data." }
    if ((Get-Content $config -Raw) -notmatch "Carried over") { throw "The installer version's config was not copied." }
    Write-Output "PASS existing config carried over"

    $task = "HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\$($installed.PackageFamilyName)\FastActionStartup"
    $state = (Get-ItemProperty $task).State
    if ($state -ne 2) { throw "The startup task is not enabled (state $state)." }
    Write-Output "PASS starts at sign-in"

    $crashLog = Join-Path $data "crash.log"
    if (Test-Path $crashLog) { throw "The app logged a crash:`n$(Get-Content $crashLog -Raw)" }
    Write-Output "PASS no crashes logged"
}
finally {
    Get-Process FastAction -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-AppxPackage $installed.PackageFullName
}
