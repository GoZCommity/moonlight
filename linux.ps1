# Straight-Linux layer: real GNU tools from Git for Windows, bash-isms, Hyprland-style CLI.
# Dot-sourced by profile.ps1 after arch.ps1.

# ---------------- real GNU binaries ----------------
$GNU = 'C:\Program Files\Git\usr\bin'
if (Test-Path $GNU) {
    # aliases that would shadow these
    foreach ($a in 'tee', 'diff', 'sleep', 'cat', 'sc') { if (Test-Path "alias:$a") { Remove-Item "alias:$a" -Force -ErrorAction SilentlyContinue } }
    $gnuTools = @(
        # text
        'cat', 'grep', 'sed', 'awk', 'gawk', 'cut', 'tr', 'head', 'tail', 'wc', 'uniq', 'nl', 'tac', 'rev', 'fold', 'fmt', 'pr',
        'paste', 'join', 'comm', 'column', 'expand', 'unexpand', 'split', 'csplit', 'shuf', 'tsort', 'ptx', 'iconv',
        'echo', 'diff', 'diff3', 'sdiff', 'cmp', 'patch', 'less', 'xargs', 'tee', 'printf', 'seq', 'yes', 'expr', 'factor', 'numfmt',
        # hashes / encodings
        'md5sum', 'sha1sum', 'sha224sum', 'sha256sum', 'sha384sum', 'sha512sum', 'b2sum', 'cksum', 'sum', 'base64', 'base32', 'basenc',
        'od', 'xxd', 'dos2unix', 'unix2dos', 'file',
        # files / paths
        'find', 'du', 'stat', 'realpath', 'readlink', 'basename', 'dirname', 'mktemp', 'truncate', 'shred', 'dd', 'install', 'unlink',
        'gzip', 'gunzip', 'zcat', 'bzip2', 'bunzip2', 'bzcat',
        # system / misc
        'date', 'nproc', 'id', 'groups', 'who', 'users', 'logname', 'tty', 'hostid', 'timeout', 'nohup', 'test', 'true', 'false',
        'getconf', 'locale', 'tput', 'stty', 'dircolors',
        # editors, langs, crypto, git
        'vim', 'vimdiff', 'view', 'perl', 'gpg', 'openssl', 'tig', 'ssh-keygen'
    )
    # GNU tools can find each other (xargs echo, etc.); appended so Windows commands keep priority
    if ($env:Path -notlike "*$GNU*") { $env:Path = "$env:Path;$GNU" }
    $have = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($x in [IO.Directory]::EnumerateFiles($GNU, '*.exe')) { [void]$have.Add([IO.Path]::GetFileName($x)) }   # one folder read, not 100 Test-Paths
    foreach ($t in $gnuTools) {
        $exe = Join-Path $GNU "$t.exe"
        if (-not $have.Contains("$t.exe")) { continue }
        Remove-Item "function:$t" -ErrorAction SilentlyContinue
        if ($t -eq 'grep') {
            # grep keeps a function so it can add colour
            $sb = [scriptblock]::Create("if (`$MyInvocation.ExpectingInput) { `$input | & '$exe' --color=auto @args } else { & '$exe' --color=auto @args }")
            Set-Item -Path "function:global:grep" -Value $sb
        } else {
            # plain alias to the binary: real exit codes, raw native pipes, && / || work
            Set-Alias -Name $t -Value $exe -Scope Global -Force -Option AllScope
        }
    }

    Set-Item function:global:vi { vim @args }
    Set-Item function:global:egrep { grep -E @args }
    Set-Item function:global:fgrep { grep -F @args }
    function global:bash { if ($args.Count) { & 'C:\Program Files\Git\bin\bash.exe' @args } else { & 'C:\Program Files\Git\bin\bash.exe' --login -i } }
    function global:sh { & 'C:\Program Files\Git\bin\sh.exe' @args }
    function global:zsh { Write-Host 'zsh: not here, but bash is: launching bash' -ForegroundColor DarkGray; bash @args }
}

