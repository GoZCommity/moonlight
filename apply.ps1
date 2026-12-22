# Applies the Moonlight desktop for the current user. No admin needed, nothing asks "Yes".
#   apply.ps1               full setup (first install / repair)
#   apply.ps1 -UpdateOnly   after an update: only what a new version needs (your configs are kept)
param([switch]$UpdateOnly)
$ErrorActionPreference = 'Continue'
$P = Split-Path -Parent $MyInvocation.MyCommand.Path
$D = Join-Path $env:LOCALAPPDATA 'Moonlight'
$bin = Join-Path $D 'bin'
$utf8 = New-Object Text.UTF8Encoding $false
function Ok($m) { Write-Host "[ok] $m" -ForegroundColor Green }
function Warn($m) { Write-Host "[!!] $m" -ForegroundColor Yellow }
function Reg($path, $name, $value, $type = 'DWord') {
    if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
    Set-ItemProperty -Path $path -Name $name -Value $value -Type $type
}
function Try-Step($name, [scriptblock]$do) { try { & $do; Ok $name } catch { Warn "$name : $($_.Exception.Message)" } }
New-Item -ItemType Directory -Force $D | Out-Null
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
$cfg = "$env:USERPROFILE\.config"; $komo = "$cfg\komorebi"
$wg = '--accept-package-agreements', '--accept-source-agreements', '--silent', '--disable-interactivity', '--scope', 'user', '-e'

