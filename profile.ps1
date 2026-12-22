# Linux-flavoured PowerShell. Loaded from your $PROFILE by one dot-source line.
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$OutputEncoding = [Text.UTF8Encoding]::new($false)
# --- greet first: fastfetch shows while the rest of this profile loads (feels instant) ---
if ($env:WT_SESSION -and -not $env:FASTFETCH_SHOWN -and -not $env:MOONLIGHT_QUIET) {
    $ff = Get-Command fastfetch -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($ff) { $env:FASTFETCH_SHOWN = 1; & $ff.Source }
}
# `>` and `>>` write UTF-8 like Linux (Windows PowerShell 5.1 defaults to UTF-16)
if ($PSVersionTable.PSVersion.Major -lt 6) { $PSDefaultParameterValues['Out-File:Encoding'] = 'utf8'; $PSDefaultParameterValues['Add-Content:Encoding'] = 'utf8' }

# --- sudo: run a command (or a new shell) elevated; Windows shows its UAC prompt ---
function sudo {
    if ($args.Count -eq 0) { Start-Process powershell -Verb RunAs -ArgumentList "-NoExit -Command Set-Location '$PWD'"; return }
    $cmd = $args -join ' '
    Start-Process powershell -Verb RunAs -ArgumentList "-NoExit -Command Set-Location '$PWD'; $cmd"
}

# --- ls family: eza with icons when available ---
Remove-Item alias:ls -Force -ErrorAction SilentlyContinue
if (Get-Command eza -ErrorAction SilentlyContinue) {
    function ls { eza --icons --group-directories-first @args }
    function ll { eza -l --icons --git --group-directories-first --time-style=relative @args }
    function la { eza -la --icons --git --group-directories-first --time-style=relative @args }
    function tree { eza --tree --icons --level=3 @args }
} else {
    function ls { Get-ChildItem @args }
    function ll { Get-ChildItem -Force @args }
    function la { Get-ChildItem -Force @args }
}

# --- everyday unix verbs ---
function grep { if ($input) { $input | Select-String @args } else { Select-String @args } }
function which {
    foreach ($n in $args) {
        $c = Get-Command $n -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $c) { Write-Host "which: no $n in (`$PATH)" -ForegroundColor Red; continue }
        switch ($c.CommandType) {
            'Function' { "${n}: shell function" }
            'Alias' { if ($c.Definition -match '\\') { $c.Definition } else { "${n}: aliased to $($c.Definition)" } }
            'Cmdlet' { "${n}: PowerShell cmdlet" }
            default { $c.Source }
        }
    }
}
function touch($f) { if (Test-Path $f) { (Get-Item $f).LastWriteTime = Get-Date } else { New-Item -ItemType File $f | Out-Null } }
function mkcd($d) { New-Item -ItemType Directory -Force $d | Out-Null; Set-Location $d }
function df { Get-PSDrive -PSProvider FileSystem | Select-Object Name, @{n='Used(GB)';e={[math]::Round($_.Used/1GB,1)}}, @{n='Free(GB)';e={[math]::Round($_.Free/1GB,1)}} }
function free { $o = Get-CimInstance Win32_OperatingSystem; '{0:N1} GB free of {1:N1} GB' -f ($o.FreePhysicalMemory/1MB), ($o.TotalVisibleMemorySize/1MB) }
function uptime { $b = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime; $u = (Get-Date) - $b; 'up {0}d {1}h {2}m' -f $u.Days, $u.Hours, $u.Minutes }
function export($kv) { $k, $v = $kv -split '=', 2; Set-Item "env:$k" $v }
function reload { . $PROFILE }

# --- Arch / coreutils commands: pacman, yay, rm -rf, cp -r, systemctl, ... ---
. "$PSScriptRoot\arch.ps1"
# --- real GNU tools (sed, awk, vim, less, xargs...), alias/source/sudo !!, hyprctl, notify-send, wl-copy, grim ---
. "$PSScriptRoot\linux.ps1"
. "$PSScriptRoot\linuxpkg.ps1"   # apt/dnf/dpkg/rpm/flatpak/snap + .deb/.rpm/.AppImage handler
. "$PSScriptRoot\moonlight.ps1"      # `moonlight doctor|reload|wall|sound|rule|settings ...`
Set-Alias neofetch fastfetch -ErrorAction SilentlyContinue
if (Get-Command fd -ErrorAction SilentlyContinue) { $env:FZF_DEFAULT_COMMAND = 'fd --type f --hidden --exclude .git' }
$env:FZF_DEFAULT_OPTS = '--color=bw --layout=reverse --border=rounded --height=60%'
$env:BAT_THEME = 'ansi'
# monochrome ls: bold white dirs, underlined executables, italic links, grey metadata
$env:EZA_COLORS = 'reset:di=1;97:ex=4;97:fi=37:ln=3;37:or=9;90:ur=37:uw=37:ux=37:ue=37:gr=90:gw=90:gx=90:tr=90:tw=90:tx=90:su=37:sf=37:xa=90:sn=37:sb=90:df=37:ds=90:uu=37:un=90:gu=90:gn=90:lc=90:lm=90:ga=97:gm=37:gd=90:gv=90:gt=90:xx=90:da=90:in=90:bl=90:hd=4;37:lp=90:cc=37:bO=90'
$env:LS_COLORS = 'rs=0:di=1;97:ln=3;37:ex=4;97:fi=37:or=9;90:mi=90:so=37:pi=37:bd=37:cd=37'
$env:LESS = '-R'
$env:EDITOR = 'nano'; $env:VISUAL = 'nano'

