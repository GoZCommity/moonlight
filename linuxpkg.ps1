# Linux package layer for Windows: .deb .rpm .pkg.tar.zst .AppImage .apk .snap .flatpakref
# Dot-sourced by profile.ps1 (terminal commands) and by pkg-open.ps1 (double-click handler).
# - Shows what the package is (reads control / .PKGINFO / filename)
# - Finds and installs the Windows build of the same app (winget)
# - Unpacks it with Windows' own bsdtar (ar, rpm, zstd, xz all built in)
# - Runs / installs it in Linux for real when WSL is present (Arch or Debian/Ubuntu distro)

$script:PkgExt = '\.(deb|rpm|apk|appimage|snap|flatpak|flatpakref)$|\.pkg\.tar\.(zst|xz|gz)$'
$script:WGx = @('--accept-source-agreements', '--disable-interactivity')
$script:WGIx = @('--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity')

function Test-LinuxPackage([string]$Path) { $Path -match $script:PkgExt }

function Get-WslDistro {
    $k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss'
    if (-not (Test-Path $k)) { return $null }
    $def = (Get-ItemProperty $k -ErrorAction SilentlyContinue).DefaultDistribution
    $all = Get-ChildItem $k -ErrorAction SilentlyContinue
    $d = $all | Where-Object { $_.PSChildName -eq $def } | Select-Object -First 1
    if (-not $d) { $d = $all | Select-Object -First 1 }
    if ($d) { $d.GetValue('DistributionName') }
}

function ConvertTo-WslPath([string]$Path) {
    $full = (Resolve-Path -LiteralPath $Path).ProviderPath
    '/mnt/' + $full.Substring(0, 1).ToLower() + ($full.Substring(2) -replace '\\', '/')
}

