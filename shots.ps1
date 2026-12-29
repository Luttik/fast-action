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
foreach ($at in @(40,18),@(200,18),@(200,38),@(6,200),@(102,200)) {
  $b = [OverlayProbe]::Bounds($p.Id)
  [OverlayProbe]::Drag($b[0]+$at[0], $b[1]+$at[1], $b[0]+$at[0]-50, $b[1]+$at[1]-30)
  Write-Output "INFO drag at $at : $b -> $([OverlayProbe]::Bounds($p.Id))"
}
[OverlayProbe]::Press(0xBF, $true); Write-Output "INFO settings $([OverlayProbe]::Bounds($p.Id))"
$p.Kill(); $p.WaitForExit()
(Get-Content $config -Raw) -replace "tileBackground: true","tileBackground: false" | Set-Content $config -Encoding utf8
$i = 0
foreach ($t in "light","dark") {
  (Get-Content $config -Raw) -replace "(?m)^(\s*)theme:.*$", "`$1theme: $t" | Set-Content $config -Encoding utf8
  $p = Start-App
  [OverlayProbe]::PickTrayItem($p.Id, 1); Shot $p "$t-grid"
  [OverlayProbe]::Press(0xBF, $true)
  $b = [OverlayProbe]::Bounds($p.Id)
  [OverlayProbe]::Click($b[0]+[int]($b[2]/2)-130, $b[1]+$b[3]-160); Shot $p "$t-settings-editor"
  $p.Kill(); $p.WaitForExit()
  (Get-Content $config -Raw) -replace "tileBackground: false","tileBackground: true" | Set-Content $config -Encoding utf8
}
$log = Join-Path $env:LOCALAPPDATA "FastAction\crash.log"; if (Test-Path $log) { Write-Output "INFO CRASH"; Get-Content $log | Select-Object -First 20 | ForEach-Object { "INFO $_" } }
exit 0
