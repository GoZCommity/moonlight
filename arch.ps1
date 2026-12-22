# Arch / Linux commands for PowerShell. Dot-sourced by profile.ps1.
# pacman/yay/paru drive winget; the coreutils take their usual flags.

# PowerShell aliases win over functions, so clear the ones we replace.
foreach ($a in 'rm','rmdir','cp','mv','cat','echo','kill','ps','man','curl','wget','cd','history','diff','type') {
    if (Test-Path "alias:$a") { Remove-Item "alias:$a" -Force -ErrorAction SilentlyContinue }
}

$WG = @('--accept-source-agreements', '--disable-interactivity')
$WGI = @('--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity')
function Split-Flags($argv) {
    # "-rf" "-n" "5" file -> flags (letters), rest
    $flags = ''; $long = @(); $rest = @(); $done = $false
    foreach ($a in $argv) {
        $s = "$a"
        if (-not $done -and $s -eq '--') { $done = $true; continue }
        if (-not $done -and $s -match '^--[a-z]') { $long += $s; continue }
        if (-not $done -and $s -match '^-[A-Za-z]+$') { $flags += $s.Substring(1); continue }
        if (-not $done -and $s -match '^-\d+$') { $flags += 'n'; $rest = @($s.Substring(1)) + $rest; continue }
        $rest += $s
    }
    [pscustomobject]@{ Flags = $flags; Long = $long; Rest = $rest }
}
function Expand-Paths($items) {
    foreach ($i in $items) {
        $r = Resolve-Path -Path $i -ErrorAction SilentlyContinue
        if ($r) { $r | ForEach-Object { $_.ProviderPath } } else { $i }
    }
}

# ---------------- pacman ----------------
function pacman {
    $p = Split-Flags $args
    $op = $p.Flags; $pkgs = $p.Rest
    if (-not $op -or $op -match 'h' -or $p.Long -contains '--help') {
        @'
pacman (winget underneath)
  pacman -S <pkg...>     install            pacman -Syu          upgrade everything
  pacman -Sy             refresh sources    pacman -Syu <pkg>    upgrade, then install
  pacman -Ss <term>      search             pacman -Si <pkg>     package info
  pacman -R / -Rns <pkg> uninstall          pacman -Q            list installed
  pacman -Qs <term>      search installed   pacman -Qu           list upgradable
  pacman -Qi <pkg>       installed info     pacman -Sc           clear download cache
yay / paru work the same; plain `yay` = pacman -Syu
'@ | Write-Host
        return
    }
    $mode = $op.Substring(0, 1).ToUpper()
    switch ($mode) {
        'S' {
            if ($op -match 's') { winget search ($pkgs -join ' ') @WG; return }
            if ($op -match 'i') { foreach ($k in $pkgs) { winget show $k @WG }; return }
            if ($op -match 'c') { $c = "$env:TEMP\WinGet"; if (Test-Path $c) { Remove-Item $c -Recurse -Force -ErrorAction SilentlyContinue }; Write-Host ':: cache cleared'; return }
            if ($op -match 'y') { Write-Host ':: Synchronizing package databases...' -ForegroundColor White; winget source update @WG | Out-Null; Write-Host ' sources up to date' }
            if ($op -match 'u') { Write-Host ':: Starting full system upgrade...' -ForegroundColor White; winget upgrade --all --include-unknown @WGI }
            foreach ($k in $pkgs) {
                Write-Host ":: installing $k..." -ForegroundColor White
                winget install --id $k -e @WGI 2>$null | Out-Host
                if ($LASTEXITCODE -ne 0) { winget install $k @WGI }
            }
        }
        'R' {
            if (-not $pkgs) { Write-Host 'error: no targets specified (use -h for help)' -ForegroundColor Red; return }
            foreach ($k in $pkgs) {
                Write-Host ":: removing $k..." -ForegroundColor White
                winget uninstall --id $k -e @WG 2>$null | Out-Host
                if ($LASTEXITCODE -ne 0) { winget uninstall $k @WG }
            }
        }
        'Q' {
            if ($op -match 'u') { winget upgrade @WG; return }
            if ($op -match 'i') { foreach ($k in $pkgs) { winget list $k @WG; winget show $k @WG 2>$null }; return }
            if ($pkgs) { winget list ($pkgs -join ' ') @WG } else { winget list @WG }
        }
        'U' { foreach ($f in $pkgs) { if ((Get-Command Test-LinuxPackage -ErrorAction SilentlyContinue) -and (Test-LinuxPackage $f)) { Open-LinuxPackage $f } else { Start-Process -FilePath (Resolve-Path $f) -Wait } } }
        default { Write-Host "error: invalid option '-$op'" -ForegroundColor Red }
    }
}
function yay { if ($args.Count -eq 0) { pacman -Syu } else { pacman @args } }
function paru { if ($args.Count -eq 0) { pacman -Syu } else { pacman @args } }

