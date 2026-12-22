# Registers the .mlt file type for this user: double-click opens Moonlight, Explorer gets
# right-click > "Pack into .mlt" on files and folders, and New > "Moonlight file".   Undo: .\mlt-assoc.ps1 -Off
param([switch]$Off)
$cls = 'HKCU:\Software\Classes'
$prog = 'Moonlight.File'
$pack = 'MoonlightPack'
if ($Off) {
    if ((Get-ItemProperty "$cls\.mlt" -ErrorAction SilentlyContinue).'(default)' -eq $prog) { Remove-Item "$cls\.mlt" -Recurse -Force }
    Remove-Item "$cls\$prog" -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($k in "*\shell\$pack", "Directory\shell\$pack") { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree("Software\Classes\$k", $false) }
    '.mlt unregistered'; return
}
$pyw = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python313\pythonw.exe'
$mlt = Join-Path $PSScriptRoot 'mlt.py'
$icon = Join-Path $PSScriptRoot 'brand\moonlight-file.ico'
$appIcon = Join-Path $PSScriptRoot 'brand\moonlight.ico'

New-Item "$cls\$prog\shell\open\command" -Force | Out-Null
Set-ItemProperty "$cls\$prog" '(default)' 'Moonlight file'
Set-ItemProperty "$cls\$prog" 'FriendlyTypeName' 'Moonlight file'
Set-ItemProperty "$cls\$prog\shell\open" '(default)' 'Open in Moonlight'
Set-ItemProperty "$cls\$prog\shell\open\command" '(default)' "`"$pyw`" `"$mlt`" `"%1`""
New-Item "$cls\$prog\DefaultIcon" -Force | Out-Null
Set-ItemProperty "$cls\$prog\DefaultIcon" '(default)' "`"$icon`",0"

New-Item "$cls\.mlt\ShellNew" -Force | Out-Null
Set-ItemProperty "$cls\.mlt" '(default)' $prog
Set-ItemProperty "$cls\.mlt" 'Content Type' 'application/x-moonlight'
Set-ItemProperty "$cls\.mlt" 'PerceivedType' 'document'
New-ItemProperty "$cls\.mlt\ShellNew" 'NullFile' -Value '' -PropertyType String -Force | Out-Null
New-Item "$cls\.mlt\OpenWithProgids" -Force | Out-Null
New-ItemProperty "$cls\.mlt\OpenWithProgids" $prog -Value ([byte[]]@()) -PropertyType Binary -Force | Out-Null

foreach ($k in "*\shell\$pack", "Directory\shell\$pack") {   # '*' is literal here, so use .NET, not PowerShell paths
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("Software\Classes\$k")
    $key.SetValue('', 'Pack into .mlt'); $key.SetValue('Icon', "`"$appIcon`"")
    $cmd = $key.CreateSubKey('command'); $cmd.SetValue('', "`"$pyw`" `"$mlt`" --pack `"%1`""); $cmd.Close(); $key.Close()
}
Add-Type -Namespace M -Name Sh -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, int f, IntPtr a, IntPtr b);' -ErrorAction SilentlyContinue
[M.Sh]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
'.mlt registered: open in Moonlight, right-click > Pack into .mlt, New > Moonlight file'
