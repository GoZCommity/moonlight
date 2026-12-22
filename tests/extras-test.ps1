# Tests the 2.5 window extras on spare workspace 9 (monitor 1): scratchpad, pin, opacity, gaps, smart gaps,
# rotate split, equalize, center, show desktop, move to next workspace, back-and-forth, close workspace.
. "$PSScriptRoot\mltest.ps1"
$fail = 0
function Check($name, $ok) { if ($ok) { "  ok   $name" } else { "  FAIL $name"; $script:fail++ } }
if (-not ('TT.X' -as [type])) { Add-Type -Namespace TT -Name X -MemberDefinition '[DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i); [DllImport("user32.dll")] public static extern bool GetLayeredWindowAttributes(IntPtr h, out uint k, out byte a, out uint f); [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h); [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);' }
function Alpha($h) { $k = 0; $a = [byte]0; $f = 0; if ([TT.X]::GetLayeredWindowAttributes([IntPtr]$h, [ref]$k, [ref]$a, [ref]$f)) { [int]$a } else { 255 } }
function Topmost($h) { ([TT.X]::GetWindowLong([IntPtr]$h, -20) -band 0x8) -ne 0 }
function Focus($w) { [MLT.In]::SetForegroundWindow($w.Hwnd) | Out-Null; Start-Sleep -Milliseconds 200 }
$back = CurWs 0
Tile 'focus-monitor-workspace 0 8'; Start-Sleep -Milliseconds 500
$a = New-TestWin 'MLT XA' 300 300; Start-Sleep -Milliseconds 500; $b = New-TestWin 'MLT XB' 400 300; Start-Sleep -Milliseconds 500; $c = New-TestWin 'MLT XC' 500 300; Start-Sleep -Milliseconds 700
$ra = VRect $a.Hwnd; $rb = VRect $b.Hwnd; $rc = VRect $c.Hwnd
"windows: A $ra | B $rb | C $rc"

Focus $c; Tile 'toggle-split'; Start-Sleep -Milliseconds 500
$rb2 = VRect $b.Hwnd; $rc2 = VRect $c.Hwnd; Check "rotate split: B and C go side by side ($rb2 | $rc2)" ($rb2.T -eq $rc2.T -and $rb2.L -ne $rc2.L)
Tile 'toggle-split'; Start-Sleep -Milliseconds 400
Focus $a; foreach ($i in 1..3) { Tile 'resize-axis horizontal increase'; Start-Sleep -Milliseconds 150 }; Start-Sleep -Milliseconds 400
$wa = (VRect $a.Hwnd).R - (VRect $a.Hwnd).L; Tile 'equalize'; Start-Sleep -Milliseconds 500; $wa2 = (VRect $a.Hwnd).R - (VRect $a.Hwnd).L
Check "equalize: A back to half width ($wa -> $wa2)" ([math]::Abs($wa2 - 940) -le 4)

Tile 'toggle-gaps'; Start-Sleep -Milliseconds 500; $g = VRect $a.Hwnd; Check "gaps off: A touches the edge ($g)" ($g.L -eq 0)
Tile 'toggle-gaps'; Start-Sleep -Milliseconds 500; $g = VRect $a.Hwnd; Check "gaps back ($g)" ($g.L -eq 14)

Focus $b; Tile 'opacity'; Start-Sleep -Milliseconds 300; $a1 = Alpha $b.Hwnd; Tile 'opacity'; Start-Sleep -Milliseconds 300; $a2 = Alpha $b.Hwnd; Tile 'opacity'; Start-Sleep -Milliseconds 300; $a3 = Alpha $b.Hwnd
Check "opacity cycles 90 / 75 / 100 % ($a1, $a2, $a3)" ($a1 -eq 229 -and $a2 -eq 191 -and $a3 -eq 255)