function Get-PkgInfo([string]$Path) {
    $f = Get-Item -LiteralPath $Path
    $name = $f.Name
    $info = [ordered]@{ Name = ''; Version = ''; Arch = ''; Kind = ''; Description = ''; Homepage = ''; Size = ('{0:N1} MB' -f ($f.Length / 1MB)) }
    $tmp = Join-Path $env:TEMP ('pkg-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory $tmp -Force | Out-Null
    try {
        switch -Regex ($name) {
            '\.deb$' {
                $info.Kind = 'Debian / Ubuntu package (.deb)'
                tar.exe -xf $f.FullName -C $tmp 2>$null
                $ctl = Get-ChildItem $tmp -Filter 'control.tar*' | Select-Object -First 1
                if ($ctl) {
                    tar.exe -xf $ctl.FullName -C $tmp 2>$null
                    $c = Get-Content (Join-Path $tmp 'control') -ErrorAction SilentlyContinue
                    foreach ($l in $c) {
                        if ($l -match '^Package:\s*(.+)') { $info.Name = $Matches[1] }
                        elseif ($l -match '^Version:\s*(.+)') { $info.Version = $Matches[1] }
                        elseif ($l -match '^Architecture:\s*(.+)') { $info.Arch = $Matches[1] }
                        elseif ($l -match '^Description:\s*(.+)') { $info.Description = $Matches[1] }
                        elseif ($l -match '^Homepage:\s*(.+)') { $info.Homepage = $Matches[1] }
                    }
                }
            }
            '\.pkg\.tar\.(zst|xz|gz)$' {
                $info.Kind = 'Arch Linux package (.pkg.tar)'
                tar.exe -xf $f.FullName -C $tmp .PKGINFO 2>$null
                foreach ($l in (Get-Content (Join-Path $tmp '.PKGINFO') -ErrorAction SilentlyContinue)) {
                    if ($l -match '^pkgname = (.+)') { $info.Name = $Matches[1] }
                    elseif ($l -match '^pkgver = (.+)') { $info.Version = $Matches[1] }
                    elseif ($l -match '^arch = (.+)') { $info.Arch = $Matches[1] }
                    elseif ($l -match '^pkgdesc = (.+)') { $info.Description = $Matches[1] }
                    elseif ($l -match '^url = (.+)') { $info.Homepage = $Matches[1] }
                }
            }
            '\.rpm$' {
                $info.Kind = 'Fedora / openSUSE package (.rpm)'
                if ($name -match '^(.+?)-(\d[^-]*)-([^-]+)\.([^.]+)\.rpm$') { $info.Name = $Matches[1]; $info.Version = "$($Matches[2])-$($Matches[3])"; $info.Arch = $Matches[4] }
            }
            '\.flatpakref$' {
                $info.Kind = 'Flatpak reference (.flatpakref)'
                foreach ($l in (Get-Content $f.FullName)) {
                    if ($l -match '^Name=(.+)') { $info.Name = $Matches[1] }
                    elseif ($l -match '^Title=(.+)') { $info.Description = $Matches[1] }
                    elseif ($l -match '^Homepage=(.+)') { $info.Homepage = $Matches[1] }
                }
            }
            '\.appimage$' { $info.Kind = 'AppImage (portable Linux app)' }
            '\.apk$' { $info.Kind = 'Android app (.apk)' }
            '\.snap$' { $info.Kind = 'Snap package (.snap)' }
            '\.flatpak$' { $info.Kind = 'Flatpak bundle (.flatpak)' }
        }
    } finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
    if (-not $info.Name) {   # fall back to the file name: Obsidian-1.6.7-x86_64.AppImage -> Obsidian
        $base = $name -replace $script:PkgExt, ''
        $info.Name = ($base -split '[-_ ](?=v?\d)')[0]
        if ($base -match '[-_ ]v?(\d[\w.]*)') { $info.Version = $Matches[1] }
    }
    [pscustomobject]$info
}

function Get-AppSearchName([string]$Name) {
    # com.discordapp.Discord -> Discord ; google-chrome-stable -> google chrome ; lib/-bin/-git suffixes dropped
    $n = ($Name -split '\.')[-1]
    $n = $n -replace '(-stable|-bin|-git|-desktop|-appimage|_amd64|-x86_64|-linux)$', ''
    $n -replace '[-_]', ' '
}

function Expand-LinuxPackage([string]$Path, [string]$Dest) {
    $f = Get-Item -LiteralPath $Path
    if (-not $Dest) { $Dest = Join-Path $f.DirectoryName (($f.Name -replace $script:PkgExt, '') + '-extracted') }
    New-Item -ItemType Directory -Force $Dest | Out-Null
    switch -Regex ($f.Name) {
        '\.deb$' {
            $tmp = Join-Path $env:TEMP ('deb-' + [guid]::NewGuid().ToString('N').Substring(0, 8)); New-Item -ItemType Directory $tmp | Out-Null
            tar.exe -xf $f.FullName -C $tmp
            $data = Get-ChildItem $tmp -Filter 'data.tar*' | Select-Object -First 1
            if ($data) { tar.exe -xf $data.FullName -C $Dest }
            Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
        }
        '\.(rpm|apk)$|\.pkg\.tar\.' { tar.exe -xf $f.FullName -C $Dest }
        default { Write-Host "  can't unpack $($f.Name) on Windows (it's a squashfs image) - run it with Linux support instead" -ForegroundColor DarkGray; return }
    }
    Write-Host "  unpacked to $Dest" -ForegroundColor White
    $Dest
}

function Find-WindowsBuild([string]$Name, [switch]$Install) {
    $q = Get-AppSearchName $Name
    Write-Host ":: looking for a Windows build of '$q'..." -ForegroundColor White
    winget search $q @script:WGx
    if ($LASTEXITCODE -ne 0) { winget search ($q -split ' ')[0] @script:WGx }
    if ($Install) {
        $id = Read-Host '  type an Id from the list to install it (enter to skip)'
        if ($id) { winget install --id $id -e @script:WGIx }
    }
}

function Invoke-InLinux([string]$Path) {
    $d = Get-WslDistro
    if (-not $d) {
        Write-Host '  Linux support is off (no WSL distro yet).' -ForegroundColor DarkGray
        Write-Host '  Turn it on once with:  sudo linux-apps   (one admin prompt + a reboot)' -ForegroundColor DarkGray
        return $false
    }
    $lp = ConvertTo-WslPath $Path
    switch -Regex ($Path) {
        '\.appimage$' { wsl.exe -d $d -- bash -lc "chmod +x '$lp'; '$lp' --appimage-extract-and-run" }
        '\.deb$' { wsl.exe -d $d -u root -- bash -lc "if command -v apt-get >/dev/null; then apt-get install -y '$lp'; elif command -v debtap >/dev/null; then debtap -q '$lp'; else echo 'this distro has no apt; install the Windows build or a Debian distro'; fi" }
        '\.rpm$' { wsl.exe -d $d -u root -- bash -lc "if command -v dnf >/dev/null; then dnf install -y '$lp'; elif command -v zypper >/dev/null; then zypper install -y '$lp'; else echo 'this distro has no dnf/zypper'; fi" }
        '\.pkg\.tar\.' { wsl.exe -d $d -u root -- bash -lc "pacman -U --noconfirm '$lp'" }
        '\.flatpak(ref)?$' { wsl.exe -d $d -- bash -lc "flatpak install -y --user '$lp'" }
        '\.snap$' { wsl.exe -d $d -u root -- bash -lc "snap install --dangerous '$lp'" }
        '\.apk$' { Write-Host '  Android apps need an Android device or emulator; try: adb install <file>' -ForegroundColor DarkGray }
    }
    $true
}

function Show-LinuxPackage([string]$Path) {
    $i = Get-PkgInfo $Path
    $w = 62; $line = [string][char]0x2500 * $w
    Write-Host ''
    Write-Host ('  ' + [char]0x256D + $line + [char]0x256E) -ForegroundColor DarkGray
    $rows = @(@('package', $i.Name), @('version', $i.Version), @('type', $i.Kind), @('arch', $i.Arch), @('size', $i.Size), @('about', $i.Description), @('home', $i.Homepage))
    foreach ($r in $rows) {
        if (-not $r[1]) { continue }
        $txt = ('{0,-9}{1}' -f $r[0], $r[1]); if ($txt.Length -gt $w - 2) { $txt = $txt.Substring(0, $w - 3) + [char]0x2026 }
        Write-Host ('  ' + [char]0x2502 + ' ') -ForegroundColor DarkGray -NoNewline
        Write-Host $txt.PadRight($w - 1) -ForegroundColor White -NoNewline
        Write-Host [char]0x2502 -ForegroundColor DarkGray
    }
    Write-Host ('  ' + [char]0x2570 + $line + [char]0x256F) -ForegroundColor DarkGray
    $i
}

function Open-LinuxPackage([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { Write-Host "no such file: $Path" -ForegroundColor Red; return }
    $i = Show-LinuxPackage $Path
    $linux = [bool](Get-WslDistro)
    while ($true) {
        Write-Host ''
        Write-Host '  [w] get the Windows version   [x] unpack here   ' -NoNewline -ForegroundColor Gray
        Write-Host ($(if ($linux) { '[l] run / install in Linux   ' } else { '[l] Linux support (off)   ' })) -NoNewline -ForegroundColor Gray
        Write-Host '[q] quit' -ForegroundColor Gray
        $k = [Console]::ReadKey($true).KeyChar
        switch ($k) {
            'w' { Find-WindowsBuild $i.Name -Install }
            'x' { $d = Expand-LinuxPackage $Path; if ($d) { Start-Process explorer.exe $d } }
            'l' { [void](Invoke-InLinux $Path) }
            { $_ -in 'q', [char]27 } { return }
        }
    }
}

# ---------- package managers from other distros, mapped onto winget / the handler ----------
function Invoke-Distro-PM([string]$Tool, [object[]]$Argv) {
    $verb = $Argv | Where-Object { $_ -notmatch '^-' } | Select-Object -First 1
    $rest = @($Argv | Where-Object { $_ -notmatch '^-' } | Select-Object -Skip 1)
    $files = @($rest | Where-Object { Test-LinuxPackage $_ })
    if ($files) { foreach ($f in $files) { Open-LinuxPackage $f }; return }
    switch -Regex ($verb) {
        '^(install|in|add|it)$' { foreach ($p in $rest) { Write-Host ":: $Tool install $p (winget)" -ForegroundColor White; winget install --id $p -e @script:WGIx 2>$null | Out-Host; if ($LASTEXITCODE -ne 0) { winget install $p @script:WGIx } } }
        '^(remove|purge|erase|rm|del|uninstall|autoremove)$' { foreach ($p in $rest) { winget uninstall $p @script:WGx } }
        '^(search|se|find)$' { winget search ($rest -join ' ') @script:WGx }
        '^(show|info|if)$' { foreach ($p in $rest) { winget show $p @script:WGx } }
        '^(update|refresh|ref|makecache|check-update)$' { Write-Host ':: refreshing sources' -ForegroundColor White; winget source update @script:WGx | Out-Null; winget upgrade @script:WGx }
        '^(upgrade|full-upgrade|dist-upgrade|dup|up|distro-sync)$' { if ($rest) { foreach ($p in $rest) { winget upgrade $p @script:WGIx } } else { winget upgrade --all --include-unknown @script:WGIx } }
        '^(list|ls)$' { if ($Argv -match 'upgradable') { winget upgrade @script:WGx } else { winget list @script:WGx } }
        default { Write-Host "usage: $Tool install|remove|search|show|update|upgrade|list <pkg> | $Tool install ./file" -ForegroundColor DarkGray }
    }
}
function apt { Invoke-Distro-PM 'apt' $args }
function apt-get { Invoke-Distro-PM 'apt-get' $args }
function dnf { Invoke-Distro-PM 'dnf' $args }
function yum { Invoke-Distro-PM 'yum' $args }
function zypper { Invoke-Distro-PM 'zypper' $args }
function snap { Invoke-Distro-PM 'snap' $args }
function flatpak {
    if ($args[0] -eq 'run' -and $args[1]) { $n = Get-AppSearchName $args[1]; $app = Get-StartApps | Where-Object { $_.Name -match [regex]::Escape($n) } | Select-Object -First 1
        if ($app) { Start-Process "shell:AppsFolder\$($app.AppID)" } else { Write-Host "flatpak: '$n' isn't installed (flatpak install $($args[1]))" -ForegroundColor DarkGray }; return }
    $a = @($args | ForEach-Object { if ($_ -match '^\w+(\.\w+){2,}$') { Get-AppSearchName $_ } else { $_ } } | Where-Object { $_ -notin 'flathub', '--user', '--system', '-y' })
    Invoke-Distro-PM 'flatpak' $a
}
function dpkg {
    $f = $args | Where-Object { $_ -notmatch '^-' }
    switch -Regex ($args[0]) {
        '^-(i|-install)$' { foreach ($x in $f) { Open-LinuxPackage $x } }
        '^-(c|-contents)$' { foreach ($x in $f) { $t = Join-Path $env:TEMP 'dpkgc'; New-Item -ItemType Directory -Force $t | Out-Null; tar.exe -xf $x -C $t; Get-ChildItem $t -Filter 'data.tar*' | ForEach-Object { tar.exe -tvf $_.FullName }; Remove-Item $t -Recurse -Force } }
        '^-(I|-info)$' { foreach ($x in $f) { [void](Show-LinuxPackage $x) } }
        '^-(x|-extract)$' { [void](Expand-LinuxPackage $f[0] $f[1]) }
        '^-(l|-list)$' { winget list @script:WGx }
        '^-(r|P|-remove|-purge)$' { foreach ($x in $f) { winget uninstall $x @script:WGx } }
        default { Write-Host 'dpkg -i <file.deb> | -I <file> | -c <file> | -x <file> <dir> | -l | -r <pkg>' -ForegroundColor DarkGray }
    }
}
function rpm {
    $f = $args | Where-Object { $_ -notmatch '^-' }
    switch -Regex ($args[0]) {
        '^-(i|U|F)\w*$' { foreach ($x in $f) { Open-LinuxPackage $x } }
        '^-qa$' { winget list @script:WGx }
        '^-q\w*l\w*p|^-qpl$' { foreach ($x in $f) { tar.exe -tvf $x } }
        '^-q\w*i\w*p|^-qip$' { foreach ($x in $f) { [void](Show-LinuxPackage $x) } }
        '^-e$' { foreach ($x in $f) { winget uninstall $x @script:WGx } }
        default { Write-Host 'rpm -i <file.rpm> | -qip <file> | -qlp <file> | -qa | -e <pkg>' -ForegroundColor DarkGray }
    }
}
function appimage { foreach ($x in $args) { Open-LinuxPackage $x } }
function linux-apps { Start-Process powershell -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -NoExit -File `"$PSScriptRoot\linux-apps.ps1`"" }
