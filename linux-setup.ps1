# Installs and configures the straight-Linux layer. No admin needed.
$ErrorActionPreference = 'Continue'
$P = $PSScriptRoot
$utf8 = New-Object Text.UTF8Encoding $false
function Ok($m) { Write-Host "[ok] $m" -ForegroundColor Green }
$wg = '--accept-package-agreements', '--accept-source-agreements', '--silent', '--disable-interactivity'

# ---------- CLI tools (portable, user scope) ----------
foreach ($id in 'BurntSushi.ripgrep.MSVC', 'sharkdp.fd', 'junegunn.fzf', 'jqlang.jq', 'dbrgn.tealdeer', 'okibcn.nano', 'aristocratos.btop4win', 'sxyazi.yazi') {
    winget list --id $id -e --accept-source-agreements *> $null
    if ($LASTEXITCODE -ne 0) { winget install --id $id -e --scope user @wg | Select-Object -Last 1 }
}
Ok 'ripgrep fd fzf jq tldr'

# ---------- PowerShell 7 (Store build: per-user, gives && || and more) ----------
$pwsh = Get-Command pwsh -ErrorAction SilentlyContinue
if (-not $pwsh) { winget install --id 9MZ1SNWT0N5D --source msstore @wg | Select-Object -Last 1 }
$docs = [Environment]::GetFolderPath('MyDocuments')
$p7 = Join-Path $docs 'PowerShell\Microsoft.PowerShell_profile.ps1'
New-Item -ItemType Directory -Force (Split-Path $p7) | Out-Null
$line = ". `"$P\profile.ps1`""
if (-not (Test-Path $p7) -or -not (Select-String -Path $p7 -SimpleMatch $line -Quiet)) { Add-Content $p7 $line -Encoding UTF8 }
Ok 'pwsh 7 + profile'

# ---------- tldr pages cache ----------
$env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')
if (Get-Command tldr -ErrorAction SilentlyContinue) { tldr --update *> $null; Ok 'tldr pages' }

# ---------- vim: monochrome, numbers, mouse ----------
$vimrc = Join-Path $HOME '.vimrc'
if (-not (Test-Path $vimrc)) {
    [IO.File]::WriteAllText($vimrc, @'
set nocompatible
syntax on
set background=dark
silent! colorscheme quiet
set number relativenumber cursorline
set mouse=a clipboard=unnamed
set tabstop=4 shiftwidth=4 expandtab autoindent smartindent
set ignorecase smartcase incsearch hlsearch
set laststatus=2 showcmd wildmenu
set encoding=utf-8 fileformats=unix,dos
nnoremap <Space> :nohlsearch<CR>
'@, $utf8)
}
Ok 'vimrc'

# ---------- bash (Git Bash) ----------
$bashrc = Join-Path $HOME '.bashrc'
if ((Test-Path $bashrc) -and -not (Select-String -Path $bashrc -SimpleMatch 'monochrome Arch-ish bash' -Quiet)) { Copy-Item $bashrc "$bashrc.bak" -Force }
$projUnix = '/' + ($P.Substring(0, 1).ToLower()) + ($P.Substring(2) -replace '\\', '/')
[IO.File]::WriteAllText($bashrc, (@'
# monochrome Arch-ish bash
export EDITOR=nano VISUAL=nano LESS=-R
export LS_COLORS='rs=0:di=1;97:ln=3;37:ex=4;97:fi=37:or=9;90:mi=90:so=37:pi=37:bd=37:cd=37'
export EZA_COLORS='reset:di=1;97:ex=4;97:fi=37:ln=3;37:da=90:sn=37:sb=90:ur=37:uw=37:ux=37:gr=90:gw=90:gx=90:tr=90:tw=90:tx=90:uu=37:gu=90'
export PATH="$HOME/.local/bin:$PATH"
alias ls='ls --color=auto --group-directories-first'
alias ll='ls -lAh'
alias la='ls -A'
alias grep='grep --color=auto'
alias ..='cd ..'
alias ...='cd ../..'
command -v eza >/dev/null && alias ls='eza --icons --group-directories-first' && alias ll='eza -l --icons --git' && alias la='eza -la --icons --git'
command -v zoxide >/dev/null && eval "$(zoxide init bash)"
# Windows-side helpers from the PowerShell layer
_ps() { powershell.exe -NoLogo -NoProfile -Command ". '__P__/profile.ps1' *> \$null; $*"; }
pacman() { _ps pacman "$@"; }
yay() { _ps yay "$@"; }
paru() { _ps paru "$@"; }
hyprctl() { _ps hyprctl "$@"; }
notify-send() { _ps notify-send "'$1'" "'$2'"; }
neofetch() { fastfetch "$@"; }
__git_branch() { git branch --show-current 2>/dev/null | sed 's/^/ \x1b[90mon \x1b[37m /'; }
PS1='\n\[\e[90m\]\u@\h \[\e[97m\]\w$(__git_branch)\[\e[0m\]\n\[\e[97m\]❯\[\e[0m\] '
if [ -z "$FASTFETCH_SHOWN" ] && command -v fastfetch >/dev/null; then export FASTFETCH_SHOWN=1; fastfetch; fi
'@).Replace('__P__', $projUnix), $utf8)
$bp = Join-Path $HOME '.bash_profile'
if (-not (Test-Path $bp)) { [IO.File]::WriteAllText($bp, "test -f ~/.bashrc && . ~/.bashrc`n", $utf8) }
Ok 'bashrc'

