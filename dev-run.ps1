# Dev helper: copy configs, (re)start the Moonlight shell from this folder.
$P = Split-Path -Parent $MyInvocation.MyCommand.Path
$cfg = "$env:USERPROFILE\.config"; $komo = "$cfg\komorebi"
New-Item -ItemType Directory -Force $komo | Out-Null
[Environment]::SetEnvironmentVariable('KOMOREBI_CONFIG_HOME', $komo, 'User'); $env:KOMOREBI_CONFIG_HOME = $komo
Copy-Item "$P\komorebi.json" "$komo\komorebi.json" -Force
if (-not (Test-Path "$cfg\whkdrc") -or $args -contains '-binds') { Copy-Item "$P\whkdrc" "$cfg\whkdrc" -Force }
$kc = "$env:LOCALAPPDATA\Moonlight\bin\komorebic.exe"
if (-not (Test-Path "$komo\applications.json")) { & $kc fetch-asc | Out-Null }
$shell = "$P\bin\moonlight-shell.exe"
if (Get-Process moonlight-shell -ErrorAction SilentlyContinue) { & $shell stop; Start-Sleep -Milliseconds 800 }
Get-Process moonlight-shell -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process moonlight-shell -ErrorAction SilentlyContinue | Wait-Process -Timeout 5
if (Test-Path "$P\bin\moonlight-shell.new.exe") { for ($i = 0; $i -lt 20; $i++) { try { Copy-Item "$P\bin\moonlight-shell.new.exe" $shell -Force -ErrorAction Stop; Remove-Item "$P\bin\moonlight-shell.new.exe"; break } catch { Start-Sleep -Milliseconds 250 } } }
if ($args -contains '-restart-komorebi') { & $kc stop | Out-Null; Start-Sleep 1; Get-Process komorebi -ErrorAction SilentlyContinue | Stop-Process -Force }
Start-Process $shell
Start-Sleep 3
Get-Process moonlight-shell, komorebi -ErrorAction SilentlyContinue | Select-Object Name, Id, @{n='MB';e={[math]::Round($_.WorkingSet64/1MB)}} | Format-Table -AutoSize
