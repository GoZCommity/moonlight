. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: aborting'; exit 1 }
$shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
$cur = CurWs 0
Write-Host "current ws: $cur -> switching to empty ws 9 for a clean test"
& $shell focus-workspace 8   # ws index 8 = workspace 9
Start-Sleep -Milliseconds 900
$w = New-TestWin 'FSClean' 400 300 700 480; Start-Sleep -Milliseconds 1000
[MLT.In]::SetForegroundWindow([IntPtr]$w.Hwnd) | Out-Null; Start-Sleep -Milliseconds 500
& $shell tile toggle-float; Start-Sleep -Milliseconds 1000
$rf = VRect $w.Hwnd; $cx=[int](($rf.L+$rf.R)/2); $cy=[int](($rf.T+$rf.B)/2)
Write-Host ("after float: {0}  floatSized={1}" -f $rf.ToString(), ((($rf.R-$rf.L) -lt 1400) -and (($rf.R-$rf.L) -gt 700)))
Drag $cx $cy 6 540 -Button left -Super -Steps 26; Start-Sleep -Milliseconds 700
$rl = VRect $w.Hwnd
Write-Host ("LEFT edge -> {0}  leftHalf={1}" -f $rl.ToString(), (($rl.L -ge 10 -and $rl.L -lt 60) -and (($rl.R-$rl.L) -gt 850) -and (($rl.R-$rl.L) -lt 1000)))
Drag ([int](($rl.L+$rl.R)/2)) 540 1914 1072 -Button left -Super -Steps 26; Start-Sleep -Milliseconds 700
$rc = VRect $w.Hwnd
Write-Host ("BOT-RIGHT corner -> {0}  brQuarter={1}" -f $rc.ToString(), (($rc.L -gt 900) -and ($rc.T -gt 500) -and ($rc.B -gt 1000)))
Close-TestWin $w; Start-Sleep -Milliseconds 400
& $shell focus-workspace $cur   # back to where the user was
Write-Host "restored to ws $cur"
