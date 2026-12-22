# "Moonlight" logo: a crescent moon with three four-pointed sparkle stars sitting in its curve.
# Outputs to .\brand: moonlight.svg, moonlight-<size>.png, moonlight-app-256.png, moonlight-app.ico, moonlight.ico, moonlight.txt (fastfetch)
Add-Type -AssemblyName System.Drawing
$Out = Join-Path $PSScriptRoot 'brand'; New-Item -ItemType Directory -Force $Out | Out-Null
Get-ChildItem $Out | Where-Object { $_.Name -notlike 'moonlight*' } | Remove-Item -Force

# ---- geometry, 512 x 512 box ----
$MoonGeo = @{ MoonX = 232; MoonY = 282; MoonR = 196        # the full moon disc
        CutX = 318; CutY = 206; CutR = 166             # the disc taken away -> crescent
        # stars: x, y, radius, layer (1 = bright, 2 = dim)
        Stars = @(@(352, 190, 78, 1), @(458, 296, 34, 2), @(284, 82, 30, 2)) }

function Add-Sparkle($path, [double]$cx, [double]$cy, [double]$r) {
    # four points joined by inward curves (a classic sparkle). Pinch controls how thin the arms are.
    $a = $r * 0.16
    $pts = @(@($cx, ($cy - $r)), @(($cx + $r), $cy), @($cx, ($cy + $r)), @(($cx - $r), $cy))
    $ctl = @(@(($cx + $a), ($cy - $a)), @(($cx + $a), ($cy + $a)), @(($cx - $a), ($cy + $a)), @(($cx - $a), ($cy - $a)))
    $path.StartFigure()
    for ($i = 0; $i -lt 4; $i++) {
        $p0 = $pts[$i]; $p1 = $pts[($i + 1) % 4]; $c = $ctl[$i]
        $path.AddBezier([float]$p0[0], [float]$p0[1], [float]$c[0], [float]$c[1], [float]$c[0], [float]$c[1], [float]$p1[0], [float]$p1[1])
    }
    $path.CloseFigure()
}

# main = crescent + bright star, dim = small stars. boost grows the stars for tiny sizes; -NoRing drops the dim stars.
function Render-Mark([int]$size, $main, $dim, [double]$pad = 0.0, [double]$boost = 1.0, [switch]$NoRing) {
    $hi = $size * 4; $s = $hi * (1 - 2 * $pad) / 512; $o = $hi * $pad
    $bmp = New-Object Drawing.Bitmap $hi, $hi; $gr = [Drawing.Graphics]::FromImage($bmp); $gr.Clear([Drawing.Color]::Transparent)
    $gr.SmoothingMode = 'AntiAlias'
    $X = { param($v) [float]($o + $v * $s) }
    $moon = New-Object Drawing.Drawing2D.GraphicsPath
    $moon.AddEllipse((& $X ($MoonGeo.MoonX - $MoonGeo.MoonR)), (& $X ($MoonGeo.MoonY - $MoonGeo.MoonR)), [float](2 * $MoonGeo.MoonR * $s), [float](2 * $MoonGeo.MoonR * $s))
    $cut = New-Object Drawing.Drawing2D.GraphicsPath
    $cut.AddEllipse((& $X ($MoonGeo.CutX - $MoonGeo.CutR)), (& $X ($MoonGeo.CutY - $MoonGeo.CutR)), [float](2 * $MoonGeo.CutR * $s), [float](2 * $MoonGeo.CutR * $s))
    $reg = New-Object Drawing.Region $moon; $reg.Exclude($cut)
    $gr.FillRegion((New-Object Drawing.SolidBrush $main), $reg); $reg.Dispose()
    foreach ($st in $MoonGeo.Stars) {
        if ($NoRing -and $st[3] -eq 2) { continue }
        $p = New-Object Drawing.Drawing2D.GraphicsPath
        Add-Sparkle $p (& $X $st[0]) (& $X $st[1]) ($st[2] * $s * $(if ($st[3] -eq 1) { [Math]::Min($boost, 1.35) } else { $boost }))
        $gr.FillPath((New-Object Drawing.SolidBrush $(if ($st[3] -eq 1) { $main } else { $dim })), $p)
    }
    $gr.Dispose()
    $small = New-Object Drawing.Bitmap $size, $size
    $sg = [Drawing.Graphics]::FromImage($small); $sg.InterpolationMode = 'HighQualityBicubic'; $sg.PixelOffsetMode = 'HighQuality'
    $sg.DrawImage($bmp, 0, 0, $size, $size); $sg.Dispose(); $bmp.Dispose(); $small
}

