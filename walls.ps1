# Generates a set of 4K monochrome wallpapers into Pictures\Wallpapers.
# Usage: .\walls.ps1            (all)   |   .\walls.ps1 -Only eclipse,dots
param([string[]]$Only)
Add-Type -AssemblyName System.Drawing
$W = 3840; $H = 2160
$OutDir = "$env:USERPROFILE\Pictures\Wallpapers"
New-Item -ItemType Directory -Force $OutDir | Out-Null

$fc = New-Object Drawing.Text.PrivateFontCollection
$fc.AddFontFile("$env:LOCALAPPDATA\Microsoft\Windows\Fonts\JetBrainsMonoNerdFont-Regular.ttf")
$fam = $fc.Families[0]
function C($a, $v) { [Drawing.Color]::FromArgb($a, $v, $v, $v) }

# shared film-grain tile
$rnd = New-Object Random 11
$noise = New-Object Drawing.Bitmap 256, 256
for ($y = 0; $y -lt 256; $y++) { for ($x = 0; $x -lt 256; $x++) { $v = $rnd.Next(0, 256); $noise.SetPixel($x, $y, (C 8 $v)) } }
$grain = New-Object Drawing.TextureBrush $noise

function New-Canvas([int]$bg) {
    $b = New-Object Drawing.Bitmap $W, $H
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'
    $g.Clear((C 255 $bg)); return $b, $g
}
function Glow($g, $cx, $cy, $rx, $ry, $inner, $outer) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath; $p.AddEllipse($cx - $rx, $cy - $ry, 2 * $rx, 2 * $ry)
    $pg = New-Object Drawing.Drawing2D.PathGradientBrush $p
    $pg.CenterColor = $inner; $pg.SurroundColors = @($outer); $pg.CenterPoint = New-Object Drawing.PointF $cx, $cy
    $g.FillPath($pg, $p); $pg.Dispose(); $p.Dispose()
}
function Glyph($g, [string]$ch, $size, $cx, $cy, $brush) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $p.AddString($ch, $fam, 0, $size, (New-Object Drawing.PointF $cx, $cy), $sf)
    $g.FillPath($brush, $p); return $p
}
function Text($g, [string]$s, $size, $cx, $cy, $col) {
    $f = New-Object Drawing.Font $fam, $size, ([Drawing.GraphicsUnit]::Pixel)
    $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $g.DrawString($s, $f, (New-Object Drawing.SolidBrush $col), $cx, $cy, $sf); $f.Dispose()
}
function Save($b, $g, $name) {
    $g.FillRectangle($grain, 0, 0, $W, $H); $g.Dispose()
    $out = Join-Path $OutDir "$name.png"; $b.Save($out, [Drawing.Imaging.ImageFormat]::Png)
    Save-Thumb $b $name; $b.Dispose(); "made $out"
}
function Save-Thumb($img, $name) {   # small preview for the settings app
    $td = Join-Path $OutDir '.thumbs'; New-Item -ItemType Directory -Force $td | Out-Null
    (Get-Item $td -Force).Attributes = 'Hidden,Directory'
    $t = New-Object Drawing.Bitmap 480, 270; $tg = [Drawing.Graphics]::FromImage($t); $tg.InterpolationMode = 'HighQualityBicubic'
    $tg.DrawImage($img, 0, 0, 480, 270); $tg.Dispose(); $t.Save((Join-Path $td "$name.png")); $t.Dispose()
}
function Want($n) { -not $Only -or $Only -contains $n }
$cx = $W / 2; $cy = $H / 2

# 1. eclipse: black disc with a soft corona
if (Want 'eclipse') {
    $b, $g = New-Canvas 2
    Glow $g $cx $cy 1500 1500 (C 255 46) (C 255 2)
    Glow $g $cx $cy 640 640 (C 255 210) (C 0 2)
    $g.FillEllipse((New-Object Drawing.SolidBrush (C 255 2)), $cx - 430, $cy - 430, 860, 860)
    $g.DrawEllipse((New-Object Drawing.Pen (C 120 255), 2), $cx - 431, $cy - 431, 862, 862)
    Save $b $g 'eclipse'
}

