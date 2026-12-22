# Double-click handler for Linux package files (registered by pkg-assoc.ps1).
param([Parameter(Mandatory)][string]$Path)
$Host.UI.RawUI.WindowTitle = 'pkg: ' + (Split-Path $Path -Leaf)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
. "$PSScriptRoot\linuxpkg.ps1"
Open-LinuxPackage $Path
