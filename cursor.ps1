# Cursor themes, per-user (no admin).  cursor.ps1 -Theme Classic | Ice | Default
param([ValidateSet('Classic', 'Ice', 'Default')][string]$Theme = 'Classic')
$ErrorActionPreference = 'Stop'
$key = 'HKCU:\Control Panel\Cursors'
$roles = [ordered]@{ Arrow = 'Pointer.cur'; Help = 'Help.cur'; AppStarting = 'Work.ani'; Wait = 'Busy.ani'; Crosshair = 'Cross.cur'; precisionhair = 'Cross.cur'
    IBeam = 'Text.cur'; NWPen = 'Handwriting.cur'; No = 'Unavailable.cur'; SizeNS = 'Vert.cur'; SizeWE = 'Horz.cur'; SizeNWSE = 'Dgn1.cur'; SizeNESW = 'Dgn2.cur'
    SizeAll = 'Move.cur'; UpArrow = 'Alternate.cur'; Hand = 'Link.cur'; Pin = 'Pin.cur'; Person = 'Person.cur' }

if ($Theme -eq 'Default') {
    foreach ($r in $roles.Keys) { Set-ItemProperty $key $r '' }
    Set-ItemProperty $key '(default)' 'Windows Default'
} else {
    $name = "Bibata-Modern-$Theme"
    $dir = Join-Path $HOME ".local\share\icons\$name"
    if (-not (Test-Path (Join-Path $dir 'Pointer.cur'))) {
        $zip = Join-Path $env:TEMP "$name.zip"
        Invoke-WebRequest "https://github.com/ful1e5/Bibata_Cursor/releases/latest/download/$name-Windows.zip" -OutFile $zip -UseBasicParsing
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        New-Item -ItemType Directory -Force $dir | Out-Null
        $z = [IO.Compression.ZipFile]::OpenRead($zip)
        foreach ($e in $z.Entries | Where-Object { $_.FullName -like "$name-Regular-Windows/*" -and $_.Name -match '\.(cur|ani)$' }) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $dir $e.Name), $true)
        }
        $z.Dispose(); Remove-Item $zip -Force
    }
    foreach ($r in $roles.Keys) { Set-ItemProperty $key $r (Join-Path $dir $roles[$r]) -Type ExpandString }
    Set-ItemProperty $key '(default)' $name
    $all = ($roles.Values | ForEach-Object { Join-Path $dir $_ }) -join ','
    if (-not (Test-Path "$key\Schemes")) { New-Item "$key\Schemes" -Force | Out-Null }
    Set-ItemProperty "$key\Schemes" $name $all -Type ExpandString
    # 1 = a scheme of this user's (HKCU). Left at 2 (system) Windows looks the name up in HKLM, finds nothing and
    # flips back to its own arrow for a moment whenever it reloads cursors (settings changes, typing, DPI).
    Set-ItemProperty $key 'Scheme Source' 1 -Type DWord
}
Add-Type 'using System.Runtime.InteropServices; public class CUR{[DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint a,uint b,System.IntPtr c,uint d);}' -ErrorAction SilentlyContinue
[void][CUR]::SystemParametersInfo(0x57, 0, [IntPtr]::Zero, 3)   # SPI_SETCURSORS, save + broadcast
"cursor: $Theme"
