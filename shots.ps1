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



[OverlayProbe]::SetAnimations($true)
Add-Type -Name K -Namespace N -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, IntPtr e);'
(Get-Content $config -Raw) -replace "(?m)^(\s*)theme:.*$","`$1theme: dark" | Set-Content $config -Encoding utf8
$p = Start-App; [OverlayProbe]::PickTrayItem($p.Id, 1)
foreach ($step in "open","close") {
  $frames = New-Object System.Collections.ArrayList; $sw=[Diagnostics.Stopwatch]::new()
  [N.K]::keybd_event(0xBF,0,0,[IntPtr]::Zero); [N.K]::keybd_event(0xBF,0,2,[IntPtr]::Zero); $sw.Start()
  while ($sw.ElapsedMilliseconds -lt 700) {
    $t=$sw.ElapsedMilliseconds; $bmp = New-Object System.Drawing.Bitmap 600, 1040; $g=[System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen(660,0,0,0,$bmp.Size); $g.Dispose()
    [void]$frames.Add(@($t,$bmp,"$([OverlayProbe]::Bounds($p.Id))"))
  }
  $last=""; $n=0
  foreach ($f in $frames) { if ($f[0] -gt 420) { continue }; Write-Output "INFO $step $($f[0])ms $($f[2])"
    if ($n -lt 14) { $ms = New-Object IO.MemoryStream; $f[1].Save($ms,[System.Drawing.Imaging.ImageFormat]::Png); $s=[Convert]::ToBase64String($ms.ToArray())
      for ($i=0; $i -lt $s.Length; $i+=4000) { Write-Output "IMG $step-$n $($s.Substring($i,[Math]::Min(4000,$s.Length-$i)))" } }; $n++ }
  Start-Sleep 1
}
Shot $p "after"
$p.Kill(); $p.WaitForExit()
exit 0