# ---------- always (install and update) ----------
Try-Step 'configs' {
    New-Item -ItemType Directory -Force $komo | Out-Null
    [Environment]::SetEnvironmentVariable('KOMOREBI_CONFIG_HOME', $komo, 'User'); $env:KOMOREBI_CONFIG_HOME = $komo
    if (-not (Test-Path "$komo\komorebi.json")) { Copy-Item "$P\komorebi.json" "$komo\komorebi.json" -Force }
    if (-not (Test-Path "$cfg\whkdrc") -or -not (Select-String -Path "$cfg\whkdrc" -SimpleMatch 'moonlight' -Quiet)) {
        if (Test-Path "$cfg\whkdrc") { Copy-Item "$cfg\whkdrc" "$cfg\whkdrc.old" -Force }   # an old whkd-era file: keep a copy
        Copy-Item "$P\whkdrc" "$cfg\whkdrc" -Force
    }
    # 2.1: Super+A opens the notification center (only if the user hasn't put something else on Super+A)
    $wk = Get-Content "$cfg\whkdrc" -Raw
    if ($wk -notmatch 'moonlight notifications' -and $wk -notmatch '(?m)^\s*win\s*\+\s*a\s*:') {
        Add-Content "$cfg\whkdrc" "`r`nwin + a : moonlight notifications"
    }
    # 2.2: Super+Q closes the window under the mouse (the old default closed the focused one)
    $wk = Get-Content "$cfg\whkdrc" -Raw
    if ($wk -match '(?m)^\s*win\s*\+\s*q\s*:\s*komorebic close\s*$') {
        Set-Content "$cfg\whkdrc" ($wk -replace '(?m)^(\s*win\s*\+\s*q\s*:\s*)komorebic close\s*$', '${1}moonlight close') -NoNewline
    }
    # 2.2: Super+W opens the default browser itself (the old default opened a search page in it)
    $wk = Get-Content "$cfg\whkdrc" -Raw
    if ($wk -match '(?m)^\s*win\s*\+\s*w\s*:\s*start "" "https://duckduckgo\.com"\s*$') {
        $wk = $wk -replace '(?m)^(\s*win\s*\+\s*w\s*:\s*)start "" "https://duckduckgo\.com"\s*$', '${1}moonlight browser'; Set-Content "$cfg\whkdrc" $wk -NoNewline
    }
    # 2.4: Super+E opens Arke (falls back to File Explorer), File Explorer moves to Super+Alt+E
    $wk = Get-Content "$cfg\whkdrc" -Raw
    if ($wk -match '(?m)^\s*win\s*\+\s*e\s*:\s*start "" explorer\s*$' -and $wk -notmatch '(?m)^\s*win\s*\+\s*alt\s*\+\s*e\s*:') {
        $wk = $wk -replace '(?m)^(\s*win\s*\+\s*e\s*:\s*)start "" explorer[ \t]*(\r?)$', ('${1}moonlight files$2' + "`n" + 'win + alt + e : start "" explorer$2'); Set-Content "$cfg\whkdrc" $wk -NoNewline
    }
    # 2.5: the new extras' keys, each only if that key combination is still free
    $wk = Get-Content "$cfg\whkdrc" -Raw; $add = @()
    foreach ($l in (Get-Content "$P\whkdrc" | Select-String -Pattern '^win \+' | ForEach-Object Line)) {
        if ($l -match '(scratchpad|komorebic pin|opacity|toggle-gaps|toggle-split|komorebic center|equalize|show-desktop|close-workspace|workspace-rel|pick-color|nightshift|caffeine|next-wallpaper|ask clip|moonlight lock)' -and $l -match '^(.+?)\s:\s') {
            $combo = [regex]::Escape($Matches[1].Trim()) -replace '\\ ', '\s*'
            if ($wk -notmatch "(?m)^\s*$combo\s*:") { $add += $l }
        }
    }
    if ($add.Count) { Add-Content "$cfg\whkdrc" ("`r`n# ---- Moonlight 2.5 extras ----`r`n" + ($add -join "`r`n")) }
    # 2.6: Super+V clipboard, Super+Tab workspace overview
    if (Test-Path "$P\migrate-26.ps1") { & "$P\migrate-26.ps1" -File "$cfg\whkdrc" | Out-Null }
    # 2.2: Super+Shift+W opens the wallpaper finder (unless that key is taken)
    if ($wk -notmatch 'moonlight wallpapers' -and $wk -notmatch '(?m)^\s*win\s*\+\s*shift\s*\+\s*w\s*:') { Add-Content "$cfg\whkdrc" "`r`nwin + shift + w : moonlight wallpapers" }
    # komorebi.json from older Moonlight versions: the bar now lives in a work-area offset, YASB/Flow rules are gone
    $j = Get-Content "$komo\komorebi.json" -Raw | ConvertFrom-Json
    $changed = $false
    if (-not $j.global_work_area_offset) { $j | Add-Member global_work_area_offset ([pscustomobject]@{ left = 0; top = 40; right = 0; bottom = 40 }) -Force; $changed = $true }
    if ($j.animation -and $j.animation.enabled) { $j.animation.enabled = $false; $changed = $true }   # smoother: windows jump straight to their tile
    if (-not $j.window_handling_behaviour) { $j | Add-Member window_handling_behaviour 'Async' -Force; $changed = $true }
    if (-not $j.border_implementation) { $j | Add-Member border_implementation 'Windows' -Force; $changed = $true }
    $ign = @($j.ignore_rules | Where-Object { $_.id -ne 'Flow.Launcher.exe' })
    if (-not ($ign | Where-Object { $_.id -eq 'moonlight-shell.exe' })) { $ign += [pscustomobject]@{ kind = 'Exe'; id = 'moonlight-shell.exe'; matching_strategy = 'Equals' } }
    if (-not ($ign | Where-Object { $_.id -eq 'Moonlight ' })) { $ign += [pscustomobject]@{ kind = 'Title'; id = 'Moonlight '; matching_strategy = 'StartsWith' } }
    if ($ign.Count -ne @($j.ignore_rules).Count) { $j.ignore_rules = $ign; $changed = $true }
    if ($changed) { [IO.File]::WriteAllText("$komo\komorebi.json", ($j | ConvertTo-Json -Depth 20), $utf8) }
}
Try-Step 'komorebi on PATH, autostart' {
    $k = Get-Item 'HKCU:\Environment'; $up = [string]$k.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
    if (($up -split ';') -notcontains $bin) { Set-ItemProperty 'HKCU:\Environment' Path (($up.TrimEnd(';') + ";$bin").TrimStart(';')) -Type ExpandString }
    $env:Path += ";$bin"
    if (-not (Test-Path "$komo\applications.json") -and (Test-Path "$bin\komorebic.exe")) { & "$bin\komorebic.exe" fetch-asc *> $null }
    # the shell starts at sign-in straight from the Run key (no script, no console flash)
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' 'Moonlight' "`"$P\bin\moonlight-shell.exe`"" 'String'
    Remove-Item "$([Environment]::GetFolderPath('Startup'))\hypr-desktop.lnk" -Force -ErrorAction SilentlyContinue
}
if (-not (Test-Path "$P\bin\moonlight-shell.exe")) { Try-Step 'shell built' { & "$P\shell\build.ps1" -Quiet } }
Try-Step 'faster File Explorer (no folder sniffing, no Home/Gallery, opens on This PC)' { & "$P\explorer-fast.ps1" | Out-Null }
Try-Step 'Arke in the Moonlight look (Super+E)' { & "$P\arke-theme.ps1" | Out-Null }
if ($UpdateOnly) { Ok 'update applied'; return }

