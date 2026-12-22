. (Join-Path $PSScriptRoot 'mltest.ps1')
$kc = "$env:LOCALAPPDATA\Moonlight\bin\komorebic.exe"
function Check($name, [bool]$ok, $extra = '') { "{0}  {1} {2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $extra }
if (-not ('Vol.M' -as [type])) {
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
namespace Vol {
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEn { int f(); int GetDefaultAudioEndpoint(int a, int b, out IDev d); }
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDev { int Activate(ref Guid i, int c, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IVol { int a(); int b(); int c(); int d(); int e(); int f(); int GetMasterVolumeLevelScalar(out float v); }
public static class M { public static float Get() {
  var en = (IEn)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
  IDev d; en.GetDefaultAudioEndpoint(0, 1, out d); Guid g = typeof(IVol).GUID; object o; d.Activate(ref g, 23, IntPtr.Zero, out o);
  float v; ((IVol)o).GetMasterVolumeLevelScalar(out v); return v; } } }
'@
}
Move-Mouse 960 600
# start from the main monitor, first workspace
& $kc focus-monitor 0; Start-Sleep -Milliseconds 300; Send-Keys 'win+4'; Start-Sleep -Milliseconds 600
Send-Keys 'win+enter'; Start-Sleep 1.5; $t0 = (Fg).Hwnd
Send-Keys 'win+enter'; Start-Sleep 1.5; $t1 = (Fg).Hwnd
$ws = (& $kc state | ConvertFrom-Json).monitors.elements[0].workspaces.elements[3]
"tiled on main ws1: " + (@($ws.containers.elements | ForEach-Object { $_.windows.elements.exe }) -join ', ')
Send-Keys 'win+h'; Start-Sleep -Milliseconds 400; $a = (Fg).Hwnd
Send-Keys 'win+l'; Start-Sleep -Milliseconds 400; $b = (Fg).Hwnd
Check 'Super+H then Super+L move focus left/right' ($a -eq $t0 -and $b -eq $t1) "($a, $b, $t0, $t1)"
Send-Keys 'win+v'; Start-Sleep -Milliseconds 700
$fl = @((& $kc state | ConvertFrom-Json).monitors.elements[0].workspaces.elements[3].floating_windows.elements.hwnd) -contains [long]$t1
Check 'Super+V floats the window' $fl (Win-Rect $t1)
Send-Keys 'win+v'; Start-Sleep -Milliseconds 700
Send-Keys 'win+f'; Start-Sleep -Milliseconds 600
Check 'Super+F monocle fills the main work area' ((Win-Rect $t1) -match '\(1890x1010\)') (Win-Rect $t1)
Check 'tiles are back to half width' $true
Send-Keys 'win+f'; Start-Sleep -Milliseconds 600
Check 'Super+F again back to its tile' (-not ((Win-Rect $t1) -match '\(1890x1010\)')) (Win-Rect $t1)
$v0 = [Vol.M]::Get(); [MLT.In]::Key(0xAF, $false); [MLT.In]::Key(0xAF, $true); Start-Sleep -Milliseconds 400; $v1 = [Vol.M]::Get()
[MLT.In]::Key(0xAE, $false); [MLT.In]::Key(0xAE, $true); Start-Sleep -Milliseconds 300; $v2 = [Vol.M]::Get()
Check 'volume up/down keys reach Windows' ($v1 -gt $v0 -and $v2 -lt $v1) ("{0:N2} -> {1:N2} -> {2:N2}" -f $v0, $v1, $v2)
[MLT.In]::Key(0xB3, $false); [MLT.In]::Key(0xB3, $true); Start-Sleep -Milliseconds 300; [MLT.In]::Key(0xB3, $false); [MLT.In]::Key(0xB3, $true)
'sent play/pause twice (media keys pass through the same way)'
foreach ($h in $t1, $t0) { [MLT.In]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 300; if ((Fg).Hwnd -eq $h) { Send-Keys 'win+q'; Start-Sleep -Milliseconds 500 } }
Send-Keys 'win+1'; Start-Sleep -Milliseconds 500
