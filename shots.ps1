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

function Region($x,$y,$w,$h,$name) {
  $bmp = New-Object System.Drawing.Bitmap $w, $h; $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($x,$y,0,0,$bmp.Size)
  $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $s=[Convert]::ToBase64String($ms.ToArray())
  for ($i=0; $i -lt $s.Length; $i+=4000) { Write-Output "IMG $name $($s.Substring($i,[Math]::Min(4000,$s.Length-$i)))" }
}
$k = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
if (-not (Test-Path $k)) { New-Item $k -Force | Out-Null }
$p = Start-App
foreach ($t in 0,1) {
  Set-ItemProperty $k AppsUseLightTheme $t -Type DWord; Set-ItemProperty $k SystemUsesLightTheme $t -Type DWord
  [OverlayProbe]::AnnounceThemeChange(); Start-Sleep 3
  $m = [OverlayProbe]::OpenTrayMenu($p.Id); $b = [OverlayProbe]::TopLeft($m); Write-Output "INFO menu$t $($b -join ',')"
  Region ([Math]::Max(0,$b[0]-10)) ([Math]::Max(0,$b[1]-10)) ($b[2]+20) ($b[3]+20) "menu$t"
  [OverlayProbe]::CloseMenu($m)
}
$p.Kill(); $p.WaitForExit()

# Upgrade from the released installer
$links = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs"
Invoke-WebRequest https://github.com/Luttik/fast-action/releases/download/v0.3.0/FastActionSetup-0.3.0-x64.exe -OutFile old.exe
Start-Process ./old.exe -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=desktopicon" -Wait
Write-Output "INFO before: $((Get-ChildItem $links,"$env:PUBLIC\Desktop" -Recurse -Filter *Fast*Action*.lnk).FullName -join ' | ')"
dotnet publish src/FastAction/FastAction.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -p:Version=0.4.0 -o publish/x64 | Select-Object -Last 2
$iscc = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) { winget install --id JRSoftware.InnoSetup -e --scope machine --silent --accept-source-agreements --accept-package-agreements | Out-Null }
& $iscc installer\FastAction.iss "/DMyAppVersion=0.4.0" "/DMyAppArch=x64" "/DSourceDir=$PWD\publish\x64" "/DOutputDir=$PWD\dist" | Select-Object -Last 3
Start-Process ./dist/FastActionSetup-0.4.0-x64.exe -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" -Wait
Write-Output "INFO after: $((Get-ChildItem $links,"$env:PUBLIC\Desktop" -Recurse -Filter *Fast*Action*.lnk).FullName -join ' | ')"
Get-ItemProperty "HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*","HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue | Where-Object DisplayName -Like "Fast*Action*" | ForEach-Object { Write-Output "INFO app: $($_.DisplayName) | $($_.DisplayVersion) | $($_.InstallLocation) | $($_.PSChildName)" }
Write-Output "INFO exe: $((Get-Item "$env:ProgramFiles\FastAction\FastAction.exe").VersionInfo.FileDescription)"
exit 0
