# Test helper: screenshot a region (default: primary monitor) to shots\<name>.png
param([string]$Name = 'shot', [int]$X = 0, [int]$Y = 0, [int]$W = 1920, [int]$H = 1080, [double]$Scale = 1)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace Snap -Name Dpi -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(System.IntPtr v);'
[Snap.Dpi]::SetProcessDpiAwarenessContext([IntPtr]-4) | Out-Null
$dir = Join-Path $PSScriptRoot 'shots'; New-Item -ItemType Directory -Force $dir | Out-Null
$bmp = New-Object Drawing.Bitmap $W, $H
$g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($X, $Y, 0, 0, $bmp.Size, [Drawing.CopyPixelOperation]::SourceCopy); $g.Dispose()
if ($Scale -ne 1) { $s = New-Object Drawing.Bitmap $bmp, ([int]($W * $Scale)), ([int]($H * $Scale)); $bmp.Dispose(); $bmp = $s }
$out = Join-Path $dir "$Name.png"; $bmp.Save($out); $bmp.Dispose(); $out

