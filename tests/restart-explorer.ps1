Stop-Process -Name explorer -Force
Start-Sleep 3
if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer }
Start-Sleep 4
Add-Type -Namespace T3 -Name M -MemberDefinition '[DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint a, uint p, int[] r, uint f);'
$r = [int[]]::new(4); [T3.M]::SystemParametersInfo(0x30, 0, $r, 0) | Out-Null; "primary WA: " + ($r -join ',')
