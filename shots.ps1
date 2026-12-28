$ErrorActionPreference = "Continue"
$src = Get-Content scripts/smoke_test.ps1 -Raw
$code = [regex]::Match($src, '(?s)@"\r?\n(.*?)\r?\n"@').Groups[1].Value
$code = $code.Replace('public static int Height(int processId)', @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
    public static int[] Bounds(int processId)
    {
        int[] best = null; int area = 0;
        EnumWindows((hwnd, param) => { uint o; Rect r; GetWindowThreadProcessId(hwnd, out o);
            if (o == processId && IsWindowVisible(hwnd) && GetWindowRect(hwnd, out r)) { int a=(r.Right-r.Left)*(r.Bottom-r.Top); if (a>area){area=a;best=new[]{r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top};} }
            return true; }, IntPtr.Zero);
        return best;
    }
    public static int Height(int processId)
'@)
Add-Type -TypeDefinition $code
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
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Output "RES $_" }
Write-Output "SCREEN $([System.Windows.Forms.SystemInformation]::VirtualScreen)"
[OverlayProbe]::SetCursorPos(5,5) | Out-Null
$p = Start-App; Shot $p "welcome"; $p.Kill(); $p.WaitForExit()
foreach ($theme in "dark","light") {
  $y = Get-Content $config -Raw
  if ($y -match '(?m)^\s*theme:') { $y = $y -replace '(?m)^(\s*)theme:.*$', "`$1theme: $theme" } else { $y += "`nappearance:`n  theme: $theme`n" }
  Set-Content $config $y
  $p = Start-App
  [OverlayProbe]::PickTrayItem($p.Id, 1); Shot $p "$theme-grid"
  $b = [OverlayProbe]::Bounds($p.Id)
  if ($b) {
    [OverlayProbe]::SetCursorPos($b[0]+56, $b[1]+190) | Out-Null; [OverlayProbe]::mouse_event(1,2,2,0,[IntPtr]::Zero); Start-Sleep 2; Shot $p "$theme-hover"
    [OverlayProbe]::mouse_event(8,0,0,0,[IntPtr]::Zero); [OverlayProbe]::mouse_event(16,0,0,0,[IntPtr]::Zero); Start-Sleep 3
    Shot $p "$theme-editor"
  }
  $p.Kill(); $p.WaitForExit(); [OverlayProbe]::SetCursorPos(5,5) | Out-Null
  $p = Start-App; [OverlayProbe]::PickTrayItem($p.Id, 2); Shot $p "$theme-settings"; $p.Kill(); $p.WaitForExit()
}
Get-Content (Join-Path $env:LOCALAPPDATA "FastAction\crash.log") -ErrorAction SilentlyContinue
exit 0
