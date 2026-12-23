$dst = "$env:LOCALAPPDATA\Programs\Moonlight"
& "$dst\bin\moonlight-shell.exe" stop-keep
Start-Sleep 2
Get-Process moonlight-shell -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item "$env:LOCALAPPDATA\Moonlight\tiler-state.json" -Force -ErrorAction SilentlyContinue
Start-Sleep 1
Start-Process "$dst\bin\moonlight-shell.exe"
Start-Sleep 4
"reset done; moonlight-shell: " + ((Get-Process moonlight-shell -ErrorAction SilentlyContinue).Id)
