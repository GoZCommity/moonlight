# Night Shift button spam (reads the screen's real gamma ramp while toggling fast) and shortcut self-repair.
# Usage: night-shortcut-test.ps1 [-Deploy] (spams the running build first, deploys, then tests the new one)
# Sends no keys. Refuses to run while Roblox is in front. Leaves Night Shift the way it was.
param([switch]$Deploy, [string]$Log = "$env:TEMP\night-shortcut-test.log")
$ErrorActionPreference = 'Continue'
Set-Content -LiteralPath $Log -Value "started $(Get-Date)"
function Say($t) { Write-Host $t; Add-Content -LiteralPath $Log -Value $t }
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System; using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Threading;
public static class NT {
  [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc, [Out] ushort[] r);
  [DllImport("gdi32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateDC(string a, string b, string c, IntPtr d);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int p);
  public static string Front() { int p; GetWindowThreadProcessId(GetForegroundWindow(), out p); try { return Process.GetProcessById(p).ProcessName; } catch { return ""; } }
  public static int Blue() { IntPtr dc = CreateDC(@"\\.\DISPLAY1", null, null, IntPtr.Zero); var r = new ushort[768]; GetDeviceGammaRamp(dc, r); DeleteDC(dc); return r[767]; }
  // spam the button while sampling; returns: samples, biggest jump, direction changes, last value
  public static double[] Spam(string exe, int presses, int gapMs, int settleMs) {
    var s = new List<int>(); bool stop = false;
    var t = new Thread(delegate() { while (!stop) { s.Add(Blue()); Thread.Sleep(5); } }); t.Start();
    for (int i = 0; i < presses; i++) { var si = new ProcessStartInfo(exe, "nightshift"); si.UseShellExecute = false; Process.Start(si).Dispose(); Thread.Sleep(gapMs); }
    Thread.Sleep(settleMs); stop = true; t.Join();
    int jump = 0, turns = 0, dir = 0;
    for (int i = 1; i < s.Count; i++) { int d = s[i] - s[i-1]; if (d == 0) continue; jump = Math.Max(jump, Math.Abs(d)); int n = Math.Sign(d); if (dir != 0 && n != dir) turns++; dir = n; }
    return new double[] { s.Count, jump, turns, s[s.Count-1] };
  }
}
'@
if ([NT]::Front() -match '^Roblox') { Say 'Roblox in front: not running'; exit 1 }
$sh = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
$slog = "$env:LOCALAPPDATA\Moonlight\shell.log"
$fail = 0
function Check($t, $ok) { if ($ok) { Say "[ok]   $t" } else { Say "[FAIL] $t"; $script:fail++ } }

$start = [NT]::Blue(); Say "blue before: $start"
if ($Deploy) {
    $r = [NT]::Spam($sh, 12, 120, 3500); Say ("old build, 12 presses: samples {0}, biggest jump {1}, direction changes {2}, ends at {3}" -f [object[]]$r)
    if ([NT]::Front() -match '^Roblox') { Say 'Roblox came to the front: not deploying'; exit 1 }
    & "$PSScriptRoot\deploy.ps1" | Out-Null; Start-Sleep 6
    $start = [NT]::Blue(); Say "deployed; blue now: $start"
}
$mark = (Get-Content $slog).Count

$r = [NT]::Spam($sh, 12, 120, 3500); Say ("new build, 12 presses: samples {0}, biggest jump {1}, direction changes {2}, ends at {3}" -f [object[]]$r)
Check "spam: colors move in small steps only (biggest jump $($r[1]))" ($r[1] -gt 0 -and $r[1] -le 1500)
Check "spam: at most one turn per press ($($r[2]) for 12)" ($r[2] -le 12)
Check "even number of presses ends where it began ($($r[3]))" ([math]::Abs($r[3] - $start) -lt 300)
$r = [NT]::Spam($sh, 1, 0, 3200); Check "one press fades fully ($start -> $($r[3]))" ([math]::Abs($r[3] - $start) -gt 15000 -and $r[2] -eq 0)
$r = [NT]::Spam($sh, 1, 0, 3200); Check "pressed again: back to the start ($($r[3]))" ([math]::Abs($r[3] - $start) -lt 300 -and $r[2] -eq 0)

# shortcut repair, on a pretend app
$base = Join-Path $env:TEMP 'mlt-shortcut-test'; Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
foreach ($v in 'version-11aa', 'version-22bb') { New-Item -ItemType Directory "$base\App\$v" -Force | Out-Null; Copy-Item "$env:WINDIR\System32\where.exe" "$base\App\$v\mltapp.exe" }
New-Item -ItemType Directory "$base\Gone\version-1" -Force | Out-Null; Copy-Item "$env:WINDIR\System32\where.exe" "$base\Gone\version-1\gone.exe"
$dir = "$env:USERPROFILE\Documents\Desktop Shortcuts"; $made = -not (Test-Path $dir); if ($made) { New-Item -ItemType Directory $dir | Out-Null }
$ws = New-Object -ComObject WScript.Shell
$a = "$dir\zz-moonlight-test-a.lnk"; $b = "$dir\zz-moonlight-test-b.lnk"
foreach ($x in @($a, "$base\App\version-11aa\mltapp.exe"), @($b, "$base\Gone\version-1\gone.exe")) { $l = $ws.CreateShortcut($x[0]); $l.TargetPath = $x[1]; $l.Arguments = '--keep me'; $l.WorkingDirectory = Split-Path $x[1]; $l.IconLocation = "$($x[1]),0"; $l.Save() }
Remove-Item -LiteralPath "$base\App\version-11aa", "$base\Gone\version-1" -Recurse -Force
& $sh heal-shortcuts; Start-Sleep 3
$l = $ws.CreateShortcut($a)
Check "moved app: target followed ($($l.TargetPath))" ($l.TargetPath -like '*version-22bb\mltapp.exe')
Check 'moved app: icon, folder and arguments right' ($l.IconLocation -like '*version-22bb\mltapp.exe,0' -and $l.WorkingDirectory -like '*version-22bb' -and $l.Arguments -eq '--keep me')
$l = $ws.CreateShortcut($b); Check 'uninstalled app: shortcut left alone' ($l.TargetPath -like '*Gone\version-1\gone.exe')
Remove-Item -LiteralPath $a, $b -Force; Remove-Item -LiteralPath $base -Recurse -Force; if ($made) { Remove-Item -LiteralPath $dir }

# the real Roblox shortcuts
$rob = Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs", $dir -Recurse -Filter '*Roblox*.lnk' -ErrorAction SilentlyContinue
foreach ($f in $rob) { $t = $ws.CreateShortcut($f.FullName).TargetPath; Check "$($f.Name) -> $t" (Test-Path -LiteralPath $t) }
$new = Get-Content $slog | Select-Object -Skip $mark; $new | Where-Object { $_ -match 'shortcut|night|pins' } | ForEach-Object { Say "  log: $_" }
Check 'no errors in shell.log' (-not ($new -match 'CRASH|UI error|Exception'))
Say "done, $fail failed"
