# Test: install the 2.0.1 test package through the real updater, then report.
$inst = "$env:LOCALAPPDATA\Programs\Moonlight"
& "$inst\update.ps1" -Install -Zip (Join-Path $PSScriptRoot 'Moonlight-Setup-2.0.1.zip')
for ($i = 0; $i -lt 60; $i++) { Start-Sleep 2; if ((Get-Content "$inst\VERSION" -Raw).Trim() -eq '2.0.1' -and (Get-Process moonlight-shell -ErrorAction SilentlyContinue)) { break } }
"installed VERSION: " + (Get-Content "$inst\VERSION" -Raw).Trim()
"Apps entry: " + (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Moonlight').DisplayVersion
"shell: " + ((Get-Process moonlight-shell -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Path) -join ', ')
"pins kept: " + (Test-Path "$env:LOCALAPPDATA\Moonlight\pins.json")
