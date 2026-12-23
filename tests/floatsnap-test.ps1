. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: aborting'; exit 1 }
$shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
$w = New-TestWin 'FloatSnap' 500 300 640 420; Start-Sleep -Milliseconds 900
[MLT.In]::SetForegroundWindow([IntPtr]$w.Hwnd) | Out-Null; Start-Sleep -Milliseconds 400
& $shell tile toggle-float; Start-Sleep -Milliseconds 900
$rf = VRect $w.Hwnd
$cx = [int](($rf.L+$rf.R)/2); $cy=[int](($rf.T+$rf.B)/2)
Write-Host ("floating at: {0}  (center {1},{2})" -f $rf.ToString(),$cx,$cy)
$isFloat = (($rf.R-$rf.L) -lt 1400)
Write-Host "looks floating (not full width): $isFloat"
Write-Host '== Super+drag to LEFT edge =='
Drag $cx $cy 4 540 -Button left -Super -Steps 28
Start-Sleep -Milliseconds 700
$rl = VRect $w.Hwnd
$leftHalf = ($rl.L -lt 60) -and (($rl.R-$rl.L) -gt 800) -and (($rl.R-$rl.L) -lt 1050)
Write-Host ("after left-snap: {0}  leftHalf={1}" -f $rl.ToString(), $leftHalf)
Write-Host '== Super+drag to BOTTOM-RIGHT corner =='
Drag ([int](($rl.L+$rl.R)/2)) ([int](($rl.T+$rl.B)/2)) 1915 1070 -Button left -Super -Steps 28
Start-Sleep -Milliseconds 700
$rc = VRect $w.Hwnd
$brQuarter = ($rc.L -gt 900) -and ($rc.B -gt 1000) -and ($rc.T -gt 500) -and (($rc.R-$rc.L) -lt 1050)
Write-Host ("after corner-snap: {0}  bottomRightQuarter={1}" -f $rc.ToString(), $brQuarter)
Close-TestWin $w
if ($leftHalf -and $brQuarter) { Write-Host '[ok] floating edge/corner snap works' } else { Write-Host '[check values]' }
