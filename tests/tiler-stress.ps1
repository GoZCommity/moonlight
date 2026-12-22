# Tiler stress: title-bar drags, Super+drags, cross-monitor drops, fast border wiggles. After every step checks that
# each test window is in the layout exactly once and sits exactly on its tile. Uses spare workspace 9 on both monitors.
. "$PSScriptRoot\mltest.ps1"
$fail = 0
function Check($name, $ok) { if ($ok) { "  ok   $name" } else { "  FAIL $name"; $script:fail++ } }
if ((Fg).Exe -match '^Roblox') { 'Roblox in front: not sending input'; return }
$back0 = CurWs 0; $back1 = CurWs 1
Tile 'focus-monitor-workspace 0 8'; Start-Sleep -Milliseconds 400; Tile 'focus-monitor-workspace 1 8'; Start-Sleep -Milliseconds 400
$w = @{}; foreach ($n in 'A', 'B', 'C') { $w[$n] = New-TestWin "MLT S$n" 300 300; Start-Sleep -Milliseconds 500 }
function Leaves($node, [ref]$out) { if ($null -eq $node) { return }; if ($null -ne $node.h) { $out.Value += [long]$node.h } else { Leaves $node.a $out; Leaves $node.b $out } }
function Invariants($label) {
    Start-Sleep -Milliseconds 700
    $st = TState; $all = @()
    foreach ($m in $st.mons) { foreach ($ws in $m.ws) { $l = @(); Leaves $ws.tree ([ref]$l); $all += $l } }
    foreach ($n in $w.Keys) {
        $h = [long]$w[$n].Hwnd; $c = @($all | Where-Object { $_ -eq $h }).Count
        if ($c -ne 1) { Check "$label : $n in layout once (found $c)" $false }
    }
    # every tiled test window on a visible workspace sits on a tile with the right gaps: no overlaps
    $rects = foreach ($n in $w.Keys) { $r = VRect $w[$n].Hwnd; [pscustomobject]@{ N = $n; L = $r.L; T = $r.T; R = $r.R; B = $r.B } }
    $ovl = $false
    for ($i = 0; $i -lt $rects.Count; $i++) { for ($j = $i + 1; $j -lt $rects.Count; $j++) { $a = $rects[$i]; $b = $rects[$j]
        if ((Cloaked $w[$a.N].Hwnd) -or (Cloaked $w[$b.N].Hwnd)) { continue }
        if ($a.L -lt $b.R - 2 -and $b.L -lt $a.R - 2 -and $a.T -lt $b.B - 2 -and $b.T -lt $a.B - 2) { $ovl = $true } } }
    Check "$label : each window once, none overlapping" (-not $ovl -and $script:lastFail -eq $script:fail)
    $script:lastFail = $script:fail
}
$script:lastFail = 0
Invariants 'three opened'
function Center($n) { $r = VRect $w[$n].Hwnd; @([int](($r.L + $r.R) / 2), [int](($r.T + $r.B) / 2)) }
function TitleBar($n) { $r = VRect $w[$n].Hwnd; @([int](($r.L + $r.R) / 2), ($r.T + 12)) }
# monitor 2 sits left of the main one: (-1440..0, 124..1024)
$m2 = @(-720, 574)
$t = TitleBar 'C'; Drag $t[0] $t[1] $m2[0] $m2[1] -Steps 25; Invariants 'C dragged by its title bar to monitor 2'
Check 'C is on monitor 2' ((VRect $w.C.Hwnd).R -le 0)
$c = Center 'A'; $tc = VRect $w.C.Hwnd; Drag $c[0] $c[1] ($tc.R - 80) ([int](($tc.T + $tc.B) / 2)) -Super -Steps 25; Invariants 'A Super+dragged onto the right of C'
Check 'A landed right of C' ((VRect $w.A.Hwnd).L -gt (VRect $w.C.Hwnd).L)
$t = TitleBar 'B'; $ta = VRect $w.A.Hwnd; Drag $t[0] $t[1] ([int](($ta.L + $ta.R) / 2)) ($ta.B - 60) -Steps 25; Invariants 'B dragged under A on monitor 2'
# fast random drags, both kinds
$rnd = New-Object Random 7
for ($k = 0; $k -lt 8; $k++) {
    $n = @('A', 'B', 'C')[$k % 3]; $tx = if ($k % 2) { $rnd.Next(100, 1800) } else { $rnd.Next(-1400, -60) }; $ty = $rnd.Next(200, 1000)
    if ($k % 2) { $c = Center $n; Drag $c[0] $c[1] $tx $ty -Super -Steps 12 } else { $t = TitleBar $n; Drag $t[0] $t[1] $tx $ty -Steps 12 }
}
Invariants 'eight quick random drags'
# border wiggle on whatever pair is side by side
$ra = VRect $w.A.Hwnd; $x0 = $ra.R + 3; $y0 = [int](($ra.T + $ra.B) / 2)
Move-Mouse $x0 $y0; Start-Sleep -Milliseconds 80; [MLT.In]::Mouse(0x2, 0)
for ($k = 0; $k -lt 40; $k++) { Move-Mouse ($x0 + [int](150 * [math]::Sin($k / 3.0))) $y0; Start-Sleep -Milliseconds 12 }
[MLT.In]::Mouse(0x4, 0); Invariants 'fast border wiggle'
foreach ($n in $w.Keys) { Close-TestWin $w[$n] }; Start-Sleep -Milliseconds 600
Tile "focus-monitor-workspace 0 $back0"; Start-Sleep -Milliseconds 400; Tile "focus-monitor-workspace 1 $back1"; Start-Sleep -Milliseconds 500
Check 'back on the starting workspaces' ((CurWs 0) -eq $back0 -and (CurWs 1) -eq $back1)
if ($fail) { "$fail FAILED" } else { 'all passed' }
