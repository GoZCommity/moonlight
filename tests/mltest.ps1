# Moonlight test driver: tagged synthetic input (the shell treats it like real input), window queries, screenshots.
#   . .\tests\mltest.ps1 ; Send-Keys 'win+space' ; Type-Text 'notepad' ; Send-Keys 'enter'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
if (-not ('MLT.In' -as [type])) {
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic;
namespace MLT {
public static class In {
  [StructLayout(LayoutKind.Sequential)] struct MI { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KI { public ushort vk, scan; public uint flags, time; public IntPtr extra; long pad1; }
  [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MI m; [FieldOffset(0)] public KI k; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public U u; }
  [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int sz);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int s);
  public struct RECT { public int L, T, R, B; public override string ToString() { return L + "," + T + "," + R + "," + B + " (" + (R-L) + "x" + (B-T) + ")"; } }
  static readonly IntPtr Mark = new IntPtr(0x4D4C5445);
  public static void Key(ushort vk, bool up) {
    var a = new INPUT[1]; a[0].type = 1; a[0].u.k.vk = vk; a[0].u.k.extra = Mark;
    a[0].u.k.flags = (up ? 2u : 0u) | (IsExt(vk) ? 1u : 0u);
    SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
  }
  static bool IsExt(ushort vk) { return vk == 0x5B || vk == 0x5C || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E; }
  public static void Mouse(uint flags, uint data) {
    var a = new INPUT[1]; a[0].type = 0; a[0].u.m.flags = flags; a[0].u.m.data = data; a[0].u.m.extra = Mark;
    SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
  }
  public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
  public static string Cls(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
  public static RECT Rect(IntPtr h) { RECT r; if (DwmGetWindowAttribute(h, 9, out r, 16) != 0) GetWindowRect(h, out r); return r; }
}}
'@
}
[MLT.In]::SetProcessDpiAwarenessContext([IntPtr]-4) | Out-Null
$script:VK = @{ win = 0x5B; shift = 0x10; ctrl = 0x11; alt = 0x12; enter = 0x0D; return = 0x0D; esc = 0x1B; escape = 0x1B; space = 0x20; tab = 0x09
    left = 0x25; up = 0x26; right = 0x27; down = 0x28; back = 0x08; backspace = 0x08; delete = 0x2E; slash = 0xBF; home = 0x24; end = 0x23; pageup = 0x21; pagedown = 0x22 }
function Get-Vk([string]$k) {
    $k = $k.ToLower()
    if ($script:VK.ContainsKey($k)) { return $script:VK[$k] }
    if ($k.Length -eq 1) { return [int][char]$k.ToUpper() }
    if ($k -match '^f(\d+)$') { return 0x6F + [int]$Matches[1] }
    throw "unknown key $k"
}
function Send-Keys([string]$combo, [int]$HoldMs = 30) {
    $keys = $combo -split '\+' | ForEach-Object { Get-Vk $_.Trim() }
    foreach ($k in $keys) { [MLT.In]::Key($k, $false); Start-Sleep -Milliseconds 15 }
    Start-Sleep -Milliseconds $HoldMs
    [array]::Reverse($keys); foreach ($k in $keys) { [MLT.In]::Key($k, $true); Start-Sleep -Milliseconds 15 }
}
function Type-Text([string]$t) { [System.Windows.Forms.SendKeys]::SendWait(($t -replace '([+^%~(){}\[\]])', '{$1}')) }
function Move-Mouse([int]$x, [int]$y) { [MLT.In]::SetCursorPos($x, $y) | Out-Null; [MLT.In]::Mouse(0x0001, 0) }
function Drag([int]$x1, [int]$y1, [int]$x2, [int]$y2, [string]$Button = 'left', [switch]$Super, [int]$Steps = 30) {
    $down, $up = if ($Button -eq 'left') { 0x2, 0x4 } elseif ($Button -eq 'right') { 0x8, 0x10 } else { 0x20, 0x40 }
    Move-Mouse $x1 $y1; Start-Sleep -Milliseconds 60
    if ($Super) { [MLT.In]::Key(0x5B, $false); Start-Sleep -Milliseconds 40 }
    [MLT.In]::Mouse($down, 0); Start-Sleep -Milliseconds 40
    for ($i = 1; $i -le $Steps; $i++) { Move-Mouse ([int]($x1 + ($x2 - $x1) * $i / $Steps)) ([int]($y1 + ($y2 - $y1) * $i / $Steps)); Start-Sleep -Milliseconds 12 }
    Start-Sleep -Milliseconds 60
    [MLT.In]::Mouse($up, 0); Start-Sleep -Milliseconds 40
    if ($Super) { [MLT.In]::Key(0x5B, $true) }
}
function Click([int]$x, [int]$y, [string]$Button = 'left') {
    $down, $up = if ($Button -eq 'left') { 0x2, 0x4 } elseif ($Button -eq 'right') { 0x8, 0x10 } else { 0x20, 0x40 }
    Move-Mouse $x $y; Start-Sleep -Milliseconds 40; [MLT.In]::Mouse($down, 0); Start-Sleep -Milliseconds 30; [MLT.In]::Mouse($up, 0)
}
function Scroll([int]$notches, [switch]$Super) {
    if ($Super) { [MLT.In]::Key(0x5B, $false); Start-Sleep -Milliseconds 30 }
    [MLT.In]::Mouse(0x0800, [uint32]([long](120 * $notches) -band 4294967295)); Start-Sleep -Milliseconds 30
    if ($Super) { [MLT.In]::Key(0x5B, $true) }
}
function Fg { $h = [MLT.In]::GetForegroundWindow(); $p = 0; [MLT.In]::GetWindowThreadProcessId($h, [ref]$p) | Out-Null
    [pscustomobject]@{ Hwnd = $h; Exe = (Get-Process -Id $p -ErrorAction SilentlyContinue).ProcessName; Title = [MLT.In]::Title($h); Class = [MLT.In]::Cls($h); Rect = [MLT.In]::Rect($h).ToString() } }
function Win-Rect($hwnd) { [MLT.In]::Rect([IntPtr]$hwnd).ToString() }
function Snap([string]$Name, [int]$X = 0, [int]$Y = 0, [int]$W = 1920, [int]$H = 1080, [double]$Scale = 0.5) {
    & (Join-Path (Split-Path $PSScriptRoot) 'snap.ps1') -Name $Name -X $X -Y $Y -W $W -H $H -Scale $Scale
}
function Komo { (& "$env:LOCALAPPDATA\Moonlight\bin\komorebic.exe" state | ConvertFrom-Json) }

# ---- Moonlight tiler helpers
$script:Shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
function Tile([string]$cmd) { & $script:Shell tile $cmd.Split(' ') }                       # a tiler command, no keys sent
function TState { Start-Sleep -Milliseconds 800; Get-Content "$env:LOCALAPPDATA\Moonlight\tiler-state.json" -Raw | ConvertFrom-Json }
function New-TestWin([string]$Title, [int]$X = 200, [int]$Y = 200, [int]$W = 640, [int]$H = 420) {
    $p = Start-Process (Join-Path $PSScriptRoot 'tilewin.exe') -PassThru -ArgumentList "`"$Title`"", $X, $Y, $W, $H   # tests\tilewin.cs
    for ($i = 0; $i -lt 60; $i++) { $h = [MLT.In]::FindWindow([NullString]::Value, $Title); if ($h -ne [IntPtr]::Zero) { return [pscustomobject]@{ Hwnd = $h; Pid = $p.Id; Title = $Title } }; Start-Sleep -Milliseconds 100 }
    throw "test window $Title did not open"
}
if (-not ('MLT.Rel2' -as [type])) { Add-Type -Namespace MLT -Name Rel2 -MemberDefinition '[StructLayout(LayoutKind.Sequential)] public struct MI { public int dx, dy; public uint data, flags, time; public IntPtr extra; } [StructLayout(LayoutKind.Sequential)] public struct INP { public uint type; public MI m; } [DllImport("user32.dll")] public static extern uint SendInput(uint n, INP[] i, int sz); public static void Move(int dx, int dy) { var a = new INP[1]; a[0].type = 0; a[0].m.dx = dx; a[0].m.dy = dy; a[0].m.flags = 1; a[0].m.extra = new IntPtr(0x4D4C5445); SendInput(1, a, Marshal.SizeOf(typeof(INP))); }' }
function Move-Rel([int]$dx, [int]$dy, [int]$Times = 1) { for ($i = 0; $i -lt $Times; $i++) { [MLT.Rel2]::Move($dx, $dy); Start-Sleep -Milliseconds 12 } }   # like a real hand moving the mouse
function KomoEngine { Test-Path "$env:LOCALAPPDATA\Moonlight\tiler-komorebi" }
# focused workspace of a monitor / hwnds tiled on the visible workspaces, with either tiling engine
function CurWs([int]$mon = 0) { if (KomoEngine) { (Komo).monitors.elements[$mon].workspaces.focused } else { (TState).mons[$mon].cur } }
function TiledNow {
    if (KomoEngine) { return @((Komo).monitors.elements | ForEach-Object { $_.workspaces.elements[$_.workspaces.focused].containers.elements | ForEach-Object { $_.windows.elements.hwnd } }) }
    $st = TState; $o = @()
    function Walk($n) { if ($null -eq $n) { return }; if ($null -ne $n.h) { $script:__l += [long]$n.h } else { Walk $n.a; Walk $n.b } }
    foreach ($m in $st.mons) { $script:__l = @(); Walk $m.ws[$m.cur].tree; $o += $script:__l }
    return $o
}
function Close-TestWin($w) { Stop-Process -Id $w.Pid -Force -ErrorAction SilentlyContinue }
function VRect($h) { [MLT.In]::Rect([IntPtr]$h) }    # visible frame: .L .T .R .B
if (-not ('MLT.Dwm' -as [type])) { Add-Type -Namespace MLT -Name Dwm -MemberDefinition '[DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);' }
function Cloaked($h) { $v = 0; [MLT.Dwm]::DwmGetWindowAttribute([IntPtr]$h, 14, [ref]$v, 4) | Out-Null; $v }