Focus $b; Tile 'pin'; Start-Sleep -Milliseconds 500; Check "pin: B floats and stays on top" ((Topmost $b.Hwnd))
Tile 'focus-monitor-workspace 0 7'; Start-Sleep -Milliseconds 700
Check "pin: B came along to workspace 8 (A, C hidden)" ((Cloaked $b.Hwnd) -eq 0 -and (Cloaked $a.Hwnd) -eq 2 -and (Cloaked $c.Hwnd) -eq 2)
Tile 'focus-monitor-workspace 0 8'; Start-Sleep -Milliseconds 700
Focus $b; Tile 'pin'; Start-Sleep -Milliseconds 300; Check "unpin: not on top any more" (-not (Topmost $b.Hwnd))
Focus $b; Tile 'center'; Start-Sleep -Milliseconds 500; $rb = VRect $b.Hwnd; $cx = ($rb.L + $rb.R) / 2; Check "center: B centered ($rb)" ([math]::Abs($cx - 960) -le 4)
Focus $b; Tile 'toggle-float'; Start-Sleep -Milliseconds 500

Focus $c; Tile 'scratchpad send'; Start-Sleep -Milliseconds 600; Check "scratchpad: C hidden away" ((Cloaked $c.Hwnd) -ne 0)
Tile 'scratchpad toggle'; Start-Sleep -Milliseconds 700; $rcs = VRect $c.Hwnd; Check "scratchpad: C shows centered over everything ($rcs)" ((Cloaked $c.Hwnd) -eq 0 -and [math]::Abs(($rcs.L + $rcs.R) / 2 - 960) -le 30)
Tile 'scratchpad toggle'; Start-Sleep -Milliseconds 500; Check "scratchpad: hides again" ((Cloaked $c.Hwnd) -ne 0)
Tile 'scratchpad toggle'; Start-Sleep -Milliseconds 500; Focus $c; Tile 'scratchpad send'; Start-Sleep -Milliseconds 600
Check "scratchpad: sending it again brings it back tiled" ((Cloaked $c.Hwnd) -eq 0 -and (TiledNow) -contains [long]$c.Hwnd)

Tile 'show-desktop'; Start-Sleep -Milliseconds 700; Check "show desktop: all tucked away" ([TT.X]::IsIconic($a.Hwnd) -and [TT.X]::IsIconic($b.Hwnd))
Tile 'show-desktop'; Start-Sleep -Milliseconds 900; Check "show desktop again: all back" (-not [TT.X]::IsIconic($a.Hwnd) -and -not [TT.X]::IsIconic($b.Hwnd))

New-Item "$env:LOCALAPPDATA\Moonlight\smart-gaps" -ItemType File -Force | Out-Null; Start-Sleep -Milliseconds 400
Focus $a; Tile 'move-to-workspace-rel prev'; Start-Sleep -Milliseconds 900
Check "move to previous workspace: followed to 8 ($(CurWs 0))" ((CurWs 0) -eq 7)
$sa = VRect $a.Hwnd; Check "smart gaps: alone on its workspace, no gaps ($sa)" ($sa.L -eq 0 -and $sa.R -eq 1920)
Remove-Item "$env:LOCALAPPDATA\Moonlight\smart-gaps"; Start-Sleep -Milliseconds 400; Tile 'retile'; Start-Sleep -Milliseconds 500
Focus $a; Tile 'move-to-workspace-rel next'; Start-Sleep -Milliseconds 900; Check "move to next workspace: back on 9" ((CurWs 0) -eq 8)
# back-and-forth: Super+9 while on 9 goes to the one before (8)
Tile 'focus-monitor-workspace 0 7'; Start-Sleep -Milliseconds 600; Tile 'focus-monitor-workspace 0 8'; Start-Sleep -Milliseconds 600
if ((Fg).Exe -notmatch '^Roblox') { Send-Keys 'win+9'; Start-Sleep -Milliseconds 800; Check "back-and-forth: Super+9 on 9 -> 8 ($(CurWs 0))" ((CurWs 0) -eq 7); Send-Keys 'win+9'; Start-Sleep -Milliseconds 800 }
Tile 'close-workspace'; Start-Sleep -Milliseconds 1200; Check "close workspace: all three closed" (-not [TT.X]::IsWindow($a.Hwnd) -and -not [TT.X]::IsWindow($b.Hwnd) -and -not [TT.X]::IsWindow($c.Hwnd))
foreach ($w in $a, $b, $c) { Close-TestWin $w }
Tile "focus-monitor-workspace 0 $back"; Start-Sleep -Milliseconds 600
if ($fail) { "$fail FAILED" } else { 'all passed' }
