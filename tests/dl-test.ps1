# Shows the installer's download bar on a real file (sing-box, 30 MB), then deletes it.
. (Join-Path (Split-Path $PSScriptRoot) 'dl.ps1')
$f = Join-Path $env:TEMP 'moonlight-dl-test.zip'
Write-Host "`n  Downloading Moonlight VPN tools`n" -ForegroundColor White
Save-Download 'sing-box' 'https://github.com/SagerNet/sing-box/releases/download/v1.14.10/sing-box-1.14.10-windows-amd64.zip' $f 'd7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77'
try { Save-Download 'bad sum' 'https://github.com/ValdikSS/GoodbyeDPI/releases/download/0.2.3rc3/goodbyedpi-0.2.3rc3-2.zip' $f ('0' * 64) -Tries 1 } catch { Write-Host '  (expected: a wrong checksum is refused)' -ForegroundColor DarkGray }
Remove-Item $f -Force -ErrorAction SilentlyContinue
Write-Host "`n  test done" -ForegroundColor Gray
