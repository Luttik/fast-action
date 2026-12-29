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

Add-Type -TypeDefinition @'
using System; using System.Text; using System.Runtime.InteropServices;
public static class W { delegate bool P(IntPtr h, IntPtr p); [StructLayout(LayoutKind.Sequential)] struct R {public int L,T,Ri,B;}
[DllImport("user32.dll")] static extern bool EnumWindows(P c, IntPtr p); [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder t, int m); [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder t, int m);
[DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
static string D(IntPtr h){ uint p; GetWindowThreadProcessId(h,out p); R r; GetWindowRect(h,out r); var c=new StringBuilder(99); GetClassName(h,c,99); var t=new StringBuilder(99); GetWindowText(h,t,99); string n="?"; try{n=System.Diagnostics.Process.GetProcessById((int)p).ProcessName;}catch{} return n+"/"+c+"/"+t+" "+r.L+","+r.T+","+(r.Ri-r.L)+"x"+(r.B-r.T);}
public static string All(int pid){ var s="fg="+D(GetForegroundWindow())+" ;; "; EnumWindows((h,x)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid&&IsWindowVisible(h)) s+=" ["+D(h)+"]"; return true;},IntPtr.Zero); return s;} }
'@
function Edit-Tile($p) { $b=[OverlayProbe]::Bounds($p.Id); foreach($o in 60,40){ [OverlayProbe]::Click($b[0]+[int]($b[2]/2)-130,$b[1]+$b[3]-$o); if([OverlayProbe]::Bounds($p.Id)[2] -gt $b[2]){break} } }
foreach ($res in @(1920,1080),@(1024,768)) {
  try { Set-DisplayResolution -Width $res[0] -Height $res[1] -Force } catch {}
  Start-Sleep 2
  foreach ($case in "once","esc-again","nothing") {
    $p = Start-App; [OverlayProbe]::PickTrayItem($p.Id, 2)
    if ($case -ne "nothing") { Edit-Tile $p }
    if ($case -eq "esc-again") { [OverlayProbe]::Press(0x1B,$false); Edit-Tile $p }
    Write-Output "INFO $res $case before: $([W]::All($p.Id))"
    [OverlayProbe]::Click(5,5)
    Write-Output "INFO $res $case after1: $([W]::All($p.Id))"
    [OverlayProbe]::Click(5,5)
    Write-Output "INFO $res $case after2: $([W]::All($p.Id))"
    $p.Kill(); $p.WaitForExit()
  }
}
exit 0
