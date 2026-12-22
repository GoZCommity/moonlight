# Moonlight revert: stops Moonlight, removes it, and puts Windows back to its normal look and behaviour.
# Your files, apps and settings that Moonlight did not change are never touched (desktop icons are moved back).
# Run:  powershell -ExecutionPolicy Bypass -File uninstall.ps1      (also: Moonlight Settings > Revert, the installer's
#       "Revert to Windows", and Windows Settings > Apps > Moonlight > Uninstall)
#   -NoAdmin   never ask for the Windows "Yes" prompt. (It is only needed if an older Moonlight made admin changes.)
#   -KeepApps  keep the Linux command-line tools installed
#   -Quiet     no pause at the end
# Kept on purpose: Python, PowerShell 7, 7-Zip, Git, the Nerd Font and long file paths (normal apps / harmless).
# Apps removed by Moonlight Setup's debloat are not reinstalled: get any of them back from the Microsoft Store.
param([switch]$NoAdmin, [switch]$KeepApps, [switch]$Quiet)
$ErrorActionPreference = 'Continue'
$P = $PSScriptRoot
$D = Join-Path $env:LOCALAPPDATA 'Moonlight'
$cfg = Join-Path $HOME '.config'
$cls = 'HKCU:\Software\Classes'
$adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
$log = Join-Path $env:TEMP 'moonlight-uninstall.log'
"Moonlight uninstall $(Get-Date)" | Set-Content $log
function Ok($m) { Write-Host "  [ok] $m" -ForegroundColor White; "[ok] $m" | Add-Content $log }
function Reg($path, $name, $value, $type = 'DWord') { if (-not (Test-Path $path)) { New-Item $path -Force | Out-Null }; Set-ItemProperty $path $name $value -Type $type }
function Unset($path, $name) { foreach ($n in @($name)) { Remove-ItemProperty -Path $path -Name $n -ErrorAction SilentlyContinue } }
function Gone($path) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue } }
function Step($name, [scriptblock]$do) { try { & $do; Ok $name } catch { Write-Host "  [!!] $name : $($_.Exception.Message)" -ForegroundColor Yellow; "[!!] $name : $_" | Add-Content $log } }
Add-Type -Namespace ML -Name U -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfoW(uint a, uint b, IntPtr c, uint f);
[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")] public static extern bool SpiStr(uint a, uint b, string c, uint f);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, string l, uint f, uint t, out IntPtr r);
[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, int f, IntPtr a, IntPtr b);
'@ -ErrorAction SilentlyContinue
function Broadcast($area) { $r = [IntPtr]::Zero; [void][ML.U]::SendMessageTimeoutW([IntPtr]0xffff, 0x1A, [IntPtr]::Zero, $area, 2, 2000, [ref]$r) }
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
$py = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python313\python.exe'
Write-Host "`n  Reverting to normal Windows`n" -ForegroundColor White

# ---------------------------------------------------------------- 1. stop everything
Step 'stopped Moonlight, tiling, hotkeys, bar and launcher' {
    New-Item -ItemType Directory -Force $D | Out-Null; New-Item (Join-Path $D 'tiling-off') -Force | Out-Null   # keep-alive must not restart tiling
    Remove-Item "$([Environment]::GetFolderPath('Startup'))\hypr-desktop.lnk" -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Moonlight' -ErrorAction SilentlyContinue
    # the shell first, politely: it gives the taskbar, tray icons and window shapes back itself
    foreach ($sh in (Join-Path $P 'bin\moonlight-shell.exe'), (Join-Path $env:LOCALAPPDATA 'Programs\Moonlight\bin\moonlight-shell.exe')) {
        if ((Test-Path $sh) -and (Get-Process moonlight-shell -ErrorAction SilentlyContinue)) { & $sh stop; Start-Sleep 2; break }
    }
    # Moonlight Ad Block / VPN off (DNS back to automatic) through its task, no prompt. Removing the task and
    # C:\Program Files\Moonlight Net needs admin: net-setup.ps1 -Remove
    if (schtasks /query /tn '\Moonlight\Net' 2>$null) {
        '{"adblock":false,"vpn":false,"country":"","apps":[]}' | Set-Content (Join-Path $D 'net.json'); schtasks /run /tn '\Moonlight\Net' | Out-Null; Start-Sleep 4
    }
    $kc = Join-Path $D 'bin\komorebic.exe'
    if (Test-Path $kc) { & $kc stop *> $null } elseif (Get-Command komorebic -ErrorAction SilentlyContinue) { komorebic stop --whkd --bar *> $null }
    Start-Sleep 1
    $names = 'moonlight-shell.exe', 'moonlight.exe', 'komorebi.exe', 'komorebi-bar.exe', 'whkd.exe', 'yasb.exe', 'AltSnap.exe', 'Flow.Launcher.exe'
    Get-CimInstance Win32_Process | Where-Object {
        $_.ProcessId -ne $PID -and ($_.Name -in $names -or
            ($_.Name -match '^pythonw?\.exe$' -and $_.CommandLine -like "*$P*") -or
            ($_.Name -eq 'msedgewebview2.exe' -and $_.CommandLine -like '*\Moonlight\webview*')) } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Sleep 1
}

# ---------------------------------------------------------------- 2. taskbar, Start, snapping
Step 'Windows taskbar back (always shown, centred, Task View, search)' {
    $sr = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3'
    $b = (Get-ItemProperty $sr).Settings; if ($b) { $b[8] = 2; Set-ItemProperty $sr Settings $b }
    Unset $adv 'TaskbarAl', 'TaskbarMn'; Reg $adv ShowTaskViewButton 1
    try { Set-ItemProperty $adv TaskbarDa 1 -Type DWord -ErrorAction Stop } catch {}   # protected on some builds: Windows default is on anyway
    Unset 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search' 'SearchboxTaskbarMode', 'BingSearchEnabled', 'CortanaConsent'
    Unset 'HKCU:\Software\Microsoft\Windows\CurrentVersion\SearchSettings' 'IsDynamicSearchBoxEnabled'
}
Step 'Start menu recommendations and recent items back' { Unset $adv 'Start_IrisRecommendations', 'Start_TrackProgs', 'Start_TrackDocs', 'Start_Layout' }
Step 'Windows snapping, Snap Layouts and Aero Shake back' {
    Unset $adv 'EnableSnapAssistFlyout', 'EnableSnapBar', 'SnapAssist', 'SnapFill', 'JointResize', 'DisallowShaking'
    Set-ItemProperty 'HKCU:\Control Panel\Desktop' 'WindowArrangementActive' '1'
    [void][ML.U]::SystemParametersInfoW(0x0083, 1, [IntPtr]::Zero, 3)          # SPI_SETWINARRANGING on
    [void][ML.U]::SystemParametersInfoW(0x2001, 0, [IntPtr]200000, 3)         # focus-steal protection back (komorebi set it to 0)
    Set-ItemProperty 'HKCU:\Control Panel\Desktop' 'MenuShowDelay' '400'
    Set-ItemProperty 'HKCU:\Control Panel\Desktop\WindowMetrics' 'MinAnimate' '1'
}

# ---------------------------------------------------------------- 3. look: colours, wallpaper, cursor, sounds, lock screen
Step 'light theme, transparency and default accent colour' {
    $pers = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    Reg $pers AppsUseLightTheme 1; Reg $pers SystemUsesLightTheme 1; Reg $pers EnableTransparency 1
    Unset 'HKCU:\Software\Microsoft\Windows\DWM' 'AccentColor', 'ColorPrevalence'
    Unset 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent' 'AccentColorMenu'
}
Step 'default Windows wallpaper' {
    $wp = "$env:SystemRoot\Web\Wallpaper\Windows\img0.jpg"
    $before = "$env:LOCALAPPDATA\Moonlight\wallpaper-before.txt"
    if (Test-Path $before) { $b = (Get-Content $before -Raw).Trim(); if ($b -and (Test-Path $b)) { $wp = $b } }
    Set-ItemProperty 'HKCU:\Control Panel\Desktop' WallpaperStyle '10'; Set-ItemProperty 'HKCU:\Control Panel\Desktop' TileWallpaper '0'
    [void][ML.U]::SpiStr(20, 0, $wp, 3)
}
Step 'default mouse cursor' {
    $key = 'HKCU:\Control Panel\Cursors'
    foreach ($r in 'Arrow', 'Help', 'AppStarting', 'Wait', 'Crosshair', 'precisionhair', 'IBeam', 'NWPen', 'No', 'SizeNS', 'SizeWE', 'SizeNWSE', 'SizeNESW', 'SizeAll', 'UpArrow', 'Hand', 'Pin', 'Person') { Set-ItemProperty $key $r '' }
    Set-ItemProperty $key '(default)' 'Windows Default'
    Get-Item "$key\Schemes" -ErrorAction SilentlyContinue | ForEach-Object { foreach ($n in $_.GetValueNames() | Where-Object { $_ -like 'Bibata*' }) { Unset "$key\Schemes" $n } }
    [void][ML.U]::SystemParametersInfoW(0x57, 0, [IntPtr]::Zero, 3)
    Get-ChildItem (Join-Path $HOME '.local\share\icons') -Directory -Filter 'Bibata-*' -ErrorAction SilentlyContinue | ForEach-Object { Gone $_.FullName }
}
Step 'Windows sound scheme' {
    if ((Test-Path $py) -and (Test-Path "$P\sounds.py")) { & $py -c "import sys; sys.path.insert(0, r'$P'); import sounds; sounds.apply_scheme('Windows')" }
    else { Set-ItemProperty 'HKCU:\AppEvents\Schemes' '(default)' '.Default' }
    Gone 'HKCU:\AppEvents\Schemes\Names\Moonlight'
    Get-ChildItem 'HKCU:\AppEvents\Schemes\Apps' -Recurse -ErrorAction SilentlyContinue | Where-Object PSChildName -eq 'Moonlight' | ForEach-Object { Gone $_.PSPath }
    Gone (Join-Path $HOME '.local\share\sounds\moonlight')
}
Step 'Windows Spotlight lock screen and default lock picture' {
    Unset 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager' 'RotatingLockScreenEnabled', 'RotatingLockScreenOverlayEnabled', 'SubscribedContent-338387Enabled'
    $img = "$env:SystemRoot\Web\Screen\img100.jpg"
    if (Test-Path $img) {
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        [void][Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
        [void][Windows.System.UserProfile.LockScreen, Windows.System.UserProfile, ContentType = WindowsRuntime]
        $ext = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
        $opT = ($ext | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
        $actT = ($ext | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' })[0]
        $t = $opT.MakeGenericMethod([Windows.Storage.StorageFile]).Invoke($null, @([Windows.Storage.StorageFile]::GetFileFromPathAsync($img))); [void]$t.Wait(-1)
        [void]$actT.Invoke($null, @([Windows.System.UserProfile.LockScreen]::SetImageFileAsync($t.Result))).Wait(-1)
    }
}
Step 'Windows notification pop-ups back' {
    $nset = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings'
    $bj = Join-Path $D 'banners.json'
    if (Test-Path $bj) { foreach ($app in (Get-Content $bj -Raw | ConvertFrom-Json)) { Unset "$nset\$app" 'ShowBanner' } }
    Get-ChildItem $nset -ErrorAction SilentlyContinue | Where-Object PSChildName -like '*ScreenSketch*' | ForEach-Object { Unset $_.PSPath 'Enabled' }
}

# ---------------------------------------------------------------- 4. Explorer, desktop, ads
Step 'File Explorer defaults (Home, normal rows, hidden extensions, recent files)' {
    $fx = Join-Path $P 'explorer-fast.ps1'; if (Test-Path $fx) { & $fx -Undo | Out-Null }
    Unset $adv 'LaunchTo', 'UseCompactMode', 'ShowRecent', 'ShowFrequent', 'HideFileExt'
    Reg $adv HideIcons 0
}
Step 'desktop icons moved back to the desktop' {
    $src = Join-Path $HOME 'Documents\Desktop Shortcuts'; $desk = [Environment]::GetFolderPath('Desktop')
    if (Test-Path $src) {
        Get-ChildItem $src -Force | Where-Object { -not (Test-Path (Join-Path $desk $_.Name)) } | Move-Item -Destination $desk -Force -ErrorAction SilentlyContinue
        if (-not (Get-ChildItem $src -Force | Where-Object Name -ne 'desktop.ini')) { Gone $src }
    }
}
Step 'Start suggestions, tips and ad ID back to Windows defaults' {
    $cdm = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'
    Unset $cdm 'SubscribedContent-338388Enabled', 'SubscribedContent-338389Enabled', 'SubscribedContent-353694Enabled', 'SubscribedContent-353696Enabled', 'SystemPaneSuggestionsEnabled', 'SilentInstalledAppsEnabled', 'SoftLandingEnabled'
    Unset 'HKCU:\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo' 'Enabled'
    Unset 'HKCU:\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement' 'ScoobeSystemSettingEnabled'
}
Step 'file types and right-click entries removed (.mlt, .deb .rpm .AppImage .apk ..., yazi/bash/nano/Linux path)' {
    if (Test-Path "$P\pkg-assoc.ps1") { & "$P\pkg-assoc.ps1" -Off | Out-Null }
    if (Test-Path "$P\mlt-assoc.ps1") { & "$P\mlt-assoc.ps1" -Off | Out-Null }
    if ((Get-ItemProperty "$cls\.sh" -ErrorAction SilentlyContinue).'(default)' -eq 'Moonlight.ShellScript') { Gone "$cls\.sh" }
    Gone "$cls\Moonlight.ShellScript"
    $hk = [Microsoft.Win32.Registry]::CurrentUser   # '*' is a literal key name: use .NET, not PowerShell paths
    foreach ($k in 'Directory\Background\shell\MoonlightYazi', 'Directory\shell\MoonlightYazi', 'Directory\Background\shell\MoonlightBash', '*\shell\MoonlightNano', '*\shell\MoonlightCopyPath', '*\shell\MoonlightPack', 'Directory\shell\MoonlightPack') {
        $hk.DeleteSubKeyTree("Software\Classes\$k", $false)
    }
    [ML.U]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
}

# ---------------------------------------------------------------- 5. terminal and shell
Step 'environment variables (KOMOREBI, XDG, EDITOR, ~/.local/bin on PATH)' {
    foreach ($n in 'KOMOREBI_CONFIG_HOME', 'XDG_CONFIG_HOME', 'XDG_DATA_HOME', 'XDG_CACHE_HOME', 'XDG_STATE_HOME', 'EDITOR', 'VISUAL', 'YAZI_FILE_ONE', 'YAZI_CONFIG_HOME') {
        [Environment]::SetEnvironmentVariable($n, $null, 'User')
    }
    $k = Get-Item 'HKCU:\Environment'; $up = $k.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
    $clean = ($up -split ';' | Where-Object { $_ -and $_ -notlike '*\.local\bin' -and $_ -notlike '*\Moonlight\bin' }) -join ';'
    if ($clean -ne $up) { Set-ItemProperty 'HKCU:\Environment' Path $clean -Type ExpandString }
    Broadcast 'Environment'
}
Step 'PowerShell profiles: Linux commands unhooked' {
    $docs = [Environment]::GetFolderPath('MyDocuments')
    foreach ($prof in "$docs\WindowsPowerShell\Microsoft.PowerShell_profile.ps1", "$docs\PowerShell\Microsoft.PowerShell_profile.ps1") {
        if (-not (Test-Path $prof)) { continue }
        $lines = Get-Content $prof | Where-Object { -not ($_ -match '^\s*\.\s+"(.+)\\profile\.ps1"\s*$' -and ((Test-Path (Join-Path $Matches[1] 'moonlightd.py')) -or (Test-Path (Join-Path $Matches[1] 'bin\moonlight-shell.exe')) -or $Matches[1] -like '*\Programs\Moonlight')) }
        if (($lines | Where-Object { $_.Trim() }).Count -eq 0) { Remove-Item $prof -Force } else { Set-Content $prof $lines -Encoding UTF8 }
    }
}
Step 'bash, vim and nano configs' {
    $bashrc = Join-Path $HOME '.bashrc'
    if ((Test-Path $bashrc) -and (Select-String -Path $bashrc -SimpleMatch 'monochrome Arch-ish bash' -Quiet)) {
        if (Test-Path "$bashrc.bak") { Move-Item "$bashrc.bak" $bashrc -Force } else { Remove-Item $bashrc -Force }
    }
    $bp = Join-Path $HOME '.bash_profile'
    if ((Test-Path $bp) -and (Get-Content $bp -Raw).Trim() -eq 'test -f ~/.bashrc && . ~/.bashrc') { Remove-Item $bp -Force }
    $vim = Join-Path $HOME '.vimrc'
    if ((Test-Path $vim) -and (Select-String -Path $vim -SimpleMatch 'silent! colorscheme quiet' -Quiet)) { Remove-Item $vim -Force }
    $nano = Join-Path $HOME '.nanorc'
    if ((Test-Path $nano) -and (Select-String -Path $nano -SimpleMatch 'set statuscolor bold,black,white' -Quiet)) { Remove-Item $nano -Force }
}
Step 'Windows Terminal: default colours, font, keys and profile' {
    $wt = Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminal_*\LocalState\settings.json" -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $wt) { return }
    $j = Get-Content $wt.FullName -Raw | ConvertFrom-Json
    $j.schemes = @($j.schemes | Where-Object { $_.name -ne 'Mono' })
    $wd = $j.profiles.defaults
    if ($wd) { foreach ($n in 'colorScheme', 'opacity', 'useAcrylic', 'padding', 'cursorShape', 'font') { $wd.PSObject.Properties.Remove($n) } }
    foreach ($n in 'theme', 'showTabsInTitlebar', 'copyOnSelect', 'confirmCloseAllTabs') { $j.PSObject.Properties.Remove($n) }
    $j.profiles.list = @($j.profiles.list | Where-Object { $_.guid -ne '{3b5a1c7e-9a7f-4b0e-8f2a-0a5c1e7d2b11}' })
    $j.defaultProfile = '{61c54bbd-c2c6-5271-96e7-009a87ff44bf}'   # Windows PowerShell
    if ($j.keybindings) { $j | Add-Member keybindings @($j.keybindings | Where-Object { $_ -and $_.keys -notin 'ctrl+c', 'ctrl+v', 'ctrl+shift+c', 'ctrl+shift+v' }) -Force }
    $acts = @($j.actions | Where-Object { $_ -and $_.keys -notin 'ctrl+c', 'ctrl+v' })
    $acts += [pscustomobject]@{ command = [pscustomobject]@{ action = 'copy'; singleLine = $false }; keys = 'ctrl+c' }
    $acts += [pscustomobject]@{ command = 'paste'; keys = 'ctrl+v' }
    $j | Add-Member actions $acts -Force
    [IO.File]::WriteAllText($wt.FullName, ($j | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
}

# ---------------------------------------------------------------- 6. Moonlight's own files and apps
Step 'Moonlight Start menu entry and helpers removed' {
    Gone "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Moonlight"
    Gone (Join-Path $env:LOCALAPPDATA 'Programs\Python\Python313\moonlight.exe')
    Gone (Join-Path $HOME '.local\opt\AltSnap')
}
if (-not $KeepApps) {
    Step 'Linux command-line tools uninstalled' {
        foreach ($id in 'Flow-Launcher.Flow-Launcher', 'eza-community.eza', 'Fastfetch-cli.Fastfetch', 'sharkdp.bat', 'ajeetdsouza.zoxide', 'okibcn.nano', 'aristocratos.btop4win',
                        'BurntSushi.ripgrep.MSVC', 'sharkdp.fd', 'junegunn.fzf', 'jqlang.jq', 'dbrgn.tealdeer', 'sxyazi.yazi') {
            winget list --id $id -e --accept-source-agreements *> $null
            if ($LASTEXITCODE -eq 0) { Write-Host "       removing $id" -ForegroundColor DarkGray; winget uninstall --id $id -e --silent --disable-interactivity --accept-source-agreements *> $null }
        }
        Gone "$env:APPDATA\FlowLauncher"; Gone "$env:LOCALAPPDATA\FlowLauncher"
    }
}
Step 'Moonlight configs and data removed (~/.config, %LOCALAPPDATA%\Moonlight, wallpapers)' {
    foreach ($n in 'komorebi', 'yasb', 'fastfetch', 'moonlight', 'yazi', 'pwsh', 'whkdrc') { Gone (Join-Path $cfg $n) }
    if ((Test-Path $cfg) -and -not (Get-ChildItem $cfg -Force)) { Gone $cfg }
    Gone (Join-Path $env:LOCALAPPDATA 'komorebi')
    $walls = Join-Path $HOME 'Pictures\Wallpapers'
    foreach ($n in 'dots', 'dunes', 'eclipse', 'horizon', 'lockscreen', 'moonlight', 'rings', 'slate') { Gone "$walls\$n.png"; Gone "$walls\.thumbs\$n.png" }
    if ((Test-Path "$walls\.thumbs") -and -not (Get-ChildItem "$walls\.thumbs" -Force)) { Gone "$walls\.thumbs" }
    if ((Test-Path $walls) -and -not (Get-ChildItem $walls -Force)) { Gone $walls }
    Gone (Join-Path $HOME 'Pictures\mono-rings.png')
    Gone $D
    Gone 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Moonlight'
}

# ---------------------------------------------------------------- 7. admin part (only if an older Moonlight made admin changes)
$adminWasUsed = (Test-Path "$env:ProgramData\Moonlight") -or (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP') -or
    (Test-Path "$env:ProgramFiles\komorebi\bin\komorebi.exe") -or (Test-Path "$env:ProgramFiles\YASB\yasb.exe")
if (-not $NoAdmin -and $adminWasUsed -and (Test-Path "$P\admin-undo.ps1")) {
    Write-Host "`n  Windows will ask for permission once (ad blocker DNS, power plan, privacy policies, komorebi/whkd/YASB)." -ForegroundColor Gray
    try {
        Start-Process powershell -Verb RunAs -Wait -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$P\admin-undo.ps1`""
        Ok 'admin changes undone (see admin-undo.log)'
    } catch { Write-Host '  [!!] admin part skipped (the prompt was declined). Run admin-undo.ps1 as admin later.' -ForegroundColor Yellow }
}

# ---------------------------------------------------------------- 8. restart Explorer so the taskbar and Start come back
Step 'Explorer restarted' {
    Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 2
    Reg $adv HideIcons 0   # Explorer writes its own copy back while it runs: set it while it is down
    Start-Sleep 1
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer }
}

# an installed copy deletes itself; the source folder (with the installer) is left alone
$inst = Join-Path $env:LOCALAPPDATA 'Programs\Moonlight'
if ($P -eq $inst) { Start-Process cmd -WindowStyle Hidden -ArgumentList "/c timeout /t 3 /nobreak >nul & rmdir /s /q `"$inst`"" }
Write-Host "`n  Moonlight is removed and Windows is back to normal. Your files were not touched." -ForegroundColor White
if ($adminWasUsed) { Write-Host '  Restart the PC to finish.' -ForegroundColor White }
Write-Host "  Log: $log`n" -ForegroundColor Gray
