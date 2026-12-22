# 2.6 smoke test: open real windows, trigger glides, open overview/clipboard/roblox, watch for errors. Safe: aborts if a game is in front, never sends keys into a game, cleans up.
. "$PSScriptRoot\mltest.ps1"
$fgp = (Fg).Exe
if ($fgp -like 'Roblox*') { Write-Host 'Roblox in front: aborting'; exit 1 }
$log = "$env:LOCALAPPDATA\Moonlight\shell.log"
$mark = (Get-Item $log).Length
$shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
Write-Host '== opening 3 test windows (glides + borders) =='
$w1 = New-TestWin 'Smoke A' 200 200 700 460
Start-Sleep -Milliseconds 700
$w2 = New-TestWin 'Smoke B' 400 300 700 460
Start-Sleep -Milliseconds 700
$w3 = New-TestWin 'Smoke C' 600 350 700 460
Start-Sleep -Milliseconds 900
Write-Host '== retile / layout cycles (animations) =='
& $shell tile retile; Start-Sleep -Milliseconds 500
& $shell tile cycle-layout next; Start-Sleep -Milliseconds 700
& $shell tile cycle-layout next; Start-Sleep -Milliseconds 700
& $shell tile toggle-monocle; Start-Sleep -Milliseconds 600
& $shell tile toggle-monocle; Start-Sleep -Milliseconds 600
Write-Host '== overview open/close =='
& $shell overview; Start-Sleep -Milliseconds 900; & $shell overview; Start-Sleep -Milliseconds 600
Write-Host '== clipboard capture + panel =='
Set-Clipboard -Value 'smoke clipboard entry 42'
Start-Sleep -Milliseconds 500
& $shell clip-dump; Start-Sleep -Milliseconds 300
& $shell clipboard; Start-Sleep -Milliseconds 700; & $shell clipboard; Start-Sleep -Milliseconds 400
Write-Host '== roblox dashboard =='
& $shell roblox; Start-Sleep -Milliseconds 900; & $shell roblox; Start-Sleep -Milliseconds 400
Write-Host '== vault self-test =='
& $shell vault-selftest; Start-Sleep -Milliseconds 600
Write-Host '== cleanup =='
Close-TestWin $w1; Close-TestWin $w2; Close-TestWin $w3
Start-Sleep -Milliseconds 800
Write-Host "`n== new log lines =="
$new = Get-Content $log | Select-Object -Skip ([math]::Max(0, (Get-Content $log).Count - 40))
$new | Where-Object { $_ -match 'glide|ghost|overview|clip|roblox|vault|Exception|error|CRASH|UI error' } | ForEach-Object { Write-Host $_ }
$bad = $new | Where-Object { $_ -match 'Exception|CRASH|UI error|FAILED' }
if ($bad) { Write-Host "`n[!!] errors seen:"; $bad } else { Write-Host "`n[ok] no exceptions during smoke" }