# ---------- 1. apps Moonlight needs (user scope, no UAC) ----------
Try-Step 'Python (for Moonlight Settings)' {
    $pyw = "$env:LOCALAPPDATA\Programs\Python\Python313\pythonw.exe"
    if (-not (Test-Path $pyw)) { winget install --id Python.Python.3.13 @wg | Out-Null }
}
$py = "$env:LOCALAPPDATA\Programs\Python\Python313\python.exe"

# ---------- 2. look: dark, monochrome accent ----------
Try-Step 'dark monochrome theme' {
    $pers = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    Reg $pers AppsUseLightTheme 0; Reg $pers SystemUsesLightTheme 0; Reg $pers EnableTransparency 0
    Reg 'HKCU:\Software\Microsoft\Windows\DWM' AccentColor 0xff1a1a1a; Reg 'HKCU:\Software\Microsoft\Windows\DWM' ColorPrevalence 0
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent' AccentColorMenu 0xff1a1a1a
    $adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
    Reg $adv TaskbarAl 0; Reg $adv ShowTaskViewButton 0; Reg $adv TaskbarMn 0; Reg $adv HideFileExt 0
    try { Reg $adv TaskbarDa 0 } catch {}
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search' SearchboxTaskbarMode 0
    Reg 'HKCU:\Control Panel\Desktop' MenuShowDelay '0' 'String'
    Reg 'HKCU:\Software\Microsoft\GameBar' AutoGameModeEnabled 1
    $sr = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3'
    $b = (Get-ItemProperty $sr -ErrorAction SilentlyContinue).Settings; if ($b) { $b[8] = 3; Set-ItemProperty $sr Settings $b }   # taskbar auto-hide (the shell hides it fully)
}

# ---------- 3. font, wallpaper, cursor, logo, sounds ----------
Try-Step 'Nerd Font (for the bar, launcher and terminal)' {
    $fontDir = "$env:LOCALAPPDATA\Microsoft\Windows\Fonts"; $regFonts = 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Fonts'
    New-Item -ItemType Directory -Force $fontDir | Out-Null; if (-not (Test-Path $regFonts)) { New-Item $regFonts -Force | Out-Null }
    foreach ($f in Get-ChildItem "$P\fonts\*.ttf" -ErrorAction SilentlyContinue) {
        $out = Join-Path $fontDir $f.Name
        if (-not (Test-Path $out)) { Copy-Item $f.FullName $out }
        Set-ItemProperty $regFonts "JetBrainsMono Nerd Font $($f.BaseName -replace '^JetBrainsMonoNerdFont-') (TrueType)" $out
    }
}
Try-Step 'wallpaper' {
    if (-not (Test-Path "$env:USERPROFILE\Pictures\Wallpapers\moonlight.png")) { & "$P\walls.ps1" | Out-Null }
    # Still on a stock Windows picture? Put the Moonlight one up (a picture of the user's own is left alone).
    $cur = (Get-ItemProperty 'HKCU:\Control Panel\Desktop').WallPaper
    if (-not $cur -or $cur -like "$env:SystemRoot\Web\*" -or $cur -like '*TranscodedWallpaper*') {
        $data = "$env:LOCALAPPDATA\Moonlight"; New-Item -ItemType Directory -Force $data | Out-Null
        if ($cur -and -not (Test-Path "$data\wallpaper-before.txt")) { Set-Content "$data\wallpaper-before.txt" $cur }
        $wp = "$env:USERPROFILE\Pictures\Wallpapers\moonlight.png"
        Set-ItemProperty 'HKCU:\Control Panel\Desktop' WallpaperStyle '10'; Set-ItemProperty 'HKCU:\Control Panel\Desktop' TileWallpaper '0'
        Add-Type 'using System.Runtime.InteropServices; public class MLWP{[DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int SystemParametersInfo(int a,int b,string c,int d);}' -ErrorAction SilentlyContinue
        [void][MLWP]::SystemParametersInfo(20, 0, $wp, 3)
    }
}
Try-Step 'cursor' { & "$P\cursor.ps1" -Theme Classic | Out-Null }
Try-Step 'logo' { if (-not (Test-Path "$P\brand\moonlight-file.ico")) { & "$P\logo.ps1" | Out-Null } }

