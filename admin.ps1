# Moonlight admin bundle: every change that needs admin, in ONE elevated run (one UAC Yes).
# Starts with a System Restore point. Log: admin.log next to this script. Undo most of it: admin-undo.ps1
param([string]$Only, [string]$Bloat)   # -Only "adblock,sudo,...": just those steps (from Moonlight Setup); -Bloat "id,id": apps to remove
$ErrorActionPreference = 'Stop'
$P = $PSScriptRoot
$pick = if ($Only) { $Only -split ',' | ForEach-Object { $_.Trim() } } else { @() }
$log = Join-Path $P 'admin.log'
"Moonlight admin run $(Get-Date)" | Set-Content $log
$me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { Write-Host 'Run this elevated (sudo .\admin.ps1)' -ForegroundColor Yellow; return }

function Step($id, $name, [scriptblock]$do) {
    if ($pick.Count -and $pick -notcontains $id) { return }
    Write-Host "  $name ... " -NoNewline -ForegroundColor Gray
    try { $r = & $do; Write-Host 'ok' -ForegroundColor White; "[ok]   $name $r" | Add-Content $log }
    catch { Write-Host "skipped ($($_.Exception.Message))" -ForegroundColor DarkGray; "[skip] $name : $($_.Exception.Message)" | Add-Content $log }
}
function Reg($path, $name, $value, $type = 'DWord') {
    if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
    Set-ItemProperty -Path $path -Name $name -Value $value -Type $type
}
Write-Host "`n  Moonlight: admin upgrades`n" -ForegroundColor White

# ---------------------------------------------------------------- safety net
Step 'restore' 'System Restore point' {
    Enable-ComputerRestore -Drive "$env:SystemDrive\"
    Reg 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore' 'SystemRestorePointCreationFrequency' 0
    Checkpoint-Computer -Description 'Before Moonlight admin upgrades' -RestorePointType MODIFY_SETTINGS
}

# ---------------------------------------------------------------- ad blocker
Step 'adblock' 'System-wide ad blocker (AdGuard DNS over HTTPS)' { & "$P\adblock.ps1" | Out-Null }

