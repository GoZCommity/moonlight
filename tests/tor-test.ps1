# Starts a throwaway Tor (user-level, temp folder) and reports how far it bootstraps in N seconds.
param([int]$Seconds = 45, [string]$Extra = '')
$tor = "$env:LOCALAPPDATA\Moonlight\bin\net\tor\tor.exe"
$d = Join-Path $env:TEMP ('tortest-' + [guid]::NewGuid().ToString('N').Substring(0, 6)); New-Item -ItemType Directory $d | Out-Null
$rc = Join-Path $d 'torrc'
"SocksPort 127.0.0.1:9240`nDataDirectory $d\data`nLog notice file $d\tor.log`nGeoIPFile $env:LOCALAPPDATA\Moonlight\bin\net\tor-data\tor\geoip`n$Extra" | Set-Content $rc
$p = Start-Process $tor -ArgumentList '-f', "`"$rc`"" -PassThru -WindowStyle Hidden
$last = ''
for ($i = 0; $i -lt $Seconds; $i++) { Start-Sleep 1; $b = Select-String "$d\tor.log" -Pattern 'Bootstrapped (\d+)%' -ErrorAction SilentlyContinue | Select-Object -Last 1; if ($b) { $last = $b.Line -replace '^.*\] ', ''; if ($b.Matches[0].Groups[1].Value -eq '100') { break } } }
"after $i s: $last"
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 1; Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue
