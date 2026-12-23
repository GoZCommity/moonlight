. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: aborting'; exit 1 }
$a = New-TestWin 'SD A' 200 200 700 460; Start-Sleep -Milliseconds 700
$b = New-TestWin 'SD B' 500 350 700 460; Start-Sleep -Milliseconds 900
$ra1 = (VRect $a.Hwnd).ToString()
Write-Host "A before: $ra1"
# Super+LMB drag window A from its interior to the far right third of the screen
Drag 350 230 1500 540 -Button left -Super -Steps 34
Start-Sleep -Milliseconds 900
$ra2 = (VRect $a.Hwnd).ToString()
Write-Host "A after Super-drag: $ra2"
if ($ra1 -ne $ra2) { Write-Host '[ok] Super+drag MOVED the window' } else { Write-Host '[FAIL] Super+drag did NOT move the window' }
# also a plain move drag without super (should NOT move a tiled window via title since tilewin has none) - skip
Close-TestWin $a; Close-TestWin $b
Start-Sleep -Milliseconds 500
Get-Content "$env:LOCALAPPDATA\Moonlight\shell.log" | Select-Object -Last 6
