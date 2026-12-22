# Generates a 4K monochrome wallpaper (soft glow, thin rings, film grain) and applies it.
Add-Type -AssemblyName System.Drawing
$W = 3840; $H = 2160
$CY = [int]($H * 0.36)   # ring centre: upper third
$bmp = New-Object Drawing.Bitmap $W, $H
$g = [Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'
$g.Clear([Drawing.Color]::FromArgb(255, 4, 4, 4))

# soft radial glow, slightly above center
$path = New-Object Drawing.Drawing2D.GraphicsPath
$path.AddEllipse(($W / 2 - 1900), ($CY - 1230), 3800, 2700)
$pg = New-Object Drawing.Drawing2D.PathGradientBrush $path
$pg.CenterColor = [Drawing.Color]::FromArgb(255, 30, 30, 30)
$pg.SurroundColors = @([Drawing.Color]::FromArgb(255, 4, 4, 4))
$pg.CenterPoint = New-Object Drawing.PointF ($W / 2), $CY
$g.FillPath($pg, $path)

# thin concentric rings
foreach ($r in 360, 520, 760, 1080) {
    $a = [int](34 - $r / 50)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb([Math]::Max($a, 8), 255, 255, 255)), 1.5
    $g.DrawEllipse($pen, ($W / 2 - $r), ($CY - $r), 2 * $r, 2 * $r)
}
# small bright dot at center
$g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(200, 235, 235, 235))), ($W / 2 - 5), ($CY - 5), 10, 10)
# film grain: tile a small random noise texture over everything
$rnd = New-Object Random 7
$noise = New-Object Drawing.Bitmap 256, 256
for ($y = 0; $y -lt 256; $y++) { for ($x = 0; $x -lt 256; $x++) {
    $v = $rnd.Next(0, 256); $noise.SetPixel($x, $y, [Drawing.Color]::FromArgb(9, $v, $v, $v)) } }
$g.FillRectangle((New-Object Drawing.TextureBrush $noise), 0, 0, $W, $H)
$g.Dispose(); $noise.Dispose()

$out = "$env:USERPROFILE\Pictures\mono-rings.png"
$bmp.Save($out, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
Set-ItemProperty 'HKCU:\Control Panel\Desktop' WallpaperStyle '10'; Set-ItemProperty 'HKCU:\Control Panel\Desktop' TileWallpaper '0'
Add-Type 'using System.Runtime.InteropServices; public class WPR{[DllImport("user32.dll",CharSet=CharSet.Auto)] public static extern int SystemParametersInfo(int a,int b,string c,int d);}'
[void][WPR]::SystemParametersInfo(20, 0, $out, 3)
"wallpaper: $out"
