# Registers Linux package types (per-user, HKCU) so double-clicking them opens the Moonlight package handler.
# .deb .rpm .AppImage .apk .snap .flatpak .flatpakref  (+ .sh opens in Git bash if nothing else owns it)
# Usage: .\pkg-assoc.ps1   |   .\pkg-assoc.ps1 -Off
param([switch]$Off)
$cls = 'HKCU:\Software\Classes'
$prog = 'Moonlight.LinuxPackage'
$exts = '.deb', '.rpm', '.appimage', '.apk', '.snap', '.flatpak', '.flatpakref'
if ($Off) {
    foreach ($e in $exts) { if ((Get-ItemProperty "$cls\$e" -ErrorAction SilentlyContinue).'(default)' -eq $prog) { Remove-Item "$cls\$e" -Recurse -Force } }
    Remove-Item "$cls\$prog" -Recurse -Force -ErrorAction SilentlyContinue
    'linux package types unregistered'; return
}
$pwsh = (Get-Command pwsh.exe -ErrorAction SilentlyContinue).Source
if (-not $pwsh) { $pwsh = 'powershell.exe' }
$wt = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\wt.exe'
$handler = Join-Path $PSScriptRoot 'pkg-open.ps1'
$icon = Join-Path $PSScriptRoot 'brand\moonlight.ico'
$cmd = if (Test-Path $wt) { "`"$wt`" -w new --title pkg `"$pwsh`" -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$handler`" `"%1`"" }
       else { "`"$pwsh`" -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$handler`" `"%1`"" }

New-Item "$cls\$prog\shell\open\command" -Force | Out-Null
Set-ItemProperty "$cls\$prog" '(default)' 'Linux package'
Set-ItemProperty "$cls\$prog\shell\open\command" '(default)' $cmd
New-Item "$cls\$prog\DefaultIcon" -Force | Out-Null
Set-ItemProperty "$cls\$prog\DefaultIcon" '(default)' "`"$icon`",0"
foreach ($e in $exts) {
    New-Item "$cls\$e" -Force | Out-Null
    Set-ItemProperty "$cls\$e" '(default)' $prog
    New-Item "$cls\$e\OpenWithProgids" -Force | Out-Null
    New-ItemProperty "$cls\$e\OpenWithProgids" $prog -Value ([byte[]]@()) -PropertyType Binary -Force | Out-Null
}
# .sh -> Git bash, only if nothing has claimed .sh yet
$bash = 'C:\Program Files\Git\git-bash.exe'
if ((Test-Path $bash) -and -not (Get-ItemProperty "$cls\.sh" -ErrorAction SilentlyContinue).'(default)' -and -not (Test-Path 'Registry::HKEY_CLASSES_ROOT\.sh')) {
    New-Item "$cls\Moonlight.ShellScript\shell\open\command" -Force | Out-Null
    Set-ItemProperty "$cls\Moonlight.ShellScript" '(default)' 'Shell script'
    Set-ItemProperty "$cls\Moonlight.ShellScript\shell\open\command" '(default)' "`"$bash`" --cd-to-home -c `"bash '%1'; read -p 'done - press enter'`""
    New-Item "$cls\.sh" -Force | Out-Null; Set-ItemProperty "$cls\.sh" '(default)' 'Moonlight.ShellScript'
}
Add-Type -Namespace V -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, int f, IntPtr a, IntPtr b);'
[V.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
"linux package types registered: $($exts -join ' ')"
