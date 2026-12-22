# Moonlight installer (no admin, no Windows "Yes" prompts). Run "Moonlight-Setup.exe" or "Install Moonlight.cmd".
#   install.ps1            install, or update an existing Moonlight (your settings, keybinds and pins are kept)
#   install.ps1 -Update    update only (used by the updater): files + shell restart, nothing else re-applied
#   install.ps1 -Revert    remove Moonlight and put Windows back to normal (your files are not touched)
#   -Quiet                 no questions, no pauses
param([switch]$Update, [switch]$Revert, [switch]$Quiet, [switch]$Menu)
$ErrorActionPreference = 'Continue'
$src = $PSScriptRoot
$dst = Join-Path $env:LOCALAPPDATA 'Programs\Moonlight'
$D = Join-Path $env:LOCALAPPDATA 'Moonlight'
$utf8 = New-Object Text.UTF8Encoding $false
function Say($m) { Write-Host "  $m" -ForegroundColor White }
function Dim($m) { Write-Host "  $m" -ForegroundColor DarkGray }
$ver = try { (Get-Content (Join-Path $src 'VERSION') -Raw).Trim() } catch { '?' }
$installed = Test-Path (Join-Path $dst 'bin\moonlight-shell.exe')
$log = Join-Path $env:TEMP 'moonlight-install.log'
"Moonlight $ver install $(Get-Date)  update=$Update revert=$Revert" | Set-Content $log

if ($Menu -and -not $Quiet) {
    Write-Host "`n  Moonlight $ver`n" -ForegroundColor White
    $now = if ($installed) { try { (Get-Content (Join-Path $dst 'VERSION') -Raw).Trim() } catch { 'installed' } } else { '' }
    if ($now) { Dim "Installed now: Moonlight $now" }
    Write-Host "  [1] $(if ($installed) { 'Update / repair Moonlight' } else { 'Install Moonlight' })"
    Write-Host '  [2] Revert to normal Windows (removes Moonlight, keeps all your files)'
    Write-Host '  [3] Cancel'
    $c = Read-Host "`n  Choose 1, 2 or 3"
    if ($c -eq '2') { $Revert = $true } elseif ($c -ne '1') { return }
}

# ---------------------------------------------------------------- revert
if ($Revert) {
    $un = if (Test-Path (Join-Path $dst 'uninstall.ps1')) { Join-Path $dst 'uninstall.ps1' } else { Join-Path $src 'uninstall.ps1' }
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $un); if ($Quiet) { $a += '-Quiet' }
    & powershell @a
    return
}

Write-Host "`n  $(if ($Update) { 'Updating' } else { 'Installing' }) Moonlight $ver`n" -ForegroundColor White
if ([Environment]::OSVersion.Version.Major -lt 10 -or -not [Environment]::Is64BitOperatingSystem) { Write-Host '  Moonlight needs 64-bit Windows 10 or 11.' -ForegroundColor Yellow; return }

# ---------------------------------------------------------------- 1. stop the running Moonlight (it restarts at the end)
$shell = Join-Path $dst 'bin\moonlight-shell.exe'
if (Get-Process moonlight-shell -ErrorAction SilentlyContinue) {
    if (Test-Path $shell) { & $shell $(if ($Update) { 'stop-keep' } else { 'stop' }) } ; Start-Sleep 2   # an update keeps every window on its workspace
    Get-Process moonlight-shell -ErrorAction SilentlyContinue | Stop-Process -Force
}
# older Moonlight versions (Python daemon, YASB bar, Flow launcher, whkd hotkeys) are replaced by the shell
Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
    $_.Name -in 'yasb.exe', 'whkd.exe', 'Flow.Launcher.exe', 'AltSnap.exe' -or ($_.Name -match '^pythonw?\.exe$' -and $_.CommandLine -match 'moonlightd\.py|toasts\.py|settings_app\.py') } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Remove-Item "$([Environment]::GetFolderPath('Startup'))\hypr-desktop.lnk" -Force -ErrorAction SilentlyContinue

