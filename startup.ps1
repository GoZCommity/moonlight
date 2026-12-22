# Starts Moonlight (the shell starts tiling itself). Sign-in uses the Run key directly; this is for scripts and repairs.
$shell = Join-Path $PSScriptRoot 'bin\moonlight-shell.exe'
Remove-Item (Join-Path $env:LOCALAPPDATA 'Moonlight\tiling-off') -ErrorAction SilentlyContinue
if (-not (Get-Process moonlight-shell -ErrorAction SilentlyContinue)) { Start-Process $shell } else { & $shell tiling on }
