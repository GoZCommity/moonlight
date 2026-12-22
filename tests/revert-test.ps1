# Test: revert through the installer (same as menu option 2), then check Windows is back to normal.
$desk = [Environment]::GetFolderPath('Desktop')
"desktop items before: " + @(Get-ChildItem "$env:USERPROFILE\Documents\Desktop Shortcuts" -Force -ErrorAction SilentlyContinue).Count + " in Desktop Shortcuts"
$T = Join-Path $env:TEMP 'Moonlight-Setup'
& powershell -NoProfile -ExecutionPolicy Bypass -File "$T\install.ps1" -Revert -Quiet
Start-Sleep 6
"---- checks"
"moonlight processes: " + ((Get-Process moonlight-shell, komorebi, yasb, whkd -ErrorAction SilentlyContinue | ForEach-Object Name) -join ',')
"taskbar visible: " + [bool](Get-Process explorer -ErrorAction SilentlyContinue)
"StuckRects3 byte8 (2 = always shown): " + (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3').Settings[8]
"light theme: " + ((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize').AppsUseLightTheme)
"wallpaper: " + (Get-ItemProperty 'HKCU:\Control Panel\Desktop').WallPaper
"Run key: " + [bool](Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name Moonlight -ErrorAction SilentlyContinue)
"PATH has Moonlight: " + ([Environment]::GetEnvironmentVariable('Path', 'User') -like '*Moonlight*')
"desktop items now: " + @(Get-ChildItem $desk -Force | Where-Object Name -ne 'desktop.ini').Count
"Moonlight data dir: " + (Test-Path "$env:LOCALAPPDATA\Moonlight") + "  program dir: " + (Test-Path "$env:LOCALAPPDATA\Programs\Moonlight")
"Apps entry: " + (Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Moonlight')
"HideIcons: " + (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced').HideIcons
"errors in log: " + ((Select-String -Path "$env:TEMP\moonlight-uninstall.log" -Pattern '^\[!!\]' | ForEach-Object Line) -join ' | ')