# ---------------------------------------------------------------- 2. files
if ($src -ne $dst) {
    New-Item -ItemType Directory -Force $dst | Out-Null
    # mirror: files that a newer version dropped are removed too (your settings live elsewhere and are untouched)
    robocopy $src $dst /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP /XD __pycache__ /XF *.log 'Install Moonlight.cmd' | Out-Null
}
foreach ($f in 'fastfetch.jsonc') {
    $p = Join-Path $dst $f; if (-not (Test-Path $p)) { continue }
    $t = [IO.File]::ReadAllText($p)
    $t = $t.Replace('__MOONLIGHT_YAML__', ($dst -replace '\\', '\\')).Replace('__MOONLIGHT__', $dst).Replace('__HOME_FWD__', ($HOME -replace '\\', '/'))
    [IO.File]::WriteAllText($p, $t, $utf8)
}
Say "files: $dst"

# ---------------------------------------------------------------- 3. tiling engine (komorebi, unpacked for this user only)
try { & (Join-Path $dst 'get-komorebi.ps1') | ForEach-Object { Dim $_ } } catch { Write-Host "  [!!] komorebi: $($_.Exception.Message)" -ForegroundColor Yellow; "komorebi: $_" | Add-Content $log }

# ---------------------------------------------------------------- 3b. Moonlight VPN tools (GoodbyeDPI, Tor, sing-box), with live progress
Say 'downloading Moonlight VPN tools ...'
try { & (Join-Path $dst 'get-net.ps1') | ForEach-Object { Dim $_ } } catch { Write-Host "  [!!] Moonlight VPN: $($_.Exception.Message) (Ad Block still works; run the installer again later for the VPN)" -ForegroundColor Yellow; "net: $_" | Add-Content $log }

# ---------------------------------------------------------------- 4. desktop (first install, or a repair from the menu)
if (-not $Update) {
    Say 'applying the Moonlight desktop ...'
    & (Join-Path $dst 'apply.ps1') *>&1 | Tee-Object -FilePath $log -Append | ForEach-Object { if ("$_" -match '^\[(ok|!!)\]') { Dim $_ } }
} else {
    # updates only refresh what a new version needs; your configs stay as they are
    & (Join-Path $dst 'apply.ps1') -UpdateOnly *>&1 | Add-Content $log
}

# ---------------------------------------------------------------- 5. Settings > Apps entry
$un = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Moonlight'
New-Item $un -Force | Out-Null
$cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dst\uninstall.ps1`""
$vals = @{ DisplayName = 'Moonlight'; DisplayVersion = $ver; Publisher = 'Moonlight'; InstallLocation = $dst
    DisplayIcon = "$dst\brand\moonlight.ico"; UninstallString = $cmd; QuietUninstallString = "$cmd -Quiet" }
foreach ($k in $vals.Keys) { Set-ItemProperty $un $k $vals[$k] }
Set-ItemProperty $un NoModify 1 -Type DWord; Set-ItemProperty $un NoRepair 1 -Type DWord
Set-ItemProperty $un EstimatedSize ([int]((Get-ChildItem $dst -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)) -Type DWord

# ---------------------------------------------------------------- 6. start
Remove-Item (Join-Path $D 'tiling-off') -Force -ErrorAction SilentlyContinue
Start-Process $shell
"done" | Add-Content $log
if ($Update) { return }
Write-Host "`n  Moonlight $ver is ready." -ForegroundColor White
Write-Host '  Super+Space launcher   Super+Enter terminal   Super+Q close   Super+I settings   Super+/ all keys' -ForegroundColor Gray
Write-Host '  Revert any time: Moonlight Settings > Revert to Windows, or run this installer again.' -ForegroundColor Gray
Write-Host "  Log: $log`n" -ForegroundColor DarkGray
