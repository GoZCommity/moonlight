# Sets the wallpaper to a file (tests use it to put the user's wallpaper back). Run it in a real terminal.
param([Parameter(Mandatory)][string]$Path)
Add-Type -Namespace TT -Name WP -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint a, uint b, string c, uint f);'
"wallpaper restored: $([TT.WP]::SystemParametersInfo(20, 0, $Path, 3))  $Path"
