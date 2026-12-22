# Extras: Nerd Font (per-user), Flow Launcher theme + autostart. No admin.
$ErrorActionPreference = 'Continue'
$utf8 = New-Object Text.UTF8Encoding $false
function Ok($m) { Write-Host "[ok] $m" -ForegroundColor Green }

# ---------- JetBrainsMono Nerd Font, per-user ----------
$fontDir = "$env:LOCALAPPDATA\Microsoft\Windows\Fonts"
$regFonts = 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Fonts'
if (-not (Test-Path "$fontDir\JetBrainsMonoNerdFont-Regular.ttf")) {
    $tmp = Join-Path $env:TEMP "nf-$(Get-Random)"; New-Item -ItemType Directory $tmp | Out-Null
    $zip = "$tmp\JetBrainsMono.zip"
    Invoke-WebRequest 'https://github.com/ryanoasis/nerd-fonts/releases/latest/download/JetBrainsMono.zip' -OutFile $zip -UseBasicParsing
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    New-Item -ItemType Directory -Force $fontDir | Out-Null
    if (-not (Test-Path $regFonts)) { New-Item $regFonts -Force | Out-Null }
    foreach ($e in $z.Entries | Where-Object { $_.Name -match '^JetBrainsMonoNerdFont-(Regular|Bold|Medium|SemiBold|Italic)\.ttf$' }) {
        $out = Join-Path $fontDir $e.Name
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $out, $true)
        $style = $e.Name -replace '^JetBrainsMonoNerdFont-|\.ttf$'
        Set-ItemProperty $regFonts "JetBrainsMono Nerd Font $style (TrueType)" $out
    }
    $z.Dispose(); Remove-Item $tmp -Recurse -Force
    Add-Type 'using System;using System.Runtime.InteropServices;public class FNT{[DllImport("gdi32.dll",CharSet=CharSet.Unicode)]public static extern int AddFontResourceW(string f);[DllImport("user32.dll")]public static extern IntPtr SendMessageTimeout(IntPtr h,uint m,IntPtr w,IntPtr l,uint f,uint t,out IntPtr r);}'
    Get-ChildItem "$fontDir\JetBrainsMonoNerdFont-*.ttf" | ForEach-Object { [void][FNT]::AddFontResourceW($_.FullName) }
    $r = [IntPtr]::Zero; [void][FNT]::SendMessageTimeout([IntPtr]0xffff, 0x001D, [IntPtr]::Zero, [IntPtr]::Zero, 2, 1000, [ref]$r)
}
Ok "font: $((Get-ChildItem "$fontDir\JetBrainsMonoNerdFont-*.ttf").Count) files"

# ---------- Flow Launcher ----------
$flExe = "$env:LOCALAPPDATA\FlowLauncher\Flow.Launcher.exe"
$fl = "$env:APPDATA\FlowLauncher\Settings\Settings.json"
if (-not (Test-Path $fl) -and (Test-Path $flExe)) {
    Start-Process $flExe; for ($i = 0; $i -lt 20 -and -not (Test-Path $fl); $i++) { Start-Sleep 1 }
}
if (Test-Path $fl) {
    Get-Process Flow.Launcher -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
    $s = Get-Content $fl -Raw | ConvertFrom-Json
    foreach ($kv in @{ Theme = 'Darker'; UseAnimation = $true; UseSound = $false; StartFlowLauncherOnSystemStartup = $true; HideOnStartup = $true; HideNotifyIcon = $true; UseDropShadowEffect = $false; MaxResultsToShow = 8; QueryBoxFont = 'JetBrainsMono Nerd Font'; ResultFont = 'JetBrainsMono Nerd Font' }.GetEnumerator()) {
        $s | Add-Member $kv.Key $kv.Value -Force
    }
    [IO.File]::WriteAllText($fl, ($s | ConvertTo-Json -Depth 20), $utf8)
    Start-Process $flExe
    Ok 'flow launcher themed and set to autostart'
}

# ---------- terminal font ----------
$wt = Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminal_*\LocalState\settings.json" -ErrorAction SilentlyContinue | Select-Object -First 1
if ($wt) {
    $j = Get-Content $wt.FullName -Raw | ConvertFrom-Json
    $j.profiles.defaults | Add-Member font ([pscustomobject]@{ face = 'JetBrainsMono Nerd Font'; size = 11 }) -Force
    [IO.File]::WriteAllText($wt.FullName, ($j | ConvertTo-Json -Depth 20), $utf8)
    Ok 'terminal font'
}
