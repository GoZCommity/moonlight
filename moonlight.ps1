# `moonlight` - one command to drive the desktop from the terminal. Dot-sourced by profile.ps1.
$script:MoonlightHome = $PSScriptRoot
$script:MoonlightPy = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python313\python.exe'
$script:MoonlightPyw = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python313\pythonw.exe'

function moonlight {
    param([Parameter(Position = 0)][string]$Cmd = 'help', [Parameter(Position = 1, ValueFromRemainingArguments)][string[]]$Rest)
    $H = $script:MoonlightHome
    $ok = { param($t) Write-Host "  $([char]0x2713) " -ForegroundColor White -NoNewline; Write-Host $t -ForegroundColor Gray }
    $bad = { param($t) Write-Host "  $([char]0x2717) " -ForegroundColor DarkGray -NoNewline; Write-Host $t -ForegroundColor DarkGray }
    switch ($Cmd) {
        'help' {
            @'

  moonlight <command>      (short: moon)

    doctor [--fix]     check tiling, hotkeys, bar, launcher, Super+drag; --fix restarts what is down
    reload             reload tiling config, hotkeys and the bar
    restart            full restart of the desktop session pieces
    settings [page]    open Moonlight Settings (pages: keys rules display sound explorer env ...)
    keys               keybind cheatsheet           power      power menu
    wall [name|list|next|random]   change wallpaper (from Pictures\Wallpapers)
    sound [Moonlight|Windows|Silent]   switch the sound scheme;  sound play <name>
    rule float|ignore <exe>        window rule (like Hyprland windowrule)
    .mlt files (only Moonlight can read them):
      pack <files/folders> [--password]   unpack <f.mlt> [dest]   open <f.mlt>   cat <f.mlt>   info <f.mlt>
      install <f.mlt>   remove <id>   packages   export "<name>"   new-doc <name>   new <theme|app|...> <name>
    logo               print the Moonlight logo       version    show versions
    apply              re-run the full setup (apply.ps1)

'@ | Write-Host -ForegroundColor Gray
        }
        'doctor' {
            Write-Host ''
            $fix = $Rest -contains '--fix'
            $checks = @(
                @('komorebi', 'tiling (komorebi)', { & "$H\startup.ps1" }),
                @('whkd', 'hotkeys (whkd)', { Start-Process whkd -WindowStyle Hidden }),
                @('yasb', 'top bar (yasb)', { Start-Process 'C:\Program Files\YASB\yasb.exe' }),
                @('Flow.Launcher', 'launcher (Flow)', { Start-Process "$env:LOCALAPPDATA\FlowLauncher\Flow.Launcher.exe" }),
                @('AltSnap', 'Super+drag (AltSnap)', { Start-Process "$HOME\.local\opt\AltSnap\AltSnap.exe" }))
            foreach ($c in $checks) {
                if (Get-Process $c[0] -ErrorAction SilentlyContinue) { & $ok $c[1] }
                else { & $bad "$($c[1]) is not running"; if ($fix) { & $c[2]; & $ok "  started $($c[1])" } }
            }
            foreach ($f in "$HOME\.config\whkdrc", "$HOME\.config\komorebi\komorebi.json", "$HOME\.config\yasb\config.yaml", "$HOME\.config\fastfetch\config.jsonc") {
                if (Test-Path $f) { & $ok "config $([IO.Path]::GetFileName($f))" } else { & $bad "missing $f  (moonlight apply)" }
            }
            if (Test-Path "$env:LOCALAPPDATA\Microsoft\Windows\Fonts\JetBrainsMonoNerdFont-Regular.ttf") { & $ok 'Nerd Font' } else { & $bad 'Nerd Font missing (moonlight apply)' }
            if (Test-Path $script:MoonlightPy) { & $ok 'python' } else { & $bad 'python missing (winget install Python.Python.3.13)' }
            $scheme = (Get-ItemProperty 'HKCU:\AppEvents\Schemes' -ErrorAction SilentlyContinue).'(default)'
            if ($scheme -eq 'Moonlight') { & $ok 'sounds: Moonlight' } else { & $bad "sounds: $scheme (moonlight sound Moonlight)" }
            $st = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3').Settings[8]
            if ($st -eq 3) { & $ok 'Windows taskbar auto-hidden' } else { & $bad 'Windows taskbar visible'; if ($fix) { & "$H\taskbar-autohide.ps1" | Out-Null; & $ok '  hid the taskbar' } }
            Write-Host ''
        }
        'reload' {
            komorebic reload-configuration | Out-Null
            & 'C:\Program Files\YASB\yasbc.exe' reload 2>$null | Out-Null
            Stop-Process -Name whkd -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 300; Start-Process whkd -WindowStyle Hidden
            & $ok 'tiling, hotkeys and bar reloaded'
        }
        'restart' {
            komorebic stop --whkd | Out-Null; Stop-Process -Name yasb, whkd -Force -ErrorAction SilentlyContinue; Start-Sleep 1
            Start-Process powershell -WindowStyle Hidden -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$H\startup.ps1`""
            & $ok 'desktop restarting'
        }
        'settings' { $a = @("`"$H\settings_app.py`""); if ($Rest) { $a += '--page', $Rest[0] }; Start-Process $script:MoonlightPyw -ArgumentList $a }
        'keys' { Start-Process $script:MoonlightPyw -ArgumentList "`"$H\keys.py`"" }
        'power' { Start-Process $script:MoonlightPyw -ArgumentList "`"$H\power.py`"" }
        'wall' {
            $dir = "$HOME\Pictures\Wallpapers"; $all = @(Get-ChildItem "$dir\*" -File -Include *.png, *.jpg, *.jpeg -ErrorAction SilentlyContinue)
            if (-not $all) { & $bad "no wallpapers in $dir"; return }
            $arg = if ($Rest) { $Rest[0] } else { 'list' }
            if ($arg -eq 'list') { $all | ForEach-Object { "  $($_.BaseName)" }; return }
            Add-Type -Namespace V -Name W -MemberDefinition '[DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int SystemParametersInfo(int a,int b,string c,int d);[DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int SystemParametersInfoW(int a,int b,System.Text.StringBuilder c,int d);' -ErrorAction SilentlyContinue
            $cur = New-Object Text.StringBuilder 512; [void][V.W]::SystemParametersInfoW(0x73, 512, $cur, 0)
            $pick = switch ($arg) {
                'next' { $i = [array]::FindIndex([object[]]$all, [Predicate[object]] { param($x) $x.FullName -eq $cur.ToString() }); $all[($i + 1) % $all.Count] }
                'random' { $all | Get-Random }
                default { $all | Where-Object { $_.BaseName -like "$arg*" } | Select-Object -First 1 }
            }
            if (-not $pick) { & $bad "no wallpaper called '$arg' (moonlight wall list)"; return }
            [void][V.W]::SystemParametersInfo(20, 0, $pick.FullName, 3); & $ok "wallpaper: $($pick.BaseName)"
        }
        'sound' {
            if ($Rest -and $Rest[0] -eq 'play') { & $script:MoonlightPy "$H\sounds.py" --play $Rest[1]; return }
            $s = if ($Rest) { $Rest[0] } else { 'Moonlight' }
            & $script:MoonlightPy "$H\sounds.py" --scheme $s
        }
        'rule' {
            if ($Rest.Count -lt 2 -or $Rest[0] -notin 'float', 'ignore') { & $bad 'usage: moonlight rule float|ignore <exe or title>'; return }
            $kind = if ($Rest[1] -match '\.exe$') { 'exe' } else { 'title' }
            & $script:MoonlightPy -c "import sys; sys.path.insert(0, r'$H'); import settings_more as m; m.rules_add('$kind', r'''$($Rest[1])''', '$($Rest[0])')"
            & $ok "$($Rest[0]): $($Rest[1])"
        }
        { $_ -in 'pack', 'unpack', 'cat', 'info', 'install', 'remove', 'export', 'new', 'new-doc' } {
            & $script:MoonlightPy "$H\mlt.py" $Cmd @Rest
        }
        'packages' { & $script:MoonlightPy "$H\mlt.py" list }
        'open' { Start-Process $script:MoonlightPyw -ArgumentList "`"$H\mlt.py`"", "`"$((Resolve-Path $Rest[0]).ProviderPath)`"" }
        'logo' { fastfetch --logo "$HOME\.config\fastfetch\moonlight.txt" --logo-type file --structure none 2>$null; if (-not $?) { Get-Content "$H\brand\moonlight.txt" -Encoding utf8 } }
        'version' {
            "  moonlight      $(Get-Date (Get-Item "$H\settings_app.py").LastWriteTime -Format 'yyyy.MM.dd')"
            "  komorebi   $(((komorebic --version) -split '\s+')[1])"
            "  windows    $([Environment]::OSVersion.Version)"
            "  shell      PowerShell $($PSVersionTable.PSVersion)"
        }
        'apply' { & powershell -NoProfile -ExecutionPolicy Bypass -File "$H\apply.ps1" }
        default { & $bad "unknown command '$Cmd'"; moonlight help }
    }
}
Register-ArgumentCompleter -CommandName moonlight -ParameterName Cmd -ScriptBlock {
    param($c, $p, $word) 'help', 'doctor', 'reload', 'restart', 'settings', 'keys', 'power', 'wall', 'sound', 'rule', 'pack', 'unpack', 'open', 'cat', 'info', 'install', 'remove', 'packages', 'export', 'new', 'new-doc', 'logo', 'version', 'apply' |
        Where-Object { $_ -like "$word*" } | ForEach-Object { [Management.Automation.CompletionResult]::new($_) }
}

Set-Alias moon moonlight
