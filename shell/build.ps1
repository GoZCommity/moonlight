# Builds bin\moonlight-shell.exe with the C# compiler that ships inside every Windows (.NET Framework 4.8). No SDK needed.
param([switch]$Quiet)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wm = "$env:WINDIR\System32\WinMetadata"
$final = Join-Path $root 'bin\moonlight-shell.exe'
$out = Join-Path $root 'bin\moonlight-shell.new.exe'   # the running shell keeps the real one locked: swap after build
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$refs = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'Microsoft.CSharp.dll', 'System.Data.dll', 'System.Runtime.dll' |
    ForEach-Object { "/r:$fw\$_" }
$refs += "/r:$wm\Windows.UI.winmd", "/r:$wm\Windows.Foundation.winmd", "/r:$wm\Windows.ApplicationModel.winmd", "/r:$wm\Windows.Media.winmd"
$src = Get-ChildItem $here -Filter *.cs | ForEach-Object FullName
$icon = Join-Path $root 'brand\moonlight-app.ico'
$args = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/debug-', "/out:$out", "/win32icon:$icon", '/nowarn:1591,618,649,169,414,219,162') + $refs + $src
$res = & "$fw\csc.exe" @args 2>&1
$errs = $res | Where-Object { $_ -match 'error' }
if ($LASTEXITCODE -ne 0 -or $errs) { $res | ForEach-Object { Write-Host $_ }; throw "build failed" }
if (-not $Quiet) { $res | Where-Object { $_ -match 'warning' } | Select-Object -First 10 | ForEach-Object { Write-Host $_ } }
try { Copy-Item $out $final -Force -ErrorAction Stop; Remove-Item $out; $out = $final } catch { Write-Host '[..] shell is running: new build waits in moonlight-shell.new.exe (dev-run swaps it in)' }
# Moonlight Net helper (runs elevated through its scheduled task: Ad Block + VPN switches)
$net = Join-Path $root 'net\NetHelper.cs'
$netExe = Join-Path $root 'bin\moonlight-net.exe'
if ((Test-Path $net) -and (-not (Test-Path $netExe) -or (Get-Item $net).LastWriteTime -gt (Get-Item $netExe).LastWriteTime)) {   # only when its source changed
    $nres = & "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /debug- "/out:$(Join-Path $root 'bin\moonlight-net.exe')" "/win32icon:$icon" "/r:$fw\System.Web.Extensions.dll" "/r:$fw\System.Core.dll" $net 2>&1
    if ($LASTEXITCODE -ne 0) { $nres | ForEach-Object { Write-Host $_ }; throw "net helper build failed" }
}
Write-Host "[ok] built $out ($([math]::Round((Get-Item $out).Length/1KB)) KB)"
