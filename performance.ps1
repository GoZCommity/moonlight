# Conservative, reversible performance tweaks. Run in an ADMIN PowerShell.
# Does NOT touch Defender, Windows Update, or services. Undo with -Revert.
param([switch]$Revert)

$ErrorActionPreference = 'Stop'

function Set-Reg($path, $name, $value, $type = 'DWord') {
    if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
    Set-ItemProperty -Path $path -Name $name -Value $value -Type $type
}

if ($Revert) {
    powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e   # Balanced
    Set-Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' 'EnableTransparency' 1
    Set-Reg 'HKCU:\Control Panel\Desktop\WindowMetrics' 'MinAnimate' '1' 'String'
    Set-Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' 'TaskbarAnimations' 1
    Write-Host 'Reverted.' -ForegroundColor Yellow
    return
}

try { Checkpoint-Computer -Description 'pre-performance-tweaks' -RestorePointType MODIFY_SETTINGS } catch { Write-Warning "Restore point skipped: $($_.Exception.Message)" }

# Ultimate Performance power plan
$out = powercfg -duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61 2>$null
if ($out -match '([0-9a-f-]{36})') { powercfg /setactive $Matches[1] }

# Game Mode on
Set-Reg 'HKCU:\Software\Microsoft\GameBar' 'AutoGameModeEnabled' 1

# Fewer effects (komorebi handles window animation itself)
Set-Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' 'EnableTransparency' 0
Set-Reg 'HKCU:\Control Panel\Desktop\WindowMetrics' 'MinAnimate' '0' 'String'
Set-Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' 'TaskbarAnimations' 0

# Snappier UI
Set-Reg 'HKCU:\Control Panel\Desktop' 'MenuShowDelay' '0' 'String'

# Hardware-accelerated GPU scheduling (takes effect after reboot, needs supported GPU)
Set-Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers' 'HwSchMode' 2

Write-Host 'Done. Reboot to apply everything. Re-run with -Revert to undo.' -ForegroundColor Green