function Render-AppIcon([int]$size) {   # mark on a rounded black tile with a hairline border
    $b = New-Object Drawing.Bitmap $size, $size; $gr = [Drawing.Graphics]::FromImage($b); $gr.SmoothingMode = 'AntiAlias'
    $r = [Math]::Max(2, $size * 0.24); $w = $size - 1
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc(0, 0, $r, $r, 180, 90); $p.AddArc($w - $r, 0, $r, $r, 270, 90); $p.AddArc($w - $r, $w - $r, $r, $r, 0, 90); $p.AddArc(0, $w - $r, $r, $r, 90, 90); $p.CloseFigure()
    $lg = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.Rectangle 0, 0, $size, $size)), ([Drawing.Color]::FromArgb(255, 26, 26, 26)), ([Drawing.Color]::FromArgb(255, 6, 6, 6)), 90.0
    $gr.FillPath($lg, $p)
    if ($size -ge 32) { $gr.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 50, 50, 50)), ([Math]::Max(1, $size / 128))), $p) }
    $boost = if ($size -le 24) { 1.4 } elseif ($size -le 48) { 1.2 } else { 1.0 }
    $m = Render-Mark $size ([Drawing.Color]::FromArgb(255, 245, 245, 245)) ([Drawing.Color]::FromArgb(255, 150, 150, 150)) 0.15 $boost -NoRing:($size -le 24)
    $gr.DrawImage($m, 0, 0, $size, $size); $m.Dispose(); $gr.Dispose(); $b
}

function Save-Ico($bitmaps, $file) {   # PNG-compressed ICO (Vista+)
    $pngs = foreach ($bm in $bitmaps) { $ms = New-Object IO.MemoryStream; $bm.Save($ms, [Drawing.Imaging.ImageFormat]::Png); , $ms.ToArray() }
    $fs = [IO.File]::Create($file); $w = New-Object IO.BinaryWriter $fs
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$bitmaps.Count)
    $off = 6 + 16 * $bitmaps.Count
    for ($i = 0; $i -lt $bitmaps.Count; $i++) {
        $sz = $bitmaps[$i].Width; $b8 = if ($sz -ge 256) { 0 } else { $sz }
        $w.Write([byte]$b8); $w.Write([byte]$b8); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$off); $off += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $w.Write($p) }
    $w.Close()
}

function Render-FileIcon([int]$size) {   # .mlt files: a dark page with a folded corner and the moon on it
    $b = New-Object Drawing.Bitmap $size, $size; $gr = [Drawing.Graphics]::FromImage($b); $gr.SmoothingMode = 'AntiAlias'
    $l = $size * 0.16; $r = $size * 0.84; $t = $size * 0.04; $bt = $size * 0.96; $fold = $size * 0.22; $rad = [Math]::Max(1.5, $size * 0.06)
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddLine([float]($l + $rad), [float]$t, [float]($r - $fold), [float]$t)
    $p.AddLine([float]($r - $fold), [float]$t, [float]$r, [float]($t + $fold))
    $p.AddLine([float]$r, [float]($t + $fold), [float]$r, [float]($bt - $rad))
    $p.AddArc([float]($r - 2 * $rad), [float]($bt - 2 * $rad), [float](2 * $rad), [float](2 * $rad), 0, 90)
    $p.AddArc([float]$l, [float]($bt - 2 * $rad), [float](2 * $rad), [float](2 * $rad), 90, 90)
    $p.AddArc([float]$l, [float]$t, [float](2 * $rad), [float](2 * $rad), 180, 90)
    $p.CloseFigure()
    $lg = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.Rectangle 0, 0, $size, $size)), ([Drawing.Color]::FromArgb(255, 30, 30, 30)), ([Drawing.Color]::FromArgb(255, 8, 8, 8)), 90.0
    $gr.FillPath($lg, $p)
    $gr.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 70, 70, 70)), ([Math]::Max(1, $size / 96))), $p)
    $dog = New-Object Drawing.Drawing2D.GraphicsPath
    $dog.AddPolygon(@((New-Object Drawing.PointF ([float]($r - $fold)), ([float]$t)), (New-Object Drawing.PointF ([float]($r - $fold)), ([float]($t + $fold))), (New-Object Drawing.PointF ([float]$r), ([float]($t + $fold)))))
    $gr.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 90, 90, 90))), $dog)
    $ms = [int]($size * 0.62)
    $m = Render-Mark $ms ([Drawing.Color]::FromArgb(255, 245, 245, 245)) ([Drawing.Color]::FromArgb(255, 150, 150, 150)) 0.0 $(if ($size -le 32) { 1.4 } else { 1.0 }) -NoRing:($size -le 24)
    $gr.DrawImage($m, [int](($size - $ms) / 2), [int]($size * 0.30), $ms, $ms); $m.Dispose(); $gr.Dispose(); $b
}

