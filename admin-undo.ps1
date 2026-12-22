# Undoes admin.ps1 and removes the all-users apps Moonlight installed. Run elevated (uninstall.ps1 asks for it).
# Removed apps come back from the Microsoft Store. Kept: 7-Zip, the Nerd Font, long file paths (normal and harmless).
$ErrorActionPreference = 'Continue'
$P = $PSScriptRoot
$log = Join-Path $env:TEMP 'moonlight-admin-undo.log'
"Moonlight admin undo $(Get-Date)" | Set-Content $log
function Unset($path, $name) { foreach ($n in @($name)) { Remove-ItemProperty -Path $path -Name $n -ErrorAction SilentlyContinue } }
function Step($name, [scriptblock]$do) {
    Write-Host "  $name ... " -NoNewline -ForegroundColor Gray
    try { & $do; Write-Host 'ok' -ForegroundColor White; "[ok]   $name" | Add-Content $log } catch { Write-Host "skipped ($($_.Exception.Message))" -ForegroundColor DarkGray; "[skip] $name : $_" | Add-Content $log }
}
Write-Host "`n  Moonlight: undoing admin changes`n" -ForegroundColor White

Step 'ad blocker DNS off' { if (Test-Path "$P\adblock.ps1") { & "$P\adblock.ps1" -Off | Out-Null } }
Step 'sudo back to off' { if (Test-Path "$env:SystemRoot\System32\sudo.exe") { & "$env:SystemRoot\System32\sudo.exe" config --disable 2>$null | Out-Null } }
Step 'Developer Mode off' { Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' 'AllowDevelopmentWithoutDevLicense' 0 -ErrorAction Stop }
Step 'Balanced power plan (Ultimate Performance removed)' {
    powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e
    foreach ($m in [regex]::Matches((powercfg /list) -join "`n", '([0-9a-f-]{36})\s+\(Ultimate Performance\)')) { powercfg /delete $m.Groups[1].Value | Out-Null }
}
Step 'hibernation and fast startup back on' { powercfg /hibernate on }
Step 'GPU scheduling back to the driver default' { Unset 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers' 'HwSchMode' }
Step 'game/audio priority back to Windows defaults' {
    $mm = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile'
    Set-ItemProperty $mm 'SystemResponsiveness' 20 -Type DWord; Set-ItemProperty $mm 'NetworkThrottlingIndex' 10 -Type DWord
}
Step 'Start/search/Copilot/telemetry policies removed' {
    foreach ($n in 'DisableWindowsConsumerFeatures', 'DisableSoftLanding', 'DisableCloudOptimizedContent', 'DisableConsumerAccountStateContent') { Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent' $n }
    Unset 'HKCU:\Software\Policies\Microsoft\Windows\Explorer' 'DisableSearchBoxSuggestions'
    foreach ($n in 'DisableWebSearch', 'ConnectedSearchUseWeb', 'AllowCortana') { Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Search' $n }
    Unset 'HKCU:\Software\Policies\Microsoft\Windows\WindowsCopilot' 'TurnOffWindowsCopilot'
    Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot' 'TurnOffWindowsCopilot'
    foreach ($n in 'DisableAIDataAnalysis', 'AllowRecallEnablement') { Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI' $n }
    Unset 'HKCU:\Software\Policies\Microsoft\Windows\WindowsAI' 'DisableAIDataAnalysis'
    Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Dsh' 'AllowNewsAndInterests'
    foreach ($n in 'AllowTelemetry', 'DoNotShowFeedbackNotifications') { Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection' $n }
    Set-Service DiagTrack -StartupType Automatic -ErrorAction SilentlyContinue; Start-Service DiagTrack -ErrorAction SilentlyContinue
    Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo' 'DisabledByGroupPolicy'
    foreach ($n in 'PublishUserActivities', 'UploadUserActivities', 'DisableAcrylicBackgroundOnLogon', 'DisableLogonBackgroundImage') { Unset 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' $n }
    Unset 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore' 'SystemRestorePointCreationFrequency'
}
Step 'Moonlight lock and sign-in screen removed' {
    Remove-Item 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP' -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item "$env:ProgramData\Moonlight" -Recurse -Force -ErrorAction SilentlyContinue
}
Step 'komorebi, whkd and YASB uninstalled' {
    Get-Process komorebi, komorebi-bar, whkd, yasb -ErrorAction SilentlyContinue | Stop-Process -Force
    foreach ($id in 'LGUG2Z.komorebi', 'LGUG2Z.whkd', 'AmN.yasb') {
        winget uninstall --id $id -e --silent --disable-interactivity --accept-source-agreements *> $null
    }
}
Step 'WSL / Virtual Machine Platform off (only if no Linux distro was ever installed)' {
    $distros = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' -ErrorAction SilentlyContinue | ForEach-Object { $_.GetValue('DistributionName') } | Where-Object { $_ }
    if ($distros) { throw "kept: you have a Linux distro ($($distros -join ', '))" }
    if (Get-Process 'Docker Desktop' -ErrorAction SilentlyContinue) { throw 'kept: Docker Desktop uses it' }
    wsl.exe --uninstall *> $null
    Disable-WindowsOptionalFeature -Online -FeatureName VirtualMachinePlatform, Microsoft-Windows-Subsystem-Linux -NoRestart -ErrorAction SilentlyContinue | Out-Null
}
Write-Host "`n  Done. Restart the PC to finish. Log: $log" -ForegroundColor White
Start-Sleep 3