# ---------------- bash-isms ----------------
$AliasFile = Join-Path $HOME '.config\pwsh\aliases.ps1'
function global:alias {
    # alias            -> list
    # alias gs='git status'  -> define now and remember it
    if (-not $args) { if (Test-Path $AliasFile) { Get-Content $AliasFile | ForEach-Object { $_ -replace "^function global:([^ ]+) \{ (.*) @args \}$", "alias `$1='`$2'" } }; return }
    $def = $args -join ' '
    if ($def -notmatch '^([\w\.\-]+)=(.*)$') { Write-Host "usage: alias name='command args'" -ForegroundColor Red; return }
    $name = $Matches[1]; $cmd = $Matches[2].Trim("'`"")
    $line = "function global:$name { $cmd @args }"
    Invoke-Expression $line
    New-Item -ItemType Directory -Force (Split-Path $AliasFile) | Out-Null
    $existing = if (Test-Path $AliasFile) { Get-Content $AliasFile | Where-Object { $_ -notmatch "^function global:$([regex]::Escape($name)) " } } else { @() }
    @($existing) + $line | Set-Content $AliasFile -Encoding UTF8
}
function global:unalias {
    foreach ($n in $args) {
        Remove-Item "function:global:$n" -ErrorAction SilentlyContinue
        if (Test-Path $AliasFile) { Get-Content $AliasFile | Where-Object { $_ -notmatch "^function global:$([regex]::Escape($n)) " } | Set-Content $AliasFile -Encoding UTF8 }
    }
}
if (Test-Path $AliasFile) { . $AliasFile }

function global:source { foreach ($f in $args) { . $f } }

# sudo !!  -> rerun the last command elevated
function global:sudo {
    # Windows' own sudo in inline mode = real Linux-style sudo in THIS terminal. Otherwise: a new admin window.
    if ($args.Count -eq 1 -and $args[0] -eq '!!') {
        $cmd = (Get-History -Count 1).CommandLine
        if (-not $cmd) { Write-Host 'sudo: no previous command' -ForegroundColor Red; return }
        Write-Host "sudo $cmd" -ForegroundColor DarkGray
    } else { $cmd = $args -join ' ' }
    $native = "$env:SystemRoot\System32\sudo.exe"
    $mode = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Sudo' -ErrorAction SilentlyContinue).Enabled
    if ((Test-Path $native) -and $mode -eq 3) {
        $env:MOONLIGHT_QUIET = '1'
        try {
            if (-not $cmd) { & $native powershell.exe -NoLogo }
            else { & $native powershell.exe -NoLogo -Command "Set-Location -LiteralPath '$($PWD.ProviderPath)'; $cmd" }
        } finally { Remove-Item env:MOONLIGHT_QUIET -ErrorAction SilentlyContinue }
        return
    }
    $go = "Set-Location -LiteralPath '$($PWD.ProviderPath)'" + $(if ($cmd) { "; $cmd" } else { '' })
    Start-Process powershell -Verb RunAs -ArgumentList "-NoExit -Command $go"
}
if (Test-Path alias:pwd) { Remove-Item alias:pwd -Force }
function global:pwd { $PWD.ProviderPath }
function global:ss { Get-NetTCPConnection -State Listen, Established -ErrorAction SilentlyContinue | Sort-Object State, LocalPort |
    ForEach-Object { '{0,-12} {1,-26} {2,-26} {3}' -f $_.State, "$($_.LocalAddress):$($_.LocalPort)", "$($_.RemoteAddress):$($_.RemotePort)", (Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).ProcessName } }
function global:dig { $n = $args | Where-Object { $_ -notmatch '^[+@-]' } | Select-Object -First 1; Resolve-DnsName $n -ErrorAction SilentlyContinue | Format-Table Name, Type, TTL, IPAddress, NameHost -AutoSize }
Set-Item function:global:host { dig @args }
function global:traceroute { tracert.exe @args }
function global:crontab { if ($args -contains '-e') { taskschd.msc } else { Get-ScheduledTask | Where-Object { $_.TaskPath -eq '\' } | Format-Table TaskName, State -AutoSize } }
function global:cal { $d = Get-Date; $f = Get-Date -Year $d.Year -Month $d.Month -Day 1
    '      {0:MMMM yyyy}' -f $d; 'Su Mo Tu We Th Fr Sa'; $line = '   ' * [int]$f.DayOfWeek
    for ($i = 1; $i -le [DateTime]::DaysInMonth($d.Year, $d.Month); $i++) {
        $s = '{0,2}' -f $i; if ($i -eq $d.Day) { $s = "$([char]27)[7m$s$([char]27)[0m" }
        $line += "$s "; if (((([int]$f.DayOfWeek) + $i) % 7) -eq 0) { $line.TrimEnd(); $line = '' } }
    if ($line) { $line.TrimEnd() } }
function global:sl { Write-Host '     ====        ________                ___________' ; Write-Host ' _D _|  |_______/        \__I_I_____===__|_________|'; Write-Host '  |(_)---  |   H\________/ |   |        =|___ ___|  choo choo, you meant ls' }

# ---------------- Hyprland / Wayland-style CLI ----------------
function global:wl-copy { if ($MyInvocation.ExpectingInput) { ($input | Out-String).TrimEnd() | Set-Clipboard } else { ($args -join ' ') | Set-Clipboard } }
function global:wl-paste { Get-Clipboard }
Set-Item function:global:xclip { if ($args -contains '-o') { Get-Clipboard } else { $input | wl-copy } }
Set-Item function:global:pbcopy { $input | wl-copy }
Set-Item function:global:pbpaste { Get-Clipboard }

function global:notify-send {
    $p = @($args | Where-Object { "$_" -notmatch '^-' }); $title = if ($p.Count) { $p[0] } else { 'Notification' }; $body = if ($p.Count -gt 1) { $p[1] } else { ' ' }
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $n = New-Object Windows.Forms.NotifyIcon
    $n.Icon = [Drawing.SystemIcons]::Information; $n.Visible = $true
    $n.ShowBalloonTip(5000, $title, $body, [Windows.Forms.ToolTipIcon]::None)
    Start-Sleep -Milliseconds 5500; $n.Dispose()
}

function global:hyprctl {
    $v = @($args)
    switch ($v[0]) {
        'reload' { komorebic reload-configuration; 'ok' }
        'dispatch' {
            $what = $v[1]; $arg = $v[2]
            switch ($what) {
                'workspace' { komorebic focus-workspace ([int]$arg - 1) }
                'movetoworkspace' { komorebic move-to-workspace ([int]$arg - 1) }
                'killactive' { komorebic close }
                'togglefloating' { komorebic toggle-float }
                'fullscreen' { komorebic toggle-monocle }
                'movefocus' { komorebic focus (@{ l = 'left'; r = 'right'; u = 'up'; d = 'down' }[$arg]) }
                'movewindow' { komorebic move (@{ l = 'left'; r = 'right'; u = 'up'; d = 'down' }[$arg]) }
                'exec' { Start-Process ($v | Select-Object -Skip 2 | Select-Object -First 1) -ArgumentList ($v | Select-Object -Skip 3) }
                'exit' { New-Item -Force (Join-Path $env:LOCALAPPDATA 'Moonlight\tiling-off') | Out-Null; komorebic stop --whkd }
                default { "unknown dispatcher: $what" }
            }
        }
        'clients' { (komorebic state | ConvertFrom-Json).monitors.elements | ForEach-Object { $m = $_; $i = 0
            foreach ($w in $m.workspaces.elements) { $i++; foreach ($c in $w.containers.elements) { foreach ($win in $c.windows.elements) { "Window $($win.hwnd) -> $($win.title)`n`tworkspace: $i`n`tclass: $($win.class)`n`texe: $($win.exe)`n" } } } } }
        'monitors' { Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.Screen]::AllScreens | ForEach-Object { "Monitor $($_.DeviceName) $($_.Bounds.Width)x$($_.Bounds.Height) at $($_.Bounds.X),$($_.Bounds.Y)$(if ($_.Primary) { ' (primary)' })" } }
        'activewindow' { komorebic query focused-window-index 2>$null; (Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle } | Select-Object -First 1 ProcessName, MainWindowTitle | Format-List | Out-String).Trim() }
        'workspaces' { $s = komorebic state | ConvertFrom-Json; $mi = 0; foreach ($m in $s.monitors.elements) { $mi++; $i = 0; foreach ($w in $m.workspaces.elements) { $i++; $c = @($w.containers.elements).Count; if ($c) { "workspace $i on monitor $mi`: $c windows, layout $($w.layout.Default)" } } } }
        'keyword' { if ($v[1] -match 'gaps_in') { komorebic container-padding 0 0 ([int]$v[2]) } elseif ($v[1] -match 'gaps_out') { komorebic workspace-padding 0 0 ([int]$v[2]) } }
        'version' { "hyprctl (komorebi shim) - $(komorebic --version)" }
        default { 'usage: hyprctl reload | dispatch <workspace|movetoworkspace|killactive|togglefloating|fullscreen|movefocus|movewindow|exec|exit> [arg] | clients | monitors | workspaces | activewindow | keyword gaps_in|gaps_out N | version' }
    }
}

# wallpaper: swww img <file> / hyprpaper
function global:swww {
    if ($args[0] -ne 'img' -or -not $args[1]) { 'usage: swww img <file>'; return }
    $f = (Resolve-Path $args[1]).ProviderPath
    Add-Type 'using System.Runtime.InteropServices; public class SWWW{[DllImport("user32.dll",CharSet=CharSet.Auto)] public static extern int SystemParametersInfo(int a,int b,string c,int d);}' -ErrorAction SilentlyContinue
    [void][SWWW]::SystemParametersInfo(20, 0, $f, 3); "wallpaper: $f"
}
Set-Item function:global:hyprpaper { swww img @args }

# screenshots: grim [file] (full screen, no overlay), grim -g region via slurp-like snip
function global:grim {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $dir = Join-Path $HOME 'Pictures\Screenshots'; New-Item -ItemType Directory -Force $dir | Out-Null
    $out = if ($args -and "$($args[-1])" -notmatch '^-') { $args[-1] } else { Join-Path $dir ("{0:yyyy-MM-dd_HH-mm-ss}.png" -f (Get-Date)) }
    $b = [Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
    $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size); $g.Dispose()
    $bmp.Save($out); [Windows.Forms.Clipboard]::SetImage($bmp); $bmp.Dispose()
    "saved $out (also copied)"
}
function global:slurp { Start-Process 'ms-screenclip:' }

# media + volume (playerctl, wpctl, pamixer)
function global:Send-VKey([byte]$vk, [int]$times = 1) {
    if (-not ('VK' -as [type])) { Add-Type 'using System.Runtime.InteropServices; public class VK{[DllImport("user32.dll")] public static extern void keybd_event(byte b,byte s,int f,int e);}' }
    for ($i = 0; $i -lt $times; $i++) { [VK]::keybd_event($vk, 0, 0, 0); [VK]::keybd_event($vk, 0, 2, 0) }
}
function global:playerctl { switch ($args[0]) { 'play-pause' { Send-VKey 0xB3 } 'play' { Send-VKey 0xB3 } 'pause' { Send-VKey 0xB3 } 'next' { Send-VKey 0xB0 } 'previous' { Send-VKey 0xB1 } 'stop' { Send-VKey 0xB2 } default { 'usage: playerctl play-pause|next|previous|stop' } } }
function global:wpctl { # wpctl set-volume @DEFAULT_AUDIO_SINK@ 5%+ / set-mute toggle
    $a = $args -join ' '
    if ($a -match 'set-mute') { Send-VKey 0xAD } elseif ($a -match '(\d+)%\+') { Send-VKey 0xAF ([int]$Matches[1] / 2) } elseif ($a -match '(\d+)%-') { Send-VKey 0xAE ([int]$Matches[1] / 2) } else { 'usage: wpctl set-volume @DEFAULT_AUDIO_SINK@ 5%+|5%- | set-mute @DEFAULT_AUDIO_SINK@ toggle' } }
function global:pamixer { switch -regex ($args -join ' ') { '-i (\d+)' { Send-VKey 0xAF ([int]$Matches[1] / 2) } '-d (\d+)' { Send-VKey 0xAE ([int]$Matches[1] / 2) } '-t' { Send-VKey 0xAD } default { 'usage: pamixer -i 5 | -d 5 | -t' } } }

# session
function global:hyprlock { rundll32.exe user32.dll, LockWorkStation }
function global:loginctl { if ($args[0] -match 'lock') { hyprlock } elseif ($args[0] -match 'terminate|kill') { shutdown.exe /l } else { 'usage: loginctl lock-session | terminate-session' } }
Set-Item function:global:swaylock { hyprlock }
function global:wlogout { Start-Process "$env:LOCALAPPDATA\FlowLauncher\Flow.Launcher.exe" }
function global:rofi { Start-Process "$env:LOCALAPPDATA\FlowLauncher\Flow.Launcher.exe" }
Set-Item function:global:wofi { rofi }
Set-Item function:global:fuzzel { rofi }

# tldr fallback to man when tealdeer missing
if (-not (Get-Command tldr -ErrorAction SilentlyContinue)) { function global:tldr { man @args } }
