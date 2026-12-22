$fg = Add-Type -MemberDefinition '[DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(System.IntPtr h, out int p);' -Name F -Namespace X -PassThru
$p = 0; [void]$fg::GetWindowThreadProcessId($fg::GetForegroundWindow(), [ref]$p)
if ((Get-Process -Id $p -ErrorAction SilentlyContinue).ProcessName -like 'Roblox*') { 'Roblox in front: not deploying'; exit 1 }
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
& "$here\..\migrate-26.ps1"
& "$here\deploy.ps1"
'deploy-26 done'