# ---------------------------------------------------------------- Linux-style system
Step 'sudo' 'Real sudo in the terminal (Windows sudo, inline mode)' {
    if (-not (Test-Path "$env:SystemRoot\System32\sudo.exe")) { throw 'this Windows build has no sudo.exe' }
    & "$env:SystemRoot\System32\sudo.exe" config --enable normal | Out-Null
}
Step 'devmode' 'Developer Mode (symlinks without admin: ln -s just works)' {
    Reg 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' 'AllowDevelopmentWithoutDevLicense' 1
    Reg 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' 'AllowAllTrustedApps' 1
}
Step 'longpaths' 'Long file paths (no 260-character limit)' { Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem' 'LongPathsEnabled' 1 }
Step 'fonts' 'JetBrainsMono Nerd Font for every app' {
    foreach ($f in Get-ChildItem "$env:LOCALAPPDATA\Microsoft\Windows\Fonts\JetBrainsMonoNerdFont-*.ttf") {
        $dst = "$env:SystemRoot\Fonts\$($f.Name)"
        if (-not (Test-Path $dst)) { Copy-Item $f.FullName $dst }
        Reg 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts' "JetBrainsMono NF $($f.BaseName -replace '^JetBrainsMonoNerdFont-','') (TrueType)" $f.Name String
    }
}
Step '7zip' '7-Zip (for the shareable bundle and archives)' {
    winget install --id 7zip.7zip -e --scope machine --silent --accept-package-agreements --accept-source-agreements --disable-interactivity | Out-Null
    if (-not (Test-Path "$env:ProgramFiles\7-Zip\7z.exe")) { throw '7-Zip did not install' }
    $mp = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    if ($mp -notlike "*7-Zip*") { [Environment]::SetEnvironmentVariable('Path', "$mp;$env:ProgramFiles\7-Zip", 'Machine') }
}
Step 'wsl' 'Linux app support (WSL; finishes after a reboot)' {
    wsl.exe --install --no-distribution 2>&1 | Out-Null
    'reboot, then: wsl --install -d Ubuntu'
}

# ---------------------------------------------------------------- performance
Step 'ultimate' 'Ultimate Performance power plan' {
    $list = powercfg /list
    $g = if ($list -match 'Ultimate Performance') { ([regex]'([0-9a-f-]{36})\s+\(Ultimate Performance\)').Match(($list -join "`n")).Groups[1].Value }
         else { ([regex]'([0-9a-f-]{36})').Match((powercfg -duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61)).Groups[1].Value }
    powercfg /setactive $g
}
Step 'hags' 'Hardware-accelerated GPU scheduling (after reboot)' { Reg 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers' 'HwSchMode' 2 }
Step 'hibernate' 'Hibernation off (frees disk, cleaner boots)' { powercfg /hibernate off }
Step 'priority' 'Games and audio get priority' {
    $mm = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile'
    Reg $mm 'SystemResponsiveness' 10
    Reg $mm 'NetworkThrottlingIndex' 0xffffffff
}

# ---------------------------------------------------------------- privacy, ads, AI
Step 'noads' 'No suggested/auto-installed apps or Start ads' {
    $cc = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent'
    Reg $cc 'DisableWindowsConsumerFeatures' 1; Reg $cc 'DisableSoftLanding' 1; Reg $cc 'DisableCloudOptimizedContent' 1; Reg $cc 'DisableConsumerAccountStateContent' 1
}
Step 'nowebsearch' 'No web results in search' {
    Reg 'HKCU:\Software\Policies\Microsoft\Windows\Explorer' 'DisableSearchBoxSuggestions' 1
    $ws = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Search'
    Reg $ws 'DisableWebSearch' 1; Reg $ws 'ConnectedSearchUseWeb' 0; Reg $ws 'AllowCortana' 0
}
Step 'noai' 'Copilot and Recall off' {
    Reg 'HKCU:\Software\Policies\Microsoft\Windows\WindowsCopilot' 'TurnOffWindowsCopilot' 1
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot' 'TurnOffWindowsCopilot' 1
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI' 'DisableAIDataAnalysis' 1
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI' 'AllowRecallEnablement' 0
    Reg 'HKCU:\Software\Policies\Microsoft\Windows\WindowsAI' 'DisableAIDataAnalysis' 1
}
Step 'widgets' 'Widgets off' { Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Dsh' 'AllowNewsAndInterests' 0 }
Step 'telemetry' 'Telemetry to minimum' {
    $dc = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection'
    Reg $dc 'AllowTelemetry' 0; Reg $dc 'DoNotShowFeedbackNotifications' 1
    Stop-Service DiagTrack -Force -ErrorAction SilentlyContinue; Set-Service DiagTrack -StartupType Disabled
}
Step 'adid' 'Advertising ID and activity history off' {
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo' 'DisabledByGroupPolicy' 1
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' 'PublishUserActivities' 0
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' 'UploadUserActivities' 0
}
Step 'bloat' 'Remove preinstalled bloat (reinstall any from the Store)' {
    $bloat = if ($Bloat) { $Bloat -split ',' } else { 'Microsoft.BingNews', 'Microsoft.BingWeather', 'Microsoft.GetHelp', 'Microsoft.Getstarted', 'Microsoft.MicrosoftSolitaireCollection',
             'Microsoft.WindowsFeedbackHub', 'Clipchamp.Clipchamp', 'Microsoft.MicrosoftOfficeHub', 'Microsoft.PowerAutomateDesktop',
             'Microsoft.Todos', 'Microsoft.549981C3F5F10', 'Microsoft.People', 'MicrosoftCorporationII.MicrosoftFamily', 'Microsoft.WindowsMaps',
             'MicrosoftTeams', 'MSTeams', 'Microsoft.Copilot', 'Microsoft.Windows.DevHome', 'Microsoft.BingSearch' }
    $gone = @()
    foreach ($n in $bloat) {
        $pk = Get-AppxPackage -AllUsers -Name $n -ErrorAction SilentlyContinue
        if ($pk) { $pk | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue; $gone += $n }
        Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq $n | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null
    }
    "removed: $($gone -join ', ')"
}

# ---------------------------------------------------------------- Moonlight lock + sign-in screen
Step 'lockscreen' 'Moonlight lock screen and sign-in screen' {
    $src = "$env:USERPROFILE\Pictures\Wallpapers\lockscreen.png"
    if (-not (Test-Path $src)) { throw 'lockscreen.png missing (run walls.ps1 -Only lockscreen)' }
    $dir = "$env:ProgramData\Moonlight"; New-Item -ItemType Directory -Force $dir | Out-Null
    Copy-Item $src "$dir\lockscreen.png" -Force
    $csp = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP'
    Reg $csp 'LockScreenImagePath' "$dir\lockscreen.png" String; Reg $csp 'LockScreenImageUrl' "$dir\lockscreen.png" String; Reg $csp 'LockScreenImageStatus' 1
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' 'DisableAcrylicBackgroundOnLogon' 1
    Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' 'DisableLogonBackgroundImage' 0
}

Write-Host "`n  Done. Log: $log" -ForegroundColor White
Write-Host '  Reboot when convenient: GPU scheduling and Linux app support finish after it.' -ForegroundColor Gray
Write-Host '  Undo most of this: sudo .\admin-undo.ps1   (or use the restore point)' -ForegroundColor Gray
