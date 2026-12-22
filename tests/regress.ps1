# Quick regression pass: Start menu never opens, launcher / power / notifications toggle, workspace scroll, pins round-trip.
. "$PSScriptRoot\mltest.ps1"
$fail = 0
function Check($name, $ok) { if ($ok) { "  ok   $name" } else { "  FAIL $name"; $script:fail++ } }
function StartOpen { $f = Fg; return ($f.Exe -in 'SearchHost', 'StartMenuExperienceHost') }

if ((Fg).Exe -match '^Roblox') { "Roblox is in front: not sending any keys. Click another window and run again."; return }
Move-Mouse 960 600
"start menu:"
foreach ($i in 1..3) { Send-Keys 'win' 40; Start-Sleep -Milliseconds 350; Check "super tap $i" (-not (StartOpen)) }
Send-Keys 'ctrl+esc'; Start-Sleep -Milliseconds 350; Check 'ctrl+esc' (-not (StartOpen))

"panels:"
$t0 = Get-Date; Send-Keys 'win+space'; Start-Sleep -Milliseconds 250; Check 'launcher opens' ((Fg).Title -eq 'Moonlight Launcher')
Send-Keys 'win+space'; Start-Sleep -Milliseconds 300; Check 'launcher toggles closed' ((Fg).Title -ne 'Moonlight Launcher')
Send-Keys 'win+escape'; Start-Sleep -Milliseconds 300; Check 'power menu opens' ((Fg).Title -eq 'Moonlight Power')
Send-Keys 'esc'; Start-Sleep -Milliseconds 300; Check 'power menu closes' ((Fg).Title -ne 'Moonlight Power')
Send-Keys 'win+a'; Start-Sleep -Milliseconds 300; Check 'notifications open' ((Fg).Title -eq 'Moonlight Notifications')
Send-Keys 'win+a'; Start-Sleep -Milliseconds 300; Check 'notifications toggle closed' ((Fg).Title -ne 'Moonlight Notifications')
Send-Keys 'win+a'; Start-Sleep -Milliseconds 300; Send-Keys 'esc'; Start-Sleep -Milliseconds 300; Check 'notifications esc' ((Fg).Title -ne 'Moonlight Notifications')

"workspaces:"
$ws0 = CurWs 0; $dir = if ($ws0 -ge 8) { -1 } else { 1 }   # scroll down = next workspace; never past the last one
Scroll (-$dir) -Super; Start-Sleep -Milliseconds 600
$ws1 = CurWs 0; Check "super+scroll moves ($ws0 -> $ws1)" ($ws1 -ne $ws0)
Scroll $dir -Super; Start-Sleep -Milliseconds 600
Check 'super+scroll back' ((CurWs 0) -eq $ws0)

"windows:"
Add-Type -Name RgW -Namespace MLR -MemberDefinition '[DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint m,IntPtr w,IntPtr l);' -ErrorAction SilentlyContinue
$np0 = @(Get-Process notepad -ErrorAction SilentlyContinue | ForEach-Object Id)
Start-Process notepad; Start-Sleep 2; Start-Process notepad; Start-Sleep 2
$nps = @(TiledNow | Where-Object { [MLT.In]::Cls([IntPtr]$_) -eq 'Notepad' } | ForEach-Object { [pscustomobject]@{ hwnd = $_ } })
$focus = (Fg).Hwnd; $other = $nps | Where-Object { $_.hwnd -ne $focus } | Select-Object -First 1
if ($other) {
    $r = [MLT.In]::Rect([IntPtr]$other.hwnd); Move-Mouse ([int](($r.L + $r.R) / 2)) ([int](($r.T + $r.B) / 2)); Start-Sleep -Milliseconds 200
    Send-Keys 'win+q'; Start-Sleep -Milliseconds 800
    Check 'super+q closes the window under the mouse' (-not [MLR.RgW]::IsWindow([IntPtr]$other.hwnd))
    Check 'super+q leaves the focused window' ([MLR.RgW]::IsWindow([IntPtr]$focus))
} else { Check 'two test notepads tiled' $false }
foreach ($n in $nps) { if ([MLR.RgW]::IsWindow([IntPtr]$n.hwnd)) { [void][MLR.RgW]::PostMessage([IntPtr]$n.hwnd, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) } }
Move-Mouse 960 600; Start-Sleep -Milliseconds 500

