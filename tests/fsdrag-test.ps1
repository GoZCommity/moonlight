# Test: Super+LMB dragging a maximized window out of fullscreen, and the drop hint. Aborts if a game is in front. Cleans up.
. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { Write-Host 'Roblox in front: aborting'; exit 1 }
$log = "$env:LOCALAPPDATA\Moonlight\shell.log"
Write-Host '== open two test windows =='
$a = New-TestWin 'FS A' 150 150 760 480
Start-Sleep -Milliseconds 700
$b = New-TestWin 'FS B' 500 350 760 480
Start-Sleep -Milliseconds 900
$before = @(TiledNow).Count
Write-Host "tiled before: $before"
Write-Host '== maximize window A =='
Click 400 300            # focus A
Start-Sleep -Milliseconds 300
& $script:Shell tile toggle-maximize
Start-Sleep -Milliseconds 800
$ra = VRect $a.Hwnd
Write-Host ("A after maximize: {0}" -f $ra.ToString())
$wasMax = ($ra.R - $ra.L) -gt 1700
Write-Host "A looks maximized: $wasMax"
Write-Host '== Super+LMB drag A from top-centre toward the right half =='
Drag 950 20 1400 500 -Button left -Super -Steps 36
Start-Sleep -Milliseconds 900
$ra2 = VRect $a.Hwnd
Write-Host ("A after Super-drag: {0}" -f $ra2.ToString())
$nowMax = ($ra2.R - $ra2.L) -gt 1700
$tiledNow = @(TiledNow)
Write-Host ("A still maximized: {0}; tiled count now: {1}" -f $nowMax, $tiledNow.Count)
if (-not $nowMax -and $tiledNow -contains [long]$a.Hwnd) { Write-Host '[ok] A left fullscreen and is tiled again' } else { Write-Host '[?] check A state above' }
Write-Host '== cleanup =='
Close-TestWin $a; Close-TestWin $b
Start-Sleep -Milliseconds 600
Write-Host "`n== recent log =="
Get-Content $log | Select-Object -Last 18 | Where-Object { $_ -match 'drop|drag|full|Exception|CRASH|UI error|tiler' }
$bad = Get-Content $log | Select-Object -Last 25 | Where-Object { $_ -match 'Exception|CRASH|UI error' }
if ($bad) { Write-Host "[!!] errors:"; $bad } else { Write-Host '[ok] no exceptions' }