# ---------------- files ----------------
function rm {
    $p = Split-Flags $args
    $rec = $p.Flags -match '[rR]'; $force = $p.Flags -match 'f'; $verbose = $p.Flags -match 'v'; $ask = $p.Flags -match 'i'
    if (-not $p.Rest) { if (-not $force) { Write-Host 'rm: missing operand' -ForegroundColor Red }; return }
    foreach ($t in $p.Rest) { foreach ($cand in @(Expand-Paths @($t))) {
        if ($cand -match '[*?]') { if (-not $force) { Write-Host "rm: cannot remove '$t': No such file or directory" -ForegroundColor Red }; continue }
        $full = if ([IO.Path]::IsPathRooted($cand)) { [IO.Path]::GetFullPath($cand) } else { [IO.Path]::GetFullPath((Join-Path (Get-Location).ProviderPath ($cand -replace '^~', $HOME))) }
        $root = [IO.Path]::GetPathRoot($full)
        if ($p.Long -notcontains '--no-preserve-root' -and ($full.TrimEnd('\') -eq $root.TrimEnd('\') -or $full.TrimEnd('\') -eq $HOME.TrimEnd('\') -or $full.TrimEnd('\') -eq $env:SystemRoot)) {
            Write-Host "rm: it is dangerous to operate recursively on '$t'" -ForegroundColor Red
            Write-Host 'rm: use --no-preserve-root to override this failsafe' -ForegroundColor Red; continue
        }
        if (-not (Test-Path -LiteralPath $full)) { if (-not $force) { Write-Host "rm: cannot remove '$t': No such file or directory" -ForegroundColor Red }; continue }
        $item = Get-Item -LiteralPath $full -Force
        if ($item.PSIsContainer -and -not $rec) { Write-Host "rm: cannot remove '$t': Is a directory" -ForegroundColor Red; continue }
        if ($ask) { $r = Read-Host "rm: remove '$t'?"; if ($r -notmatch '^y') { continue } }
        Remove-Item -LiteralPath $full -Recurse:$rec -Force -ErrorAction SilentlyContinue
        if ($verbose) { "removed '$(if ($t -match '[*?]') { Split-Path $full -Leaf } else { $t })'" }
    } }
}
function rmdir { foreach ($d in $args) { if ((Get-ChildItem -LiteralPath $d -Force | Measure-Object).Count -eq 0) { Remove-Item -LiteralPath $d } else { Write-Host "rmdir: failed to remove '$d': Directory not empty" -ForegroundColor Red } } }
function cp {
    $p = Split-Flags $args
    if ($p.Rest.Count -lt 2) { Write-Host 'cp: missing destination file operand' -ForegroundColor Red; return }
    $dst = $p.Rest[-1]; $src = Expand-Paths $p.Rest[0..($p.Rest.Count - 2)]
    foreach ($s in $src) {
        if ((Test-Path -LiteralPath $s -PathType Container) -and $p.Flags -notmatch '[rRa]') { Write-Host "cp: -r not specified; omitting directory '$s'" -ForegroundColor Red; continue }
        Copy-Item -LiteralPath $s -Destination $dst -Recurse:($p.Flags -match '[rRa]') -Force
        if ($p.Flags -match 'v') { "'$s' -> '$dst'" }
    }
}
function mv {
    $p = Split-Flags $args
    if ($p.Rest.Count -lt 2) { Write-Host 'mv: missing destination file operand' -ForegroundColor Red; return }
    $dst = $p.Rest[-1]
    foreach ($s in (Expand-Paths $p.Rest[0..($p.Rest.Count - 2)])) { Move-Item -LiteralPath $s -Destination $dst -Force; if ($p.Flags -match 'v') { "renamed '$s' -> '$dst'" } }
}
function mkdir { $p = Split-Flags $args; foreach ($d in $p.Rest) { New-Item -ItemType Directory -Force -Path $d | Out-Null; if ($p.Flags -match 'v') { "mkdir: created directory '$d'" } } }
function cat {
    $p = Split-Flags $args
    if (-not $p.Rest) { $input; return }
    $n = 0
    foreach ($f in (Expand-Paths $p.Rest)) {
        if (-not (Test-Path -LiteralPath $f)) { Write-Host "cat: ${f}: No such file or directory" -ForegroundColor Red; continue }
        Get-Content -LiteralPath $f | ForEach-Object { if ($p.Flags -match 'n') { $n++; '{0,6}  {1}' -f $n, $_ } else { $_ } }
    }
}
function echo {
    $p = @($args); $nl = $true; $esc = $false
    while ($p.Count -and "$($p[0])" -match '^-[neE]+$') { if ("$($p[0])" -match 'n') { $nl = $false }; if ("$($p[0])" -match 'e') { $esc = $true }; $p = @($p | Select-Object -Skip 1) }
    $s = ($p | ForEach-Object { "$_" }) -join ' '
    if ($esc) { $s = $s.Replace('\n', "`n").Replace('\t', "`t").Replace('\e', [string][char]27) }
    if ($nl) { $s } else { [Console]::Write($s) }
}
function head { $p = Split-Flags $args; $n = 10; $files = @(); for ($i = 0; $i -lt $p.Rest.Count; $i++) { if ($p.Flags -match 'n' -and $i -eq 0 -and $p.Rest[0] -match '^\d+$') { $n = [int]$p.Rest[0] } else { $files += $p.Rest[$i] } }
    if ($files) { foreach ($f in $files) { Get-Content -LiteralPath $f -TotalCount $n } } else { $input | Select-Object -First $n } }
function tail { $p = Split-Flags $args; $n = 10; $files = @(); for ($i = 0; $i -lt $p.Rest.Count; $i++) { if ($p.Flags -match 'n' -and $i -eq 0 -and $p.Rest[0] -match '^\d+$') { $n = [int]$p.Rest[0] } else { $files += $p.Rest[$i] } }
    if ($files) { foreach ($f in $files) { if ($p.Flags -match 'f') { Get-Content -LiteralPath $f -Tail $n -Wait } else { Get-Content -LiteralPath $f -Tail $n } } } else { $input | Select-Object -Last $n } }
function wc {
    $p = Split-Flags $args
    $text = if ($p.Rest) { ($p.Rest | ForEach-Object { Get-Content -LiteralPath $_ -Raw }) -join "`n" } else { ($input | Out-String) }
    $l = ($text -split "`n").Count - 1; $w = ($text -split '\s+' | Where-Object { $_ }).Count; $c = $text.Length
    if ($p.Flags -match 'l') { $l } elseif ($p.Flags -match 'w') { $w } elseif ($p.Flags -match 'c') { $c } else { '{0,7} {1,7} {2,7}' -f $l, $w, $c }
}
function grep {
    $p = Split-Flags $args
    if (-not $p.Rest) { Write-Host 'usage: grep [-inrvc] PATTERN [FILE...]'; return }
    $pat = $p.Rest[0]; $files = @($p.Rest | Select-Object -Skip 1)
    $o = @{ Pattern = $pat; CaseSensitive = ($p.Flags -notmatch 'i'); NotMatch = ($p.Flags -match 'v') }
    if ($p.Flags -match 'F') { $o.SimpleMatch = $true }
    $res = if ($files) {
        $targets = if ($p.Flags -match '[rR]') { Get-ChildItem -Path $files -Recurse -File -ErrorAction SilentlyContinue } else { Expand-Paths $files }
        Select-String -Path ($targets | ForEach-Object { if ($_ -is [IO.FileInfo]) { $_.FullName } else { $_ } }) @o
    } else { $input | Out-String -Stream | Select-String @o }
    if ($p.Flags -match 'c') { ($res | Measure-Object).Count; return }
    if ($p.Flags -match 'l') { $res | Select-Object -ExpandProperty Path -Unique; return }
    foreach ($m in $res) {
        $pre = if ($files -and ($p.Flags -match '[rR]' -or $files.Count -gt 1)) { "$([char]27)[90m$($m.Path):$([char]27)[0m" } else { '' }
        $num = if ($p.Flags -match 'n') { "$([char]27)[90m$($m.LineNumber):$([char]27)[0m" } else { '' }
        "$pre$num$($m.Line)"
    }
}
function find {
    $path = '.'; $name = '*'; $type = $null; $a = @($args)
    if ($a.Count -and "$($a[0])" -notmatch '^-') { $path = $a[0]; $a = @($a | Select-Object -Skip 1) }
    for ($i = 0; $i -lt $a.Count; $i++) {
        switch ("$($a[$i])") { '-name' { $name = $a[++$i] } '-iname' { $name = $a[++$i] } '-type' { $type = $a[++$i] } }
    }
    Get-ChildItem -Path $path -Recurse -Force -Filter $name -ErrorAction SilentlyContinue |
        Where-Object { -not $type -or ($type -eq 'd' -and $_.PSIsContainer) -or ($type -eq 'f' -and -not $_.PSIsContainer) } |
        ForEach-Object { Resolve-Path -Relative $_.FullName }
}
function du { $p = Split-Flags $args; $t = if ($p.Rest) { $p.Rest } else { @('.') }
    foreach ($d in $t) { $s = (Get-ChildItem -LiteralPath $d -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
        $h = if ($s -gt 1GB) { '{0:N1}G' -f ($s / 1GB) } elseif ($s -gt 1MB) { '{0:N1}M' -f ($s / 1MB) } elseif ($s -gt 1KB) { '{0:N0}K' -f ($s / 1KB) } else { "$s" }
        "$h`t$d" } }
function ln { $p = Split-Flags $args; if ($p.Rest.Count -lt 2) { Write-Host 'ln: missing file operand' -ForegroundColor Red; return }
    $target = (Resolve-Path $p.Rest[0]).ProviderPath; $link = $p.Rest[1]
    if ($p.Flags -match 's') {
        try { New-Item -ItemType SymbolicLink -Path $link -Target $target -ErrorAction Stop | Out-Null }
        catch { if (Test-Path $target -PathType Container) { New-Item -ItemType Junction -Path $link -Target $target | Out-Null } else { New-Item -ItemType HardLink -Path $link -Target $target | Out-Null } }
    } else { New-Item -ItemType HardLink -Path $link -Target $target | Out-Null } }
function chmod { Write-Host 'chmod: Windows uses ACLs, not mode bits; nothing to do (scripts run without +x)' -ForegroundColor DarkGray }
function chown { Write-Host 'chown: use the file Properties > Security tab or icacls on Windows' -ForegroundColor DarkGray }
function unzip { $p = Split-Flags $args; $dest = '.'; $f = $p.Rest[0]; if ($p.Flags -match 'd') { $dest = $p.Rest[1] }; Expand-Archive -LiteralPath $f -DestinationPath $dest -Force }
function zip { $p = Split-Flags $args; Compress-Archive -Path ($p.Rest | Select-Object -Skip 1) -DestinationPath $p.Rest[0] -Force }
function uniq { $input | Get-Unique }
function diff { if ($args.Count -eq 2) { Compare-Object (Get-Content $args[0]) (Get-Content $args[1]) | ForEach-Object { if ($_.SideIndicator -eq '<=') { "< $($_.InputObject)" } else { "> $($_.InputObject)" } } } }
function open { foreach ($f in $(if ($args) { $args } else { '.' })) { Invoke-Item $f } }
Set-Alias xdg-open open
function nautilus { explorer.exe $(if ($args) { $args[0] } else { '.' }) }
Set-Alias dolphin nautilus
Set-Alias thunar nautilus

# ---------------- navigation ----------------
$global:OLDPWD = $PWD.Path
function cd {
    $to = if ($args.Count -eq 0) { $HOME } elseif ($args[0] -eq '-') { $global:OLDPWD } else { "$($args[0])" -replace '^~', $HOME -replace '^/tmp(?=/|$)', $env:TEMP -replace '^/home(?=/|$)', (Split-Path $HOME) -replace '^/([a-zA-Z])(?=/|$)', '$1:\' }
    $prev = $PWD.Path; Set-Location -LiteralPath $to -ErrorAction Stop; $global:OLDPWD = $prev
    if ($args.Count -and $args[0] -eq '-') { $PWD.Path }
}
function .. { cd .. }
function ... { cd ..\.. }
function .... { cd ..\..\.. }

# ---------------- processes ----------------
function ps { if ($MyInvocation.PipelineLength -gt 1) { Get-Process; return }; Get-Process | Sort-Object CPU -Descending | Select-Object -First 40 Id, @{n='CPU(s)';e={[math]::Round($_.CPU,1)}}, @{n='MEM(MB)';e={[math]::Round($_.WorkingSet64/1MB)}}, ProcessName | Format-Table -AutoSize }
function kill { $p = Split-Flags $args; foreach ($id in $p.Rest) { Stop-Process -Id ([int]$id) -Force } }
function killall { foreach ($n in $args) { Get-Process -Name ($n -replace '\.exe$') -ErrorAction SilentlyContinue | Stop-Process -Force } }
Set-Alias pkill killall
function pgrep { Get-Process | Where-Object { $_.ProcessName -match $args[0] } | ForEach-Object { "$($_.Id) $($_.ProcessName)" } }
function btop {
    $b = Get-Command btop.exe, btop4win.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if (-not $b) { $b = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\aristocratos.btop4win*" -Recurse -Filter btop4win.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName }
    if ($b) { & $b @args } else { taskmgr }
}
function htop { btop @args }
Set-Alias top htop
function watch { $p = Split-Flags $args; $n = 2; $cmd = $p.Rest; if ($p.Flags -match 'n') { $n = [double]$cmd[0]; $cmd = $cmd | Select-Object -Skip 1 }
    $c = $cmd -join ' '; while ($true) { Clear-Host; "Every ${n}s: $c   $(Get-Date -Format 'ddd MMM d HH:mm:ss')`n"; Invoke-Expression $c | Out-Host; Start-Sleep $n } }

# ---------------- system ----------------
function uname {
    $p = Split-Flags $args; $os = Get-CimInstance Win32_OperatingSystem
    $k = 'WIN32_NT'; $h = $env:COMPUTERNAME.ToLower(); $r = $os.Version + '.' + $os.BuildNumber; $m = 'x86_64'
    if ($p.Flags -match 'a') { "$k $h $r #1 SMP $($os.LastBootUpTime) $m GNU/Windows" }
    elseif ($p.Flags -match 'r') { $r } elseif ($p.Flags -match 'n') { $h } elseif ($p.Flags -match 'm') { $m } else { $k }
}
function lsblk { Get-Disk | ForEach-Object { $d = $_; '{0,-10} {1,8} {2}' -f "disk$($d.Number)", ('{0:N0}G' -f ($d.Size / 1GB)), $d.FriendlyName
    Get-Partition -DiskNumber $d.Number -ErrorAction SilentlyContinue | ForEach-Object { '  ├─{0,-6} {1,8} {2}' -f "part$($_.PartitionNumber)", ('{0:N0}G' -f ($_.Size / 1GB)), $(if ($_.DriveLetter) { "$($_.DriveLetter):\" } else { '' }) } } }
function lscpu { $c = Get-CimInstance Win32_Processor; "Model name:     $($c.Name.Trim())"; "Architecture:   x86_64"; "Cores:          $($c.NumberOfCores)"; "Threads:        $($c.NumberOfLogicalProcessors)"; "Max MHz:        $($c.MaxClockSpeed)" }
function lsusb { Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USB*' } | Select-Object Status, FriendlyName | Format-Table -AutoSize }
function lspci { Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'PCI*' } | Select-Object Class, FriendlyName | Format-Table -AutoSize }
function ip { if (-not $args -or $args[0] -match '^a') { Get-NetIPAddress | Where-Object { $_.AddressState -eq 'Preferred' } | Format-Table InterfaceAlias, AddressFamily, IPAddress, PrefixLength -AutoSize } elseif ($args[0] -match '^r') { Get-NetRoute -AddressFamily IPv4 | Format-Table DestinationPrefix, NextHop, InterfaceAlias -AutoSize } elseif ($args[0] -match '^l') { Get-NetAdapter | Format-Table Name, Status, LinkSpeed, MacAddress -AutoSize } }
function ifconfig { ipconfig @args }
function systemctl {
    $p = Split-Flags $args; $verb = $p.Rest[0]; $svc = $p.Rest[1]
    switch ($verb) {
        'status' { if ($svc) { Get-Service $svc | Format-List Name, DisplayName, Status, StartType } else { Get-Service | Where-Object Status -eq 'Running' | Format-Table Name, DisplayName -AutoSize } }
        'list-units' { Get-Service | Format-Table Status, Name, DisplayName -AutoSize }
        { $_ -in 'start', 'stop', 'restart' } { $c = @{ start = 'Start-Service'; stop = 'Stop-Service'; restart = 'Restart-Service' }[$verb]; sudo "$c $svc" }
        'enable' { sudo "Set-Service $svc -StartupType Automatic" }
        'disable' { sudo "Set-Service $svc -StartupType Disabled" }
        'reboot' { Restart-Computer }
        { $_ -in 'poweroff', 'halt' } { Stop-Computer }
        'suspend' { Add-Type -AssemblyName System.Windows.Forms; [void][Windows.Forms.Application]::SetSuspendState('Suspend', $false, $false) }
        default { Write-Host 'usage: systemctl status|start|stop|restart|enable|disable <service> | reboot | poweroff | suspend' }
    }
}
function journalctl { $p = Split-Flags $args; $n = 50; if ($p.Flags -match 'n' -and $p.Rest) { $n = [int]$p.Rest[0] }
    $log = if ($p.Flags -match 'k') { 'System' } else { 'Application' }
    Get-WinEvent -LogName System, Application -MaxEvents $n -ErrorAction SilentlyContinue | Sort-Object TimeCreated | ForEach-Object { '{0:MMM dd HH:mm:ss} {1}: {2}' -f $_.TimeCreated, $_.ProviderName, (($_.Message -split "`n")[0]) } }
function reboot { Restart-Computer }
function poweroff { Stop-Computer }
function shutdown { if ($args -match '^-r$') { Restart-Computer } elseif ($args -match '^-c$') { shutdown.exe /a } elseif ($args -match 'now|^-h$|^-P$') { Stop-Computer } else { shutdown.exe @args } }
function su { Start-Process powershell -Verb RunAs -ArgumentList "-NoExit -Command Set-Location '$PWD'" }
function man { if (-not $args) { 'What manual page do you want?'; return }; $c = Get-Command $args[0] -ErrorAction SilentlyContinue
    if ($c -and $c.CommandType -eq 'Application') { & $args[0] --help 2>&1 | Out-Host } else { Get-Help $args[0] -Full | Out-Host -Paging } }
function history { Get-Content (Get-PSReadLineOption).HistorySavePath | Select-Object -Last 100 | ForEach-Object -Begin { $i = 0 } -Process { $i++; '{0,5}  {1}' -f $i, $_ } }
function env { Get-ChildItem env: | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" } }
Set-Alias printenv env
function unset { foreach ($v in $args) { Remove-Item "env:$v" -ErrorAction SilentlyContinue } }
function whereis { Get-Command $args[0] -All -ErrorAction SilentlyContinue | ForEach-Object { "$($args[0]): $($_.Source)" } }
function type { Get-Command $args[0] | ForEach-Object { if ($_.CommandType -eq 'Function') { "$($_.Name) is a function" } elseif ($_.CommandType -eq 'Alias') { "$($_.Name) is aliased to '$($_.Definition)'" } else { "$($_.Name) is $($_.Source)" } } }
function wget { $p = Split-Flags $args; foreach ($u in $p.Rest) { curl.exe -L -O $u } }
function curl { curl.exe @args }
function lsof { Get-NetTCPConnection -State Listen | Sort-Object LocalPort | ForEach-Object { '{0,-6} {1,-22} {2}' -f $_.LocalPort, $_.LocalAddress, (Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).ProcessName } }
function vim { if (Get-Command vim.exe -ErrorAction SilentlyContinue) { vim.exe @args } else { nano @args } }
Set-Alias vi vim
function touch { foreach ($f in $args) { if (Test-Path -LiteralPath $f) { (Get-Item -LiteralPath $f).LastWriteTime = Get-Date } else { New-Item -ItemType File -Path $f -Force | Out-Null } } }
