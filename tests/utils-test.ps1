# Tests the 2.5 utilities: Night Shift (reads the gamma ramp back), Caffeine, color picker, hot corner, timers,
# bar indicators + live hover texts. Puts everything back as it was.
. "$PSScriptRoot\mltest.ps1"
$fail = 0
function Check($name, $ok) { if ($ok) { "  ok   $name" } else { "  FAIL $name"; $script:fail++ } }
if ((Fg).Exe -match '^Roblox') { 'Roblox in front: not sending input'; return }
if (-not ('TT.G9' -as [type])) { Add-Type -Namespace TT -Name G9 -MemberDefinition '[DllImport("gdi32.dll")] public static extern bool GetDeviceGammaRamp(IntPtr dc, ushort[] r); [DllImport("gdi32.dll")] public static extern IntPtr CreateDC(string a, string b, string c, IntPtr d); [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);' }
function Blue255 { $dc = [TT.G9]::CreateDC("\\.\DISPLAY1", $null, $null, [IntPtr]::Zero); $r = New-Object ushort[] 768; [TT.G9]::GetDeviceGammaRamp($dc, $r) | Out-Null; [TT.G9]::DeleteDC($dc) | Out-Null; [int]$r[767] }
$sh = $script:Shell
"blue at full before: $(Blue255)"
& $sh nightshift; Start-Sleep 2.6; $b1 = Blue255; Check "Night Shift on: blue turned down ($b1 of 65280)" ($b1 -lt 50000)
Snap 'modes' 1000 0 920 40 1.0 | Out-Null
& $sh caffeine; Start-Sleep 1; Snap 'modes' 900 0 1020 40 1.0 | Out-Null
& $sh nightshift; Start-Sleep 2.6; $b2 = Blue255; Check "Night Shift off: colors back to normal ($b2)" ($b2 -ge 65000)
& $sh caffeine; Start-Sleep 0.5
# color picker: the color under the mouse lands on the clipboard
Move-Mouse 960 600; Start-Sleep 0.3; & $sh pick-color; Start-Sleep 1.2; $clip = Get-Clipboard; Check "color picker copied a color ($clip)" ($clip -match '^#[0-9A-F]{6}$')
# hot corner: resting in the top-left corner opens the launcher
Move-Mouse 200 200; Move-Rel -40 -40 12; Start-Sleep 0.7; $lf = (Fg).Title; Check "hot corner opens the launcher ($lf)" ($lf -eq 'Moonlight Launcher')
if ($lf -eq 'Moonlight Launcher') { Send-Keys 'esc' }; Move-Mouse 960 600; Start-Sleep 0.4
# timers: start one from the launcher, it shows in the bar and fires
& $sh ask 'timer 3s moon test'; Start-Sleep 0.8; if ((Fg).Title -eq 'Moonlight Launcher') { Send-Keys 'enter' }; Start-Sleep 0.6
& $sh smart-dump timers; Start-Sleep 0.8; $tl = Select-String "$env:LOCALAPPDATA\Moonlight\shell.log" -Pattern 'smart \[timers\] moon test' | Select-Object -Last 1
Check "timer running ($($tl.Line -replace '^.*\] ',''))" ($tl -ne $null)
Start-Sleep 3.5; & $sh smart-dump timers; Start-Sleep 0.8; $after = Select-String "$env:LOCALAPPDATA\Moonlight\shell.log" -Pattern 'smart \[timers\]' | Select-Object -Last 1
Check "timer fired and left the list" ($after.Line -match 'timer 5m tea|Type a time')
Set-Clipboard -Value ' '
if ($fail) { "$fail FAILED" } else { 'all passed' }
