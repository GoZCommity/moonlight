# Times each part of the Moonlight shell profile (run with: pwsh -NoProfile -File tests\profile-time.ps1)
$app = Join-Path $env:LOCALAPPDATA 'Programs\Moonlight'
$sw = [Diagnostics.Stopwatch]::StartNew(); $last = 0
function Lap($what) { $now = $sw.ElapsedMilliseconds; "{0,6} ms  {1}" -f ($now - $script:last), $what; $script:last = $now }
$env:MOONLIGHT_QUIET = 1
Lap 'start'
Get-Command eza -ErrorAction SilentlyContinue | Out-Null; Lap 'Get-Command eza'
Get-Command fzf -ErrorAction SilentlyContinue | Out-Null; Lap 'Get-Command fzf'
Get-Command fastfetch -CommandType Application -ErrorAction SilentlyContinue | Out-Null; Lap 'Get-Command fastfetch'
. "$app\arch.ps1"; Lap 'arch.ps1'
. "$app\linux.ps1"; Lap 'linux.ps1'
. "$app\linuxpkg.ps1"; Lap 'linuxpkg.ps1'
. "$app\moonlight.ps1"; Lap 'moonlight.ps1'
$zc = Join-Path $env:LOCALAPPDATA 'Moonlight\zoxide-init.ps1'; if (Test-Path $zc) { . $zc }; Lap 'zoxide init (cached)'
Import-Module PSReadLine; Lap 'PSReadLine'
Set-PSReadLineOption -PredictionSource History; Lap 'PSReadLine options'
$sw2 = [Diagnostics.Stopwatch]::StartNew(); & (Get-Command fastfetch -CommandType Application | Select-Object -First 1).Source | Out-Null; "{0,6} ms  fastfetch itself" -f $sw2.ElapsedMilliseconds
"  total {0} ms" -f $sw.ElapsedMilliseconds
"  PATH entries: $(($env:PATH -split ';').Count)"
