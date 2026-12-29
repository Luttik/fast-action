$ErrorActionPreference = "Continue"
$src = Get-Content scripts/smoke_test.ps1 -Raw
$code = [regex]::Match($src, '(?s)@"\r?\n(.*?)\r?\n"@').Groups[1].Value
$code = $code.Replace("private static extern bool SetCursorPos","public static extern bool SetCursorPos")
Add-Type -TypeDefinition $code
Add-Type -Name Mouse -Namespace N -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$exe = (Get-ChildItem src/FastAction/bin -Recurse -Filter FastAction.exe | Select-Object -First 1).FullName
$config = Join-Path $env:LOCALAPPDATA "FastAction\config.yaml"
function Shot($p, $name) {
  $b = [OverlayProbe]::Bounds($p.Id); if (-not $b) { Write-Output "NOWINDOW $name"; return }
  $m = 24; $bmp = New-Object System.Drawing.Bitmap ($b[2]+2*$m), ($b[3]+2*$m)
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b[0]-$m, $b[1]-$m, 0, 0, $bmp.Size)
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $s = [Convert]::ToBase64String($ms.ToArray()); Write-Output "INFO $name $($b -join ',') $([OverlayProbe]::Describe($p.Id))"
  for ($i=0; $i -lt $s.Length; $i+=4000) { Write-Output "IMG $name $($s.Substring($i,[Math]::Min(4000,$s.Length-$i)))" }
}
function Start-App { $p = Start-Process $exe -PassThru; Start-Sleep 5; $p }

function Region($x,$y,$w,$h,$name) {
  $bmp = New-Object System.Drawing.Bitmap $w, $h; $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($x,$y,0,0,$bmp.Size)
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $s=[Convert]::ToBase64String($ms.ToArray())
  for ($i=0; $i -lt $s.Length; $i+=4000) { Write-Output "IMG $name $($s.Substring($i,[Math]::Min(4000,$s.Length-$i)))" }
}

Add-Type -Name Dwm -Namespace N -MemberDefinition '[DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);'
Write-Output "INFO os $([Environment]::OSVersion.Version)"
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Output "INFO nores" }
$w = Start-App; $w.Kill(); $w.WaitForExit()
$p = Start-App
[OverlayProbe]::PickTrayItem($p.Id, 1)
$p.Kill(); $p.WaitForExit()


function Edit-Tile($p) { $b=[OverlayProbe]::Bounds($p.Id); foreach($o in 60,40){ [OverlayProbe]::Click($b[0]+[int]($b[2]/2)-130,$b[1]+$b[3]-$o); if([OverlayProbe]::Bounds($p.Id)[2] -gt $b[2]){break} } }
foreach ($theme in "dark","light") {
  (Get-Content $config -Raw) -replace "(?m)^(\s*)theme:.*$","`$1theme: $theme" -replace "(?m)^(\s*)acrylic:.*$","`$1acrylic: false" | Set-Content $config -Encoding utf8
  $p = Start-App; [OverlayProbe]::PickTrayItem($p.Id, 1)
  Shot $p "$theme-grid"
  foreach ($d in @(0,-60),@(0,2000),@(1000,-2000)) {
    $b=[OverlayProbe]::Bounds($p.Id)
    $tx=[Math]::Max(5,[Math]::Min(1900,$b[0]+40+$d[0])); $ty=[Math]::Max(5,[Math]::Min(1000,$b[1]+18+$d[1]))
    [OverlayProbe]::Drag($b[0]+40,$b[1]+18,$tx,$ty)
    Write-Output "INFO $theme $d grid $([OverlayProbe]::Bounds($p.Id))"
    [OverlayProbe]::Press(0xBF,$false); Write-Output "INFO $theme $d settings $([OverlayProbe]::Bounds($p.Id))"
    if ($d[1] -eq -60) { Edit-Tile $p; Shot $p "$theme-settings-editor"; [OverlayProbe]::Press(0x1B,$false) }
    [OverlayProbe]::Press(0xBF,$false); Write-Output "INFO $theme $d closed $([OverlayProbe]::Bounds($p.Id))"
  }
  $p.Kill(); $p.WaitForExit()
}
exit 0