# ---------- 4. desktop: no icons (moved to Documents\Desktop Shortcuts; Revert moves them back) ----------
Try-Step 'desktop cleared' {
    $dst = "$env:USERPROFILE\Documents\Desktop Shortcuts"; New-Item -ItemType Directory -Force $dst | Out-Null
    Get-ChildItem ([Environment]::GetFolderPath('Desktop')) -Force | Where-Object { $_.Name -ne 'desktop.ini' } | Move-Item -Destination $dst -Force -ErrorAction SilentlyContinue
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' HideIcons 1
}

# ---------- 5. terminal ----------
Try-Step 'Windows Terminal: monochrome' {
    $wt = Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminal_*\LocalState\settings.json" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($wt) {
        Copy-Item $wt.FullName "$($wt.FullName).bak" -Force
        $j = Get-Content $wt.FullName -Raw | ConvertFrom-Json
        $mono = [pscustomobject]@{ name = 'Mono'; background = '#0A0A0A'; foreground = '#D4D4D4'; cursorColor = '#FFFFFF'; selectionBackground = '#3A3A3A'
            black = '#0A0A0A'; red = '#BDBDBD'; green = '#C8C8C8'; yellow = '#D4D4D4'; blue = '#A8A8A8'; purple = '#B4B4B4'; cyan = '#C0C0C0'; white = '#D4D4D4'
            brightBlack = '#5A5A5A'; brightRed = '#E0E0E0'; brightGreen = '#E8E8E8'; brightYellow = '#F0F0F0'; brightBlue = '#D0D0D0'; brightPurple = '#DCDCDC'; brightCyan = '#E4E4E4'; brightWhite = '#FFFFFF' }
        $j.schemes = @($j.schemes | Where-Object { $_.name -ne 'Mono' }) + $mono
        if (-not $j.profiles.defaults) { $j.profiles | Add-Member defaults ([pscustomobject]@{}) -Force }
        $d = $j.profiles.defaults
        foreach ($kv in @{ colorScheme = 'Mono'; opacity = 96; useAcrylic = $false; padding = '10'; cursorShape = 'bar' }.GetEnumerator()) { $d | Add-Member $kv.Key $kv.Value -Force }
        $d | Add-Member font ([pscustomobject]@{ face = 'JetBrainsMono Nerd Font'; size = 11 }) -Force
        $j | Add-Member theme 'dark' -Force; $j | Add-Member showTabsInTitlebar $true -Force
        [IO.File]::WriteAllText($wt.FullName, ($j | ConvertTo-Json -Depth 20), $utf8)
    }
}
Try-Step 'Linux commands in PowerShell (sudo, ls, nano, pacman-style ...)' {
    try { Set-ExecutionPolicy -Scope CurrentUser RemoteSigned -Force -ErrorAction Stop } catch { }   # a stricter policy elsewhere wins: fine
    $prof = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'WindowsPowerShell\Microsoft.PowerShell_profile.ps1'
    New-Item -ItemType Directory -Force (Split-Path $prof) | Out-Null
    $line = ". `"$P\profile.ps1`""
    $old = if (Test-Path $prof) { Get-Content $prof -Raw } else { '' }
    if ($old -notmatch [regex]::Escape($line)) { [IO.File]::WriteAllText($prof, ($old.TrimEnd() + "`r`n$line`r`n").TrimStart(), $utf8) }
    foreach ($id in 'eza-community.eza', 'Fastfetch-cli.Fastfetch', 'sharkdp.bat', 'ajeetdsouza.zoxide') {
        winget list --id $id -e --accept-source-agreements *> $null
        if ($LASTEXITCODE -ne 0) { winget install --id $id @wg | Out-Null }
    }
    $ff = "$cfg\fastfetch"; New-Item -ItemType Directory -Force $ff | Out-Null
    Copy-Item "$P\fastfetch.jsonc" "$ff\config.jsonc" -Force; Copy-Item "$P\winarch.txt" "$ff\winarch.txt" -Force
    Copy-Item "$P\brand\moonlight.txt" "$ff\moonlight.txt" -Force
    $nanorc = "$env:USERPROFILE\.nanorc"
    if (-not (Test-Path $nanorc)) { [IO.File]::WriteAllText($nanorc, "set linenumbers`nset mouse`nset autoindent`nset tabsize 4`nset tabstospaces`nset softwrap`nset titlecolor bold,white,black`nset statuscolor bold,black,white`nset numbercolor brightblack`n", $utf8) }
}
Try-Step 'Linux tools (ripgrep, fd, fzf, nano, btop ...)' { & "$P\linux-setup.ps1" *> $null }

