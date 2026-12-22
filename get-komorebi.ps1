# Puts komorebi (the tiling engine) in %LOCALAPPDATA%\Moonlight\bin without installing it system-wide, so no
# Windows "Yes" prompt is ever needed: the official MSI is only unpacked (msiexec /a), never installed.
param([switch]$Force)
$ErrorActionPreference = 'Stop'
$bin = Join-Path $env:LOCALAPPDATA 'Moonlight\bin'
if (-not $Force -and (Test-Path "$bin\komorebi.exe") -and (Test-Path "$bin\komorebic.exe")) { "komorebi already in $bin"; return }
New-Item -ItemType Directory -Force $bin | Out-Null
$work = Join-Path $env:TEMP ("moonlight-komorebi-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $work | Out-Null
try {
    # 1) a komorebi already installed on this PC (any version from 0.1.38 on works)
    $have = @("$env:ProgramFiles\komorebi\bin", "$env:LOCALAPPDATA\Programs\komorebi\bin") | Where-Object { Test-Path "$_\komorebi.exe" } | Select-Object -First 1
    if ($have -and -not $Force) {
        Copy-Item "$have\komorebi.exe", "$have\komorebic.exe" $bin -Force
        if (Test-Path "$have\komorebic-no-console.exe") { Copy-Item "$have\komorebic-no-console.exe" $bin -Force }
        "komorebi copied from $have"; return
    }
    # 2) the official package through winget (download only), else straight from the komorebi release page
    $msi = $null
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        winget download --id LGUG2Z.komorebi -e -d $work --accept-package-agreements --accept-source-agreements --disable-interactivity *> $null
        $msi = Get-ChildItem $work -Filter *.msi -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
    if (-not $msi) {
        $ver = '0.1.41'; $sha = 'bb91b972089dcfadd603656ad5535dc413071b9a17573b0624e62ac51dafd9d3'
        $msi = Join-Path $work "komorebi-$ver-x86_64.msi"
        . (Join-Path $PSScriptRoot 'dl.ps1')
        Save-Download 'komorebi' "https://github.com/LGUG2Z/komorebi/releases/download/v$ver/komorebi-$ver-x86_64.msi" $msi $sha   # live progress bar
    }
    $x = Join-Path $work 'x'
    $p = Start-Process msiexec -ArgumentList "/a `"$msi`" /qn TARGETDIR=`"$x`"" -Wait -PassThru -WindowStyle Hidden
    $src = Get-ChildItem $x -Recurse -Filter komorebi.exe | Select-Object -First 1
    if (-not $src) { throw "could not unpack komorebi (msiexec exit $($p.ExitCode))" }
    foreach ($n in 'komorebi.exe', 'komorebic.exe', 'komorebic-no-console.exe') {
        $f = Join-Path $src.DirectoryName $n; if (Test-Path $f) { Copy-Item $f $bin -Force }
    }
    "komorebi ready in $bin"
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
