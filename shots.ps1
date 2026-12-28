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
foreach ($t in "light","dark") {
  (Get-Content $config -Raw) -replace "(?m)^(\s*)theme:.*$", "`$1theme: $t" | Set-Content $config -Encoding utf8
  $p = Start-App
  [OverlayProbe]::PickTrayItem($p.Id, 1)
  $b = [OverlayProbe]::Bounds($p.Id)
  [OverlayProbe]::Drag($b[0]+40, $b[1]+18, $b[0]-160, $b[1]-262); Shot $p "$t-grid"
  [OverlayProbe]::Press(0xBF, $true); Shot $p "$t-settings"
  $b = [OverlayProbe]::Bounds($p.Id)
  [OverlayProbe]::Click($b[0]+[int]($b[2]/2)-130, $b[1]+$b[3]-160); Shot $p "$t-settings-editor"
  [OverlayProbe]::Press(0x1B, $false); [OverlayProbe]::Press(0xBF, $false)
  $b = [OverlayProbe]::Bounds($p.Id)
  # right-click second row, first tile
  [OverlayProbe]::SetCursorPos($b[0]+60, $b[1]+190); Start-Sleep 1
  [N.Mouse]::mouse_event(8,0,0,0,[IntPtr]::Zero); [N.Mouse]::mouse_event(16,0,0,0,[IntPtr]::Zero); Start-Sleep 2
  Shot $p "$t-editor"
  $p.Kill(); $p.WaitForExit()
}
$log = Join-Path $env:LOCALAPPDATA "FastAction\crash.log"; if (Test-Path $log) { Write-Output "INFO CRASH"; Get-Content $log | Select-Object -First 20 | ForEach-Object { "INFO $_" } }
exit 0
