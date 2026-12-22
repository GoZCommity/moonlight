# Test: install exactly like Moonlight-Setup.exe does (fresh unzip to %TEMP%, run install.ps1), but without the menu.
param([string]$Zip = (Join-Path (Split-Path $PSScriptRoot) 'dist\Moonlight-Setup.zip'), [string]$Mode = '')
$T = Join-Path $env:TEMP 'Moonlight-Setup'
Remove-Item $T -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive -LiteralPath $Zip -DestinationPath $T -Force
$sw = [Diagnostics.Stopwatch]::StartNew()
if ($Mode) { & powershell -NoProfile -ExecutionPolicy Bypass -File "$T\install.ps1" "-$Mode" -Quiet } else { & powershell -NoProfile -ExecutionPolicy Bypass -File "$T\install.ps1" }
"install took $([int]$sw.Elapsed.TotalSeconds) s"
