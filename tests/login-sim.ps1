# Test: simulate sign-in. Moonlight + tiling stopped, Explorer restarted, the shell launched at the same moment (Run key).
$sh = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
& $sh stop; Start-Sleep 2
& "$env:LOCALAPPDATA\Moonlight\bin\komorebic.exe" stop | Out-Null; Start-Sleep 1
Stop-Process -Name explorer -Force; Start-Sleep -Milliseconds 300
Start-Process explorer
Start-Process $sh
for ($i = 1; $i -le 12; $i++) {
    Start-Sleep 5
    "$($i * 5)s  shell=" + [bool](Get-Process moonlight-shell -EA SilentlyContinue) + "  komorebi=" + [bool](Get-Process komorebi -EA SilentlyContinue)
}
Get-Content "$env:LOCALAPPDATA\Moonlight\shell.log" -Tail 12
if (Test-Path "$env:LOCALAPPDATA\Moonlight\komorebi.log") { '--- komorebi.log'; Get-Content "$env:LOCALAPPDATA\Moonlight\komorebi.log" -Tail 10 }