# --- zoxide: `z dir` jumps to frequent folders ---
$zx = Get-Command zoxide -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($zx) {
    # cached: re-made only when zoxide itself changes (saves starting zoxide on every new terminal)
    $zc = Join-Path $env:LOCALAPPDATA "Moonlight\zoxide-init.ps1"
    if (-not (Test-Path $zc) -or (Get-Item $zc).LastWriteTime -lt (Get-Item $zx.Source).LastWriteTime) {
        New-Item -ItemType Directory -Force (Split-Path $zc) | Out-Null; & $zx.Source init powershell | Out-String | Set-Content $zc -Encoding utf8
    }
    . $zc
}

# --- readline: bash-like keys and history suggestions ---
if (Get-Module -ListAvailable PSReadLine) {
    Set-PSReadLineOption -EditMode Emacs -BellStyle None
    try { Set-PSReadLineOption -PredictionSource History -Colors @{ InlinePrediction = "$([char]27)[38;5;240m" } } catch {}
    Set-PSReadLineKeyHandler -Key Tab -Function MenuComplete
    Set-PSReadLineKeyHandler -Key UpArrow -Function HistorySearchBackward
    Set-PSReadLineKeyHandler -Key DownArrow -Function HistorySearchForward
    Set-PSReadLineKeyHandler -Chord Ctrl+d -Function DeleteCharOrExit
    Set-PSReadLineKeyHandler -Chord Ctrl+w -Function BackwardKillWord
    Set-PSReadLineKeyHandler -Chord Ctrl+u -Function BackwardDeleteLine
    Set-PSReadLineKeyHandler -Chord Ctrl+l -ScriptBlock { [Microsoft.PowerShell.PSConsoleReadLine]::ClearScreen() }
    # Ctrl+R: fuzzy history with fzf, Ctrl+T: fuzzy file picker
    if (Get-Command fzf -ErrorAction SilentlyContinue) {
        Set-PSReadLineKeyHandler -Chord Ctrl+r -ScriptBlock {
            $h = Get-Content (Get-PSReadLineOption).HistorySavePath -ErrorAction SilentlyContinue | Select-Object -Last 3000
            [array]::Reverse($h); $pick = $h | Select-Object -Unique | fzf --no-sort --prompt 'history> '
            if ($pick) { [Microsoft.PowerShell.PSConsoleReadLine]::RevertLine(); [Microsoft.PowerShell.PSConsoleReadLine]::Insert($pick) }
        }
        Set-PSReadLineKeyHandler -Chord Ctrl+t -ScriptBlock {
            $pick = fzf --prompt 'file> '
            if ($pick) { [Microsoft.PowerShell.PSConsoleReadLine]::Insert("'$pick'") }
        }
    }
}

# --- prompt: user@host ~/path (git branch), then an arrow ---
function Get-GitBranch {
    $d = (Get-Location).ProviderPath
    while ($d) {
        $head = Join-Path $d '.git\HEAD'
        if (Test-Path -LiteralPath $head) { $r = Get-Content -LiteralPath $head -TotalCount 1; if ($r -match 'refs/heads/(.+)$') { return $Matches[1] } else { return $r.Substring(0, 7) } }
        $p = Split-Path $d -Parent; if ($p -eq $d) { break }; $d = $p
    }
}
function prompt {
    $ok = $?; $e = [char]27
    $path = (Get-Location).Path.Replace($HOME, '~').Replace('\', '/')
    $branch = Get-GitBranch; $git = if ($branch) { " $e[90mon $e[37m$([char]0xE0A0) $branch" } else { '' }
    $arrow = if ($ok) { "$e[97m" } else { "$e[90m" }
    "`n$e[90m$($env:USERNAME.ToLower())@$($env:COMPUTERNAME.ToLower()) $e[97m$path$git$e[0m`n$arrow$([char]0x276F)$e[0m "
}