# 3b. moonlight: the project's own logo, lit softly
if ((Want 'moonlight') -and (Test-Path "$PSScriptRoot\brand\moonlight-1024.png")) {
    $b, $g = New-Canvas 4
    Glow $g $cx ($cy - 40) 1700 1150 (C 255 30) (C 255 4)
    $logo = [Drawing.Image]::FromFile("$PSScriptRoot\brand\moonlight-1024.png")
    $g.DrawImage($logo, [int]($cx - 470), [int]($cy - 520), 940, 940); $logo.Dispose()
    Text $g 'm o o n l i g h t' 40 $cx ($cy + 520) (C 120 200)
    Save $b $g 'moonlight'
}

# 3c. lockscreen: night sky with scattered sparkle stars and the moon low in the frame (clock sits at the top)
if ((Want 'lockscreen') -and (Test-Path "$PSScriptRoot\brand\moonlight-1024.png")) {
    $b, $g = New-Canvas 2
    $sky = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.Rectangle 0, 0, $W, $H)), (C 255 1), (C 255 16), 90.0
    $g.FillRectangle($sky, 0, 0, $W, $H)
    Glow $g $cx ($H * 0.68) 1500 900 (C 255 26) (C 0 2)
    $rs = New-Object Random 42
    for ($i = 0; $i -lt 420; $i++) {   # faint star field
        $x = $rs.Next(0, $W); $y = $rs.Next(0, [int]($H * 0.9)); $s = $rs.NextDouble() * 2.6 + 0.8
        $g.FillEllipse((New-Object Drawing.SolidBrush (C ($rs.Next(30, 150)) 255)), [float]$x, [float]$y, [float]$s, [float]$s)
    }
    function Sparkle($x, $y, $r, $a) {   # four-point star, same shape as the logo's
        $k = $r * 0.16; $p = New-Object Drawing.Drawing2D.GraphicsPath
        $pts = @(@($x, ($y - $r)), @(($x + $r), $y), @($x, ($y + $r)), @(($x - $r), $y)); $cs = @(@(($x + $k), ($y - $k)), @(($x + $k), ($y + $k)), @(($x - $k), ($y + $k)), @(($x - $k), ($y - $k)))
        for ($i = 0; $i -lt 4; $i++) { $p0 = $pts[$i]; $p1 = $pts[($i + 1) % 4]; $c = $cs[$i]; $p.AddBezier([float]$p0[0], [float]$p0[1], [float]$c[0], [float]$c[1], [float]$c[0], [float]$c[1], [float]$p1[0], [float]$p1[1]) }
        $g.FillPath((New-Object Drawing.SolidBrush (C $a 240)), $p)
    }
    foreach ($s in @(@(0.12, 0.22, 26, 170), @(0.84, 0.16, 34, 190), @(0.71, 0.42, 16, 140), @(0.26, 0.55, 20, 150), @(0.93, 0.6, 14, 120), @(0.05, 0.74, 18, 130), @(0.42, 0.12, 12, 110))) {
        Sparkle ($W * $s[0]) ($H * $s[1]) $s[2] $s[3]
    }
    $logo = [Drawing.Image]::FromFile("$PSScriptRoot\brand\moonlight-1024.png")
    $g.DrawImage($logo, [int]($cx - 300), [int]($H * 0.52), 600, 600); $logo.Dispose()
    Text $g 'm o o n l i g h t' 34 $cx ($H * 0.52 + 640) (C 110 200)
    Save $b $g 'lockscreen'
}