$white = [Drawing.Color]::FromArgb(255, 242, 242, 242); $grey = [Drawing.Color]::FromArgb(255, 150, 150, 150)
$fi = foreach ($sz in 256, 128, 64, 48, 32, 24, 16) { Render-FileIcon $sz }
$fi[0].Save("$Out\moonlight-file-256.png")
Save-Ico $fi "$Out\moonlight-file.ico"
foreach ($sz in 1024, 512, 256) { $m = Render-Mark $sz $white $grey; $m.Save("$Out\moonlight-$sz.png"); $m.Dispose() }
$tiles = foreach ($sz in 256, 128, 64, 48, 32, 24, 16) { Render-AppIcon $sz }
$tiles[0].Save("$Out\moonlight-app-256.png")
Save-Ico $tiles "$Out\moonlight-app.ico"
$marks = foreach ($sz in 256, 64, 48, 32, 16) { Render-Mark $sz $white $grey 0.02 $(if ($sz -le 32) { 1.4 } else { 1.0 }) -NoRing:($sz -le 16) }
Save-Ico $marks "$Out\moonlight.ico"

# ---- SVG (same geometry) ----
function F($v) { [Math]::Round([double]$v, 2).ToString([Globalization.CultureInfo]::InvariantCulture) }
function SparklePath($cx, $cy, $r) {
    $a = $r * 0.16
    "M$(F $cx) $(F ($cy - $r)) Q$(F ($cx + $a)) $(F ($cy - $a)) $(F ($cx + $r)) $(F $cy) Q$(F ($cx + $a)) $(F ($cy + $a)) $(F $cx) $(F ($cy + $r)) Q$(F ($cx - $a)) $(F ($cy + $a)) $(F ($cx - $r)) $(F $cy) Q$(F ($cx - $a)) $(F ($cy - $a)) $(F $cx) $(F ($cy - $r))Z"
}
$stars = ($MoonGeo.Stars | ForEach-Object { "<path fill='$(if ($_[3] -eq 1) { '#f2f2f2' } else { '#969696' })' d='$(SparklePath $_[0] $_[1] $_[2])'/>" }) -join "`n  "
$svg = @"
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512">
  <defs><mask id="c"><rect width="512" height="512" fill="#fff"/><circle cx="$($MoonGeo.CutX)" cy="$($MoonGeo.CutY)" r="$($MoonGeo.CutR)" fill="#000"/></mask></defs>
  <circle cx="$($MoonGeo.MoonX)" cy="$($MoonGeo.MoonY)" r="$($MoonGeo.MoonR)" fill="#f2f2f2" mask="url(#c)"/>
  $stars
</svg>
"@
Set-Content "$Out\moonlight.svg" $svg -Encoding ascii

# ---- ASCII for fastfetch: half blocks; moon + big star = $1 (white), small stars = $2 (grey) ----
$cols = 40
$l1 = Render-Mark $cols ([Drawing.Color]::White) ([Drawing.Color]::Transparent) 0.0 1.25
$l2 = Render-Mark $cols ([Drawing.Color]::Transparent) ([Drawing.Color]::White) 0.0 1.25
$up = [char]0x2580; $dn = [char]0x2584; $full = [char]0x2588
$lines = New-Object Collections.Generic.List[string]
for ($y = 0; $y -lt $cols; $y += 2) {
    $sb = New-Object Text.StringBuilder; $cur = ''
    for ($x = 0; $x -lt $cols; $x++) {
        $at = $l1.GetPixel($x, $y).A -gt 100; $ab = ($y + 1 -lt $cols) -and $l1.GetPixel($x, $y + 1).A -gt 100
        $rt = $l2.GetPixel($x, $y).A -gt 90; $rb = ($y + 1 -lt $cols) -and $l2.GetPixel($x, $y + 1).A -gt 90
        $t = $at -or $rt; $bt = $ab -or $rb
        $ch = if ($t -and $bt) { $full } elseif ($t) { $up } elseif ($bt) { $dn } else { ' ' }
        $col = if ($at -or $ab) { '$1' } else { '$2' }
        if ($ch -ne ' ' -and $col -ne $cur) { [void]$sb.Append($col); $cur = $col }
        [void]$sb.Append($ch)
    }
    $lines.Add($sb.ToString().TrimEnd())
}
while ($lines.Count -and -not $lines[$lines.Count - 1].Trim()) { $lines.RemoveAt($lines.Count - 1) }
[IO.File]::WriteAllLines("$Out\moonlight.txt", $lines, (New-Object Text.UTF8Encoding $false))
$l1.Dispose(); $l2.Dispose()
"logo written to $Out"
Get-Content "$Out\moonlight.txt" -Encoding utf8
