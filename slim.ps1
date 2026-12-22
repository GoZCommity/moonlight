# Slims out Windows' own window furniture that fights Moonlight's tiling (no admin, nothing restarts, safe in a game):
#  - Aero Snap: dragging a window to an edge no longer maximizes / half-snaps it (tiling places windows)
#  - the Snap Layouts pop-up on the maximize button and the "drag to top" snap bar
#  - Snap Assist (the "pick a window for the other half" overlay)
#  - Aero Shake (shaking a window minimizing every other one)
$adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
foreach ($n in 'EnableSnapAssistFlyout', 'EnableSnapBar', 'SnapAssist', 'SnapFill', 'JointResize') { Set-ItemProperty $adv $n 0 -Type DWord }
Set-ItemProperty $adv 'DisallowShaking' 1 -Type DWord
Set-ItemProperty 'HKCU:\Control Panel\Desktop' 'WindowArrangementActive' '0'
Add-Type -Namespace ML -Name Spi -MemberDefinition '[DllImport("user32.dll")] public static extern bool SystemParametersInfoW(uint a, uint b, System.IntPtr c, uint d);' -ErrorAction SilentlyContinue
[ML.Spi]::SystemParametersInfoW(0x0083, 0, [IntPtr]::Zero, 1) | Out-Null   # SPI_SETWINARRANGING off, live (no broadcast)
'slim: Windows snapping, snap layouts, snap assist and shake are off (Moonlight tiling handles windows)'