# 4. dots: dot grid fading out from the center
if (Want 'dots') {
    $b, $g = New-Canvas 4
    Glow $g $cx $cy 2200 1400 (C 255 18) (C 255 4)
    $step = 54; $maxd = [Math]::Sqrt($cx * $cx + $cy * $cy)
    for ($y = $step / 2; $y -lt $H; $y += $step) { for ($x = $step / 2; $x -lt $W; $x += $step) {
        $d = [Math]::Sqrt(($x - $cx) * ($x - $cx) + ($y - $cy) * ($y - $cy)) / $maxd
        $a = [int][Math]::Max(22, 230 * (1 - $d) * (1 - $d))
        $g.FillEllipse((New-Object Drawing.SolidBrush (C $a 255)), $x - 3.5, $y - 3.5, 7, 7) } }
    Save $b $g 'dots'
}

# 5. dunes: layered sine hills, dark to light toward the front
if (Want 'dunes') {
    $b, $g = New-Canvas 3
    $sky = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.Rectangle 0, 0, $W, $H)), (C 255 2), (C 255 30), 90.0
    $g.FillRectangle($sky, 0, 0, $W, $H)
    Glow $g ($W * 0.68) ($H * 0.36) 260 260 (C 255 220) (C 0 30)
    $layers = @(@(0.52, 90, 0.0011, 0.3, 26), @(0.60, 110, 0.0008, 1.7, 18), @(0.69, 130, 0.0013, 2.9, 12), @(0.79, 120, 0.0009, 4.4, 7), @(0.90, 90, 0.0012, 5.6, 3))
    foreach ($L in $layers) {
        $pts = New-Object 'Collections.Generic.List[Drawing.PointF]'
        for ($x = 0; $x -le $W; $x += 12) {
            $yy = $H * $L[0] + $L[1] * [Math]::Sin($x * $L[2] + $L[3]) + $L[1] * 0.4 * [Math]::Sin($x * $L[2] * 2.3 + $L[3] * 1.7)
            $pts.Add((New-Object Drawing.PointF $x, $yy))
        }
        $pts.Add((New-Object Drawing.PointF $W, $H)); $pts.Add((New-Object Drawing.PointF 0, $H))
        $g.FillPolygon((New-Object Drawing.SolidBrush (C 255 $L[4])), $pts.ToArray())
        $edge = $pts.GetRange(0, $pts.Count - 2).ToArray()
        $g.DrawLines((New-Object Drawing.Pen (C 40 255), 1.2), $edge)
    }
    Save $b $g 'dunes'
}

# 6. horizon: a single bright line with glow, like a terminal boot screen
if (Want 'horizon') {
    $b, $g = New-Canvas 2
    $hy = $H * 0.62
    Glow $g $cx $hy 2600 380 (C 255 44) (C 255 2)
    $lg = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.Rectangle 0, 0, $W, 4)), (C 0 255), (C 0 255), 0.0
    $blend = New-Object Drawing.Drawing2D.ColorBlend 3
    $blend.Colors = @((C 0 255), (C 240 255), (C 0 255)); $blend.Positions = @(0.0, 0.5, 1.0); $lg.InterpolationColors = $blend
    $g.FillRectangle($lg, 0, $hy - 1, $W, 3)
    Text $g ([string][char]0x276F + ' _') 64 $cx ($hy - 160) (C 150 220)
    Save $b $g 'horizon'
}

# 7. slate: plain diagonal gradient, for people who want nothing
if (Want 'slate') {
    $b, $g = New-Canvas 0
    $lg = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.Rectangle 0, 0, $W, $H)), (C 255 24), (C 255 3), 35.0
    $g.FillRectangle($lg, 0, 0, $W, $H)
    Save $b $g 'slate'
}

# keep the original rings wallpaper in the collection too
$rings = "$env:USERPROFILE\Pictures\mono-rings.png"
if (Test-Path $rings) {
    Copy-Item $rings (Join-Path $OutDir 'rings.png') -Force
    $ri = [Drawing.Image]::FromFile($rings); Save-Thumb $ri 'rings'; $ri.Dispose()
}
$noise.Dispose()