# ---------- Windows Terminal: Bash profile, pwsh default, mono everywhere ----------
$wt = Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminal_*\LocalState\settings.json" -ErrorAction SilentlyContinue | Select-Object -First 1
if ($wt) {
    $j = Get-Content $wt.FullName -Raw | ConvertFrom-Json
    $list = @($j.profiles.list)
    $bashGuid = '{3b5a1c7e-9a7f-4b0e-8f2a-0a5c1e7d2b11}'
    if (-not ($list | Where-Object { $_.guid -eq $bashGuid })) {
        $list += [pscustomobject]@{ guid = $bashGuid; name = 'Bash'; commandline = '"C:\Program Files\Git\bin\bash.exe" --login -i'
            icon = 'C:\Program Files\Git\mingw64\share\git\git-for-windows.ico'; startingDirectory = '%USERPROFILE%'; hidden = $false }
    }
    $j.profiles.list = $list
    if (Get-Command pwsh -ErrorAction SilentlyContinue) {
        $pw = $list | Where-Object { $_.source -eq 'Windows.Terminal.PowershellCore' -or $_.name -match 'PowerShell 7|^PowerShell$' } | Select-Object -First 1
        $j.defaultProfile = if ($pw) { $pw.guid } else { '{574e775e-4f2a-5b96-ac1e-a2962a402336}' }
    }
    $j | Add-Member copyOnSelect $true -Force
    $j | Add-Member confirmCloseAllTabs $false -Force

    # Linux terminal keys: Ctrl+Shift+C/V copy/paste; Ctrl+C / Ctrl+V go straight to the program (nano ^V, SIGINT ^C)
    $kb = @($j.keybindings | Where-Object { $_ -and $_.keys -notin 'ctrl+c', 'ctrl+v', 'ctrl+shift+c', 'ctrl+shift+v', 'ctrl+shift+t', 'ctrl+shift+w', 'ctrl+shift+n', 'ctrl+shift+enter' })
    $kb += [pscustomobject]@{ id = 'Terminal.CopyToClipboard'; keys = 'ctrl+shift+c' }
    $kb += [pscustomobject]@{ id = 'Terminal.PasteFromClipboard'; keys = 'ctrl+shift+v' }
    $kb += [pscustomobject]@{ id = $null; keys = 'ctrl+c' }
    $kb += [pscustomobject]@{ id = $null; keys = 'ctrl+v' }
    $j | Add-Member keybindings $kb -Force

    [IO.File]::WriteAllText($wt.FullName, ($j | ConvertTo-Json -Depth 20), $utf8)
    Ok "terminal profiles + linux keys (default: $($j.defaultProfile))"
}

# ---------- Linux-ish user environment ----------
$lb = Join-Path $HOME '.local\bin'; New-Item -ItemType Directory -Force $lb | Out-Null
# edit the raw registry value so %VARS% in PATH survive
$envKey = Get-Item 'HKCU:\Environment'
$up = $envKey.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
if ($up -notlike '*.local\bin*') { Set-ItemProperty 'HKCU:\Environment' -Name Path -Value ("%USERPROFILE%\.local\bin;" + $up) -Type ExpandString }
foreach ($kv in @{ XDG_CONFIG_HOME = "$HOME\.config"; XDG_DATA_HOME = "$HOME\.local\share"; XDG_CACHE_HOME = "$HOME\.cache"; XDG_STATE_HOME = "$HOME\.local\state"; EDITOR = 'nano'; VISUAL = 'nano'; YAZI_FILE_ONE = 'C:\Program Files\Git\usr\bin\file.exe'; YAZI_CONFIG_HOME = "$HOME\.config\yazi" }.GetEnumerator()) {
    if ($kv.Key -like 'XDG_*') { New-Item -ItemType Directory -Force $kv.Value -ErrorAction SilentlyContinue | Out-Null }
    [Environment]::SetEnvironmentVariable($kv.Key, $kv.Value, 'User')
}
Ok '~/.local/bin on PATH, XDG dirs'
