. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: aborting'; exit 1 }
$log = "$env:LOCALAPPDATA\Moonlight\shell.log"
$before = (Get-Content $log | Select-String 'start menu appeared').Count
Write-Host "backstop hits before: $before"
# Super+left-click (no drag) on empty desktop-ish spots and the bar: these are non-drag targets -> used to leak Start
for ($i=0; $i -lt 4; $i++) {
  [MLT.In]::Key(0x5B,$false); Start-Sleep -Milliseconds 50
  Click 960 20          # Moonlight bar (shell window => not a drag target)
  Start-Sleep -Milliseconds 40
  [MLT.In]::Key(0x5B,$true); Start-Sleep -Milliseconds 300
}
Start-Sleep -Milliseconds 800
$after = (Get-Content $log | Select-String 'start menu appeared').Count
Write-Host "backstop hits after 4 Super+clicks: $after"
if ($after -eq $before) { Write-Host '[ok] no Start menu leaked (Mask on every Super+click works)' } else { Write-Host ("[info] {0} Start-menu appearances still caught by backstop" -f ($after-$before)) }
