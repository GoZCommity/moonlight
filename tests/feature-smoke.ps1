. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: aborting'; exit 1 }
$shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
$log = "$env:LOCALAPPDATA\Moonlight\shell.log"
$mark = (Get-Content $log).Count
function A($a){ Write-Host ("-> {0}" -f $a); & $shell $a.Split(' '); Start-Sleep -Milliseconds 500 }
# open+close panels (toggle twice), run smart queries, misc safe actions
A 'overview'; A 'overview'
A 'clipboard'; A 'clipboard'
A 'mixer'; A 'mixer'
A 'notifications'; A 'notifications'
A 'toast Test|Moonlight feature smoke'
A 'smart-dump 2^10*5'
A 'smart-dump 5 km to mi'
A 'smart-dump 255 to hex'
A 'clip-dump'
A 'layout-test'
A 'grab-dump'
A 'vault-selftest'
A 'idle-preview'; Start-Sleep -Milliseconds 400; A 'noop'
Start-Sleep -Milliseconds 1200
Write-Host "`n== NEW log lines (errors highlighted) =="
$new = Get-Content $log | Select-Object -Skip $mark
$new | Where-Object { $_ -match 'Exception|CRASH|UI error|FAILED|error|null' } | ForEach-Object { Write-Host "  !! $_" }
$errs = ($new | Select-String 'Exception|CRASH|UI error').Count
Write-Host ("exceptions: {0}; total new lines: {1}" -f $errs, $new.Count)
$new | Where-Object { $_ -match 'smart|vault|clip items|layout test|grab zones' } | Select-Object -First 12 | ForEach-Object { Write-Host "  $_" }
