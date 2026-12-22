# Dev: push the current project files into the installed Moonlight and restart the shell.
$P = Split-Path $PSScriptRoot
$dst = "$env:LOCALAPPDATA\Programs\Moonlight"
$sh = "$dst\bin\moonlight-shell.exe"
if (Get-Process moonlight-shell -ErrorAction SilentlyContinue) { & $sh $(if ($args -contains '-full') { 'stop' } else { 'stop-keep' }); Start-Sleep 2 }
Get-Process moonlight-shell -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
robocopy $P $dst /E /R:3 /W:1 /NFL /NDL /NJH /NJS /NP /XD __pycache__ dist old shots tests .git /XF *.log build-installer.ps1 dev-run.ps1 snap.ps1 *.new.exe fastfetch.jsonc | Out-Null
if ($args -contains '-restart-komorebi') { & "$env:LOCALAPPDATA\Moonlight\bin\komorebic.exe" stop | Out-Null; Start-Sleep 1 }
Start-Process $sh
Start-Sleep 3
Get-Process moonlight-shell, komorebi -ErrorAction SilentlyContinue | Select-Object Name, Id, @{n='MB';e={[math]::Round($_.WorkingSet64/1MB)}} | Format-Table -AutoSize
