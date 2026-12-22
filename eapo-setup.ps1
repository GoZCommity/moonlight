# Moonlight volume boost (100-150 %): one-time setup of Equalizer APO. Runs elevated (one "Yes").
#   1. runs the Equalizer APO installer; in its "Configurator" window tick your speakers/headphones AND your mic
#   2. replaces Equalizer APO's config.txt with just "Include: moonlight.txt" (the old one is kept as
#      config.before-moonlight.txt), so it changes nothing except what Moonlight asks for
#   3. lets normal users write config\moonlight.txt (only that file), so the bar can change the boost with no prompts
#   4. restarts Windows Audio so it works right away
param([Parameter(Mandatory = $true)][string]$Installer)
$ErrorActionPreference = 'Continue'
$log = Join-Path $env:TEMP 'moonlight-eapo-setup.log'
Start-Transcript -Path $log -Force | Out-Null
try {
    if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'needs to run elevated' }
    if (-not (Test-Path $Installer)) { throw "installer not found: $Installer" }
    Write-Host ''
    Write-Host '  Moonlight volume boost: installing Equalizer APO' -ForegroundColor White
    Write-Host '  In the Equalizer APO window that opens, tick your speakers/headphones AND your microphone, then OK.' -ForegroundColor Gray
    Write-Host '  If it asks to restart the PC, choose "later": Moonlight restarts the sound service instead.' -ForegroundColor Gray
    Write-Host ''
    $p = Start-Process -FilePath $Installer -PassThru
    $p.WaitForExit()
    Start-Sleep 2
    while (Get-Process -Name Configurator -ErrorAction SilentlyContinue) { Start-Sleep 1 }   # the device picker it opens

    $cfg = Join-Path $env:ProgramFiles 'EqualizerAPO\config'
    if (-not (Test-Path $cfg)) { throw 'Equalizer APO did not install (no config folder)' }
    $main = Join-Path $cfg 'config.txt'; $ours = Join-Path $cfg 'moonlight.txt'
    if ((Test-Path $main) -and -not (Test-Path (Join-Path $cfg 'config.before-moonlight.txt'))) { Copy-Item $main (Join-Path $cfg 'config.before-moonlight.txt') }
    Set-Content -Path $main -Value "# Moonlight: the volume boost (100-150 %) is in moonlight.txt. Your old settings: config.before-moonlight.txt`r`nInclude: moonlight.txt" -Encoding ASCII
    if (-not (Test-Path $ours)) { Set-Content -Path $ours -Value '# Moonlight volume boost (100-150 %). Written by Moonlight, read live by Equalizer APO.' -Encoding ASCII }
    & icacls.exe $ours /grant '*S-1-5-32-545:(M)' | Out-Null      # Users: modify this one file
    Write-Host '  Restarting Windows Audio...' -ForegroundColor Gray
    Restart-Service -Name Audiosrv -Force -ErrorAction SilentlyContinue
    Write-Host '  Done. Scroll the sound or mic pill past 100 % (up to 150 %).' -ForegroundColor White
}
catch { Write-Host "  Setup failed: $($_.Exception.Message)" -ForegroundColor Red }
finally { Stop-Transcript | Out-Null; Start-Sleep 4 }
