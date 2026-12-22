# Moonlight Net: one-time setup (run elevated, ONE "Yes" prompt). After this the bar's Moonlight Ad Block and
# Moonlight VPN buttons switch on and off without any prompt.
#  * copies the helper + GoodbyeDPI / Tor / sing-box into C:\Program Files\Moonlight Net (only admins can change it,
#    so nothing else on the PC can swap them out and ride along on the elevation)
#  * registers the task \Moonlight\Net: runs that helper elevated for this user when Moonlight asks
#   -Remove: turns everything off (DNS back to automatic) and removes the task and the folder
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal($me)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", $(if ($Remove) { '-Remove' }) ; return
}
$dst = Join-Path $env:ProgramFiles 'Moonlight Net'
$log = Join-Path $env:LOCALAPPDATA 'Moonlight\net-setup.log'
function Say($m) { "$(Get-Date -Format s) $m" | Out-File $log -Append -Encoding utf8 }
try {
    if ($Remove) {
        if (Test-Path "$dst\moonlight-net.exe") { & "$dst\moonlight-net.exe" off | Out-Null }
        Unregister-ScheduledTask -TaskName 'Net' -TaskPath '\Moonlight\' -Confirm:$false -ErrorAction SilentlyContinue
        Remove-Item $dst -Recurse -Force -ErrorAction SilentlyContinue
        Say 'removed'; return
    }
    $app = Split-Path -Parent $PSCommandPath
    $tools = Join-Path $env:LOCALAPPDATA 'Moonlight\bin\net'
    New-Item -ItemType Directory -Force $dst | Out-Null
    Copy-Item (Join-Path $app 'bin\moonlight-net.exe') $dst -Force
    # an update: stop the running tools first so their files can be replaced
    if (Test-Path "$dst\moonlight-net.exe") { & "$dst\moonlight-net.exe" off | Out-Null }
    # robocopy only replaces what changed: the WinDivert driver stays loaded by Windows and is skipped when identical
    foreach ($d in 'goodbyedpi', 'tor', 'tor-data', 'sing-box') { if (Test-Path "$tools\$d") { robocopy "$tools\$d" "$dst\$d" /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null; if ($LASTEXITCODE -ge 8) { Say "could not update $d (robocopy $LASTEXITCODE)" } } }
    Copy-Item "$tools\*.version" $dst -Force -ErrorAction SilentlyContinue
    # admins and SYSTEM write, everyone else only reads
    icacls $dst /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' '*S-1-5-11:(OI)(CI)RX' | Out-Null
    $action = New-ScheduledTaskAction -Execute "$dst\moonlight-net.exe" -Argument 'apply'
    $principal = New-ScheduledTaskPrincipal -UserId $me.Name -LogonType Interactive -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances Queue -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
    Register-ScheduledTask -TaskName 'Net' -TaskPath '\Moonlight\' -Action $action -Principal $principal -Settings $settings -Force | Out-Null
    Say "installed to $dst"
    Start-ScheduledTask -TaskPath '\Moonlight\' -TaskName 'Net'
} catch { Say "ERROR $_" }