# ---------- 6. Moonlight extras: sounds, Linux package types, .mlt files, Explorer menu, settings app ----------
if (Test-Path $py) {
    Try-Step 'Moonlight Settings needs' { & $py -m pip install --user --quiet --disable-pip-version-check pywin32 pywebview winrt-runtime winrt-Windows.UI.Notifications.Management winrt-Windows.UI.Notifications winrt-Windows.Foundation winrt-Windows.Foundation.Collections winrt-Windows.ApplicationModel winrt-Windows.Storage.Streams *> $null }
    Try-Step 'sounds' { & $py "$P\sounds.py" | Out-Null }
    Try-Step 'Start menu entry + moon icon' { & $py "$P\aumid.py" | Out-Null; & $py "$P\make_exe.py" | Out-Null }
    Try-Step 'Explorer right-click entries' { & $py -c "import sys; sys.path.insert(0, r'$P'); import settings_more as m; m.set_explorer('ctx', True)" | Out-Null }
} else { Warn 'Python missing: Moonlight Settings will work after Python is installed' }
Try-Step 'Linux package types (.deb .rpm .AppImage .apk)' { & "$P\pkg-assoc.ps1" | Out-Null }
Try-Step '.mlt Moonlight files' { & "$P\mlt-assoc.ps1" | Out-Null }

# ---------- 7. Start, Explorer, privacy defaults; Windows snapping off (tiling owns windows) ----------
Try-Step 'Start menu, Explorer and privacy defaults' {
    $adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
    Reg $adv Start_IrisRecommendations 0; Reg $adv Start_TrackProgs 0; Reg $adv Start_TrackDocs 0; Reg $adv Start_Layout 1
    Reg $adv LaunchTo 1; Reg $adv UseCompactMode 1; Reg $adv ShowRecent 0; Reg $adv ShowFrequent 0
    $cdm = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'
    foreach ($n in 'SubscribedContent-338388Enabled', 'SubscribedContent-338389Enabled', 'SubscribedContent-353694Enabled', 'SubscribedContent-353696Enabled', 'SystemPaneSuggestionsEnabled', 'SilentInstalledAppsEnabled', 'SoftLandingEnabled') { Reg $cdm $n 0 }
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo' Enabled 0
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search' BingSearchEnabled 0
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search' CortanaConsent 0
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement' ScoobeSystemSettingEnabled 0
    & "$P\slim.ps1" | Out-Null
}

# ---------- 8. Explorer picks up the new look (taskbar auto-hide, desktop icons) ----------
Try-Step 'Explorer refreshed' {
    Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 2
    Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' HideIcons 1
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer }
    Start-Sleep 2
}
Ok 'Moonlight desktop applied'
