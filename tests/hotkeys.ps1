# Test: every main keybind against the installed Moonlight. Prints PASS/FAIL per check.
. (Join-Path $PSScriptRoot 'mltest.ps1')
$kc = "$env:LOCALAPPDATA\Moonlight\bin\komorebic.exe"
function Check($name, [bool]$ok, $extra = '') { "{0}  {1} {2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $extra }
function FgT { (Fg).Title }
function St { & $kc state | ConvertFrom-Json }
Move-Mouse 960 600

# terminal + focus/move/float/monocle on the main monitor
Send-Keys 'win+enter'; Start-Sleep 1.5; $t1 = (Fg).Hwnd
Send-Keys 'win+enter'; Start-Sleep 1.5; $t2 = (Fg).Hwnd
Check 'Super+Enter opens terminals' ((Fg).Exe -eq 'WindowsTerminal' -and $t1 -ne $t2)
$r1 = Win-Rect $t1; $r2 = Win-Rect $t2
Check 'two terminals tile side by side' ($r1 -ne $r2) "$r1 | $r2"
Send-Keys 'win+h'; Start-Sleep -Milliseconds 400; $a = (Fg).Hwnd
Send-Keys 'win+l'; Start-Sleep -Milliseconds 400; $b = (Fg).Hwnd
Check 'Super+H / Super+L move focus' ($a -ne $b)
$before = Win-Rect $b
Send-Keys 'win+shift+h'; Start-Sleep -Milliseconds 600
Check 'Super+Shift+H moves the window' ((Win-Rect $b) -ne $before) "$(Win-Rect $b)"
Send-Keys 'win+f'; Start-Sleep -Milliseconds 600; $m = Win-Rect $b
Check 'Super+F monocle (fills the work area)' ($m -match '\(1890x1010\)') $m
Send-Keys 'win+f'; Start-Sleep -Milliseconds 600
Send-Keys 'win+v'; Start-Sleep -Milliseconds 700
$fl = @((St).monitors.elements[0].workspaces.elements[0].floating_windows.elements.hwnd) -contains [long]$b
Check 'Super+V floats the window' $fl
Send-Keys 'win+v'; Start-Sleep -Milliseconds 700
Send-Keys 'win+tab'; Start-Sleep -Milliseconds 400
Check 'Super+Tab cycles focus' ((Fg).Hwnd -ne $b)

# overlays
Send-Keys 'win+escape'; Start-Sleep -Milliseconds 400
Check 'Super+Esc power menu' ((FgT) -eq 'Moonlight Power'); if ((FgT) -eq 'Moonlight Power') { Send-Keys 'esc'; Start-Sleep -Milliseconds 300 }
Check 'Esc closes the power menu' ((FgT) -ne 'Moonlight Power')
Send-Keys 'win+d'; Start-Sleep -Milliseconds 400
Check 'Super+D launcher' ((FgT) -eq 'Moonlight Launcher'); if ((FgT) -eq 'Moonlight Launcher') { Send-Keys 'esc'; Start-Sleep -Milliseconds 300 }
Send-Keys 'win+s'; Start-Sleep -Milliseconds 400
Check 'Super+S opens the launcher, not Windows search' ((FgT) -eq 'Moonlight Launcher'); if ((FgT) -eq 'Moonlight Launcher') { Send-Keys 'win+space'; Start-Sleep -Milliseconds 300 }
Check 'Super+Space again closes the launcher' ((FgT) -ne 'Moonlight Launcher')
Send-Keys 'win+e'; Start-Sleep 2
Check 'Super+E file manager' ((Fg).Exe -eq 'explorer') (Fg).Title
if ((Fg).Exe -eq 'explorer') { Send-Keys 'win+q'; Start-Sleep -Milliseconds 800 }

# Start menu must never open
$start = $false
foreach ($i in 1..8) { Send-Keys 'win' -HoldMs (40 + 20 * $i); Start-Sleep -Milliseconds 250; if ((Fg).Exe -match 'SearchHost|StartMenuExperienceHost') { $start = $true } }
Send-Keys 'ctrl+esc'; Start-Sleep -Milliseconds 300; if ((Fg).Exe -match 'SearchHost|StartMenuExperienceHost') { $start = $true }
Check 'Start menu never opens (Super taps, Ctrl+Esc)' (-not $start)

# media / volume keys pass straight through (no modifier: Moonlight never touches them)
Add-Type -Namespace V -Name A -MemberDefinition '[DllImport("winmm.dll")] public static extern int waveOutGetVolume(System.IntPtr h, out uint v);'
$v0 = 0; [V.A]::waveOutGetVolume([IntPtr]::Zero, [ref]$v0) | Out-Null
[MLT.In]::Key(0xAF, $false); [MLT.In]::Key(0xAF, $true); Start-Sleep -Milliseconds 400   # VOLUME_UP
$v1 = 0; [V.A]::waveOutGetVolume([IntPtr]::Zero, [ref]$v1) | Out-Null
[MLT.In]::Key(0xAE, $false); [MLT.In]::Key(0xAE, $true); Start-Sleep -Milliseconds 400   # VOLUME_DOWN back
Check 'volume keys reach Windows' ($v1 -ne $v0) "($v0 -> $v1)"

# close the test terminals
foreach ($h in $t1, $t2) { [MLT.In]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 250; if ((Fg).Hwnd -eq $h) { Send-Keys 'win+q'; Start-Sleep -Milliseconds 500 } }
Check 'Super+Q closed both terminals' (-not ((Get-Process WindowsTerminal -EA SilentlyContinue) | Where-Object { $_.MainWindowHandle -in $t1, $t2 }))
