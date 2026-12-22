$env:KOMOREBI_CONFIG_HOME = "$env:USERPROFILE\.config\komorebi"
$k = "$env:LOCALAPPDATA\Moonlight\bin\komorebi.exe"
$p = Start-Process $k -ArgumentList "--config `"$env:USERPROFILE\.config\komorebi\komorebi.json`"" -NoNewWindow -PassThru -RedirectStandardError "$env:TEMP\komo-err.txt" -RedirectStandardOutput "$env:TEMP\komo-out.txt"
Start-Sleep 6
"running: " + (-not $p.HasExited) + "  exit: " + $(if ($p.HasExited) { $p.ExitCode })
Get-Content "$env:TEMP\komo-out.txt", "$env:TEMP\komo-err.txt" -Tail 25
