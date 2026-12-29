
$ErrorActionPreference="Continue"
$data = Join-Path $env:LOCALAPPDATA "FastAction"
function Try-Exits($label) {
  $exe = (Get-ChildItem src/FastAction/bin -Recurse -Filter FastAction.exe | Select-Object -First 1).FullName
  $crashes = 0; $runs = 0; $bad = 0; $sw=[Diagnostics.Stopwatch]::StartNew()
  while ($runs -lt 40 -and $sw.Elapsed.TotalSeconds -lt 200) {
    Remove-Item (Join-Path $data "crash.log") -ErrorAction SilentlyContinue
    $name = @("smoke-edit","smoke-icons")[$runs % 2]; Remove-Item (Join-Path $data "$name-result.txt") -ErrorAction SilentlyContinue
    $p = Start-Process $exe -ArgumentList "--$name" -PassThru
    if (-not $p.WaitForExit(30000)) { $p.Kill(); $bad++ }
    if ((Get-Content (Join-Path $data "$name-result.txt") -Raw) -notmatch "^PASS") { $bad++ }
    if (Test-Path (Join-Path $data "crash.log")) { $crashes++ }
    $runs++
  }
  Write-Output "INFO $label runs=$runs crashes=$crashes failed=$bad"
}
Try-Exits "with-fix"
git fetch -q --depth 1 origin main
git checkout -q FETCH_HEAD -- src
Remove-Item -Recurse -Force src/FastAction/bin, src/FastAction/obj
dotnet build src/FastAction/FastAction.csproj -c Release -p:Platform=x64 | Select-Object -Last 3
Try-Exits "without-fix"
exit 0