if (-not (KomoEngine)) {
    "tiler:"
    $back = CurWs 0
    Tile 'focus-monitor-workspace 0 8'; Start-Sleep -Milliseconds 500   # spare workspace 9: nothing of yours moves
    $ta = New-TestWin 'MLT RA' 300 300; Start-Sleep -Milliseconds 600
    $tb = New-TestWin 'MLT RB' 400 300; Start-Sleep -Milliseconds 700
    $ra = VRect $ta.Hwnd; $rb = VRect $tb.Hwnd
    Check "two windows side by side, 12 px apart ($ra | $rb)" ($ra.R -lt $rb.L -and ($rb.L - $ra.R) -eq 12 -and $ra.T -eq $rb.T -and $ra.B -eq $rb.B)
    # live resize: drag the shared border, the neighbour must follow before the mouse is released
    $x0 = $ra.R + 3; Move-Mouse $x0 560; Start-Sleep -Milliseconds 80; [MLT.In]::Mouse(0x2, 0); Start-Sleep -Milliseconds 60
    for ($i = 1; $i -le 12; $i++) { Move-Mouse ($x0 - $i * 10) 560; Start-Sleep -Milliseconds 20 }
    Start-Sleep -Milliseconds 60; $mid = VRect $tb.Hwnd; [MLT.In]::Mouse(0x4, 0); Start-Sleep -Milliseconds 400
    Check "neighbour follows a border drag live ($($rb.L) -> $($mid.L))" ([math]::Abs(($rb.L - $mid.L) - 120) -le 4)
    Close-TestWin $tb; Start-Sleep -Milliseconds 500
    $ra2 = VRect $ta.Hwnd; Check "closing one lets the other fill the screen ($ra2)" (($ra2.R - $ra2.L) -gt 1800)
    [MLT.In]::SetForegroundWindow($ta.Hwnd) | Out-Null; Start-Sleep -Milliseconds 150
    Tile 'move-to-workspace 7'; Start-Sleep -Milliseconds 900
    Check 'move-to-workspace follows the window' ((CurWs 0) -eq 7 -and (Cloaked $ta.Hwnd) -eq 0)
    Close-TestWin $ta; Start-Sleep -Milliseconds 300
    Tile "focus-monitor-workspace 0 $back"; Start-Sleep -Milliseconds 600
    Check 'back on the starting workspace' ((CurWs 0) -eq $back)
}

"shell:"
$p = Get-Process moonlight-shell -ErrorAction SilentlyContinue
Check 'shell running' ($p -ne $null)
if (KomoEngine) { Check 'komorebi running' ((Get-Process komorebi -ErrorAction SilentlyContinue) -ne $null) }
else { Check 'Moonlight tiler running (komorebi stopped)' ((Select-String "$env:LOCALAPPDATA\Moonlight\shell.log" -Pattern 'tiler started' -Quiet) -and -not (Get-Process komorebi -ErrorAction SilentlyContinue)) }
"  shell {0} MB working set, {1} MB private" -f [math]::Round($p.WorkingSet64 / 1MB), [math]::Round($p.PrivateMemorySize64 / 1MB)
$err = Select-String -Path "$env:LOCALAPPDATA\Moonlight\shell.log" -Pattern 'error|exception|crash' -SimpleMatch:$false | Select-Object -Last 3
Check 'no errors in shell.log' ($err -eq $null)
if ($err) { $err | ForEach-Object { "     " + $_.Line } }
if ($fail) { "$fail FAILED" } else { "all passed" }
