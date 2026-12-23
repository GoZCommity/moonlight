# Builds the shareable Moonlight installer into .\dist:
#   Moonlight-Setup.exe         one file: unpacks itself, then Install / Update / Revert menu (Windows' own IExpress)
#   Moonlight-Setup.zip         same package (unzip, double-click "Install Moonlight.cmd"); also what the updater downloads
#   Moonlight-Setup.zip.sha256  checksum the updater verifies
# Publishing an update: bump VERSION, run this, then make a GitHub release tagged v<VERSION> with the zip + .sha256.
$ErrorActionPreference = 'Stop'
$P = $PSScriptRoot
$dist = Join-Path $P 'dist'
$stage = Join-Path $dist 'Moonlight'
$ver = (Get-Content (Join-Path $P 'VERSION') -Raw).Trim()

# fresh shell build
& (Join-Path $P 'shell\build.ps1') -Quiet
$newExe = Join-Path $P 'bin\moonlight-shell.new.exe'

Remove-Item $dist -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage | Out-Null
# dev-only and personal files stay out of the package
$skipDirs = '__pycache__', 'dist', 'old', 'shots', 'tests', '.git', 'webview'
$skipFiles = '*.log', 'build-installer.ps1', 'dev-run.ps1', 'snap.ps1', '*.new.exe', 'desktop-shot.png'
robocopy $P $stage /E /NFL /NDL /NJH /NJS /NP /XD @skipDirs /XF @skipFiles | Out-Null
if (Test-Path $newExe) { Copy-Item $newExe (Join-Path $stage 'bin\moonlight-shell.exe') -Force }

$utf8 = New-Object Text.UTF8Encoding $false
$homeFwd = $HOME -replace '\\', '/'
foreach ($f in 'fastfetch.jsonc') {
    $fp = Join-Path $stage $f; if (-not (Test-Path $fp)) { continue }
    $t = [IO.File]::ReadAllText($fp)
    $ic = [Text.RegularExpressions.RegexOptions]::IgnoreCase
    $t = [regex]::Replace($t, [regex]::Escape(($P -replace '\\', '\\')), '__MOONLIGHT_YAML__', $ic)
    $t = [regex]::Replace($t, [regex]::Escape($P), '__MOONLIGHT__', $ic)
    $t = [regex]::Replace($t, [regex]::Escape($homeFwd), '__HOME_FWD__', $ic)
    [IO.File]::WriteAllText($fp, $t, $utf8)
}
# update-source.json legitimately holds the public GitHub repo "owner/name" (owner may equal the Windows user); not a leak
$left = Get-ChildItem $stage -Recurse -File -Include *.ps1, *.py, *.yaml, *.json, *.jsonc, *.html, *.css, *.txt, *.cs, whkdrc |
    Where-Object { $_.Name -ne 'update-source.json' } | Select-String -SimpleMatch $env:USERNAME -List
if ($left) { throw "personal path left in: $($left.Path -join ', ')" }

[IO.File]::WriteAllText((Join-Path $stage 'Install Moonlight.cmd'), "@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0install.ps1`" -Menu`r`npause`r`n", [Text.Encoding]::ASCII)
[IO.File]::WriteAllText((Join-Path $stage 'README.txt'), @"
Moonlight $ver - a Hyprland-style desktop for Windows 10/11

Install / update / revert:  double-click "Install Moonlight.cmd" (or Moonlight-Setup.exe) and pick from the menu.
No admin and no Windows "Yes" prompts are needed.

Revert to normal Windows any time: Moonlight Settings > Revert to Windows, this installer's menu, or
Windows Settings > Apps > Moonlight > Uninstall. Your files and apps are never touched.

Keys: Super+Space launcher, Super+Enter terminal, Super+E files, Super+W browser, Super+Q close,
      Super+1..9 workspaces, Super+scroll workspaces, Super+drag move, Super+right-drag resize,
      Super+I settings, Super+Esc power, Super+/ every keybind.
"@, $utf8)

# zip + checksum
$zip = Join-Path $dist 'Moonlight-Setup.zip'
Compress-Archive -Path "$stage\*" -DestinationPath $zip -CompressionLevel Optimal
[IO.File]::WriteAllText("$zip.sha256", "$((Get-FileHash $zip -Algorithm SHA256).Hash)  Moonlight-Setup.zip`n", [Text.Encoding]::ASCII)

# one-file exe: IExpress unpacks moonlight.zip + setup.cmd to a temp folder, then runs setup.cmd
$x = Join-Path $dist 'ie'; New-Item -ItemType Directory -Force $x | Out-Null
$x = (New-Object -ComObject Scripting.FileSystemObject).GetFolder($x).ShortPath   # IExpress chokes on spaces in paths: use the 8.3 name
Copy-Item $zip (Join-Path $x 'moonlight.zip')
[IO.File]::WriteAllText((Join-Path $x 'setup.cmd'), @'
@echo off
title Moonlight Setup
set "T=%TEMP%\Moonlight-Setup"
rmdir /s /q "%T%" 2>nul
powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath '%~dp0moonlight.zip' -DestinationPath '%T%' -Force"
powershell -NoProfile -ExecutionPolicy Bypass -File "%T%\install.ps1" -Menu
pause
'@, [Text.Encoding]::ASCII)
$exe = Join-Path $x 'Moonlight-Setup.exe'
$sed = @"
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=0
HideExtractAnimation=1
UseLongFileName=1
InsideCompressed=0
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=N
InstallPrompt=
DisplayLicense=
FinishMessage=
TargetName=$exe
FriendlyName=Moonlight Setup
AppLaunched=cmd /c setup.cmd
PostInstallCmd=<None>
AdminQuietInstCmd=
UserQuietInstCmd=
SourceFiles=SourceFiles
[Strings]
FILE0="moonlight.zip"
FILE1="setup.cmd"
[SourceFiles]
SourceFiles0=$x\
[SourceFiles0]
%FILE0%=
%FILE1%=
"@
$sedPath = Join-Path $x 'moonlight.sed'
[IO.File]::WriteAllText($sedPath, $sed, [Text.Encoding]::ASCII)
$ie = Start-Process "$env:SystemRoot\System32\iexpress.exe" -ArgumentList "/N /Q $sedPath" -PassThru -WindowStyle Hidden; $ie.WaitForExit(300000) | Out-Null
if (Test-Path $exe) { Copy-Item $exe $dist; Remove-Item $x -Recurse -Force } else { Write-Warning "IExpress did not make the exe (files left in $x); the zip is still good. (Run this script from a normal PowerShell window.)" }
Get-ChildItem $dist -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
