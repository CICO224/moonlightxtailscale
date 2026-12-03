# Generates src\MoonlightTailscale\app.ico (multi-size, PNG-encoded) using System.Drawing.
# Windows 11 (Fluent) style: a soft 3D monitor with a blue accent screen, a play button and a crescent moon.
# Small sizes are drawn simplified (no moon, no shadow) so they stay crisp in the tray and title bar.
param(
    [string]$Out = (Join-Path $PSScriptRoot '..\src\MoonlightTailscale\app.ico'),
    [string]$Preview   # optional: also write a PNG sheet of every size on light and dark backgrounds
)
Add-Type -AssemblyName System.Drawing
$C = [System.Drawing.Color]

function RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
    if ($d -lt 1) { $p.AddRectangle((New-Object System.Drawing.RectangleF $x, $y, $w, $h)); return , $p }
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return , $p
}

function Grad([single]$x, [single]$y, [single]$w, [single]$h, $from, $to, [single]$angle = 90) {
    $rect = New-Object System.Drawing.RectangleF $x, $y, ([Math]::Max(1, $w)), ([Math]::Max(1, $h))
    return New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $from, $to, $angle
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear($C::Transparent)
    $k = $size / 256.0
    $small = $size -le 24
    function S([double]$v) { [single]($v * $k) }

    # Layout on a 256 grid. Small sizes use a taller screen and a thicker stand.
    if ($small) { $mx = 8; $my = 30; $mw = 240; $mh = 162; $bez = 14; $neckW = 44; $baseW = 132; $baseH = 26 }
    else        { $mx = 14; $my = 32; $mw = 228; $mh = 156; $bez = 12; $neckW = 36; $baseW = 116; $baseH = 18 }
    $neckY = $my + $mh - 4; $baseY = 218

    # Soft shadow on the "desk".
    if ($size -ge 48) {
        $sh = New-Object System.Drawing.Drawing2D.GraphicsPath
        $sh.AddEllipse((S 52), (S 222), (S 152), (S 26))
        $pg = New-Object System.Drawing.Drawing2D.PathGradientBrush $sh
        $pg.CenterColor = $C::FromArgb(70, 0, 0, 0); $pg.SurroundColors = @($C::FromArgb(0, 0, 0, 0))
        $g.FillPath($pg, $sh)
    }

    # Stand: neck + base, light metal.
    $metal = Grad (S 0) (S $neckY) (S 256) (S ($baseY + $baseH - $neckY)) ($C::FromArgb(255, 200, 206, 214)) ($C::FromArgb(255, 132, 141, 153)) 90
    $g.FillRectangle($metal, (S (128 - $neckW / 2)), (S $neckY), (S $neckW), (S ($baseY - $neckY + 2)))
    $g.FillPath($metal, (RoundRect (S (128 - $baseW / 2)) (S $baseY) (S $baseW) (S $baseH) (S ($baseH / 2))))

    # Monitor body: dark graphite with a subtle top highlight.
    $body = RoundRect (S $mx) (S $my) (S $mw) (S $mh) (S 20)
    $g.FillPath((Grad (S $mx) (S $my) (S $mw) (S $mh) ($C::FromArgb(255, 72, 78, 90)) ($C::FromArgb(255, 30, 33, 40)) 90), $body)
    if (-not $small) {
        $pen = New-Object System.Drawing.Pen ($C::FromArgb(90, 255, 255, 255)), ([single][Math]::Max(1, 2 * $k))
        $g.DrawPath($pen, (RoundRect (S ($mx + 1)) (S ($my + 1)) (S ($mw - 2)) (S ($mh - 2)) (S 19)))
    }

    # Screen: Windows 11 accent blue with a soft bloom.
    $sx = $mx + $bez; $sy = $my + $bez; $sw = $mw - 2 * $bez; $shh = $mh - 2 * $bez
    $screen = RoundRect (S $sx) (S $sy) (S $sw) (S $shh) (S 9)
    $g.FillPath((Grad (S $sx) (S $sy) (S $sw) (S $shh) ($C::FromArgb(255, 0, 95, 184)) ($C::FromArgb(255, 76, 194, 255)) 315), $screen)
    if (-not $small) {
        $g.SetClip($screen)
        $bloom = New-Object System.Drawing.Drawing2D.GraphicsPath
        $bloom.AddEllipse((S ($sx - 40)), (S ($sy + $shh * 0.35)), (S ($sw * 0.95)), (S ($shh * 1.3)))
        $bb = New-Object System.Drawing.Drawing2D.PathGradientBrush $bloom
        $bb.CenterColor = $C::FromArgb(110, 180, 230, 255); $bb.SurroundColors = @($C::FromArgb(0, 180, 230, 255))
        $g.FillPath($bb, $bloom)
        $g.ResetClip()
    }

    # Play button, rounded, centred on the screen.
    $cx = $sx + $sw / 2 + 6; $cy = $sy + $shh / 2
    $ph = if ($small) { $shh * 0.62 } else { $shh * 0.52 }
    $pw = $ph * 0.9
    $tri = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tri.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF (S ($cx - $pw / 2)), (S ($cy - $ph / 2))),
        (New-Object System.Drawing.PointF (S ($cx + $pw / 2)), (S $cy)),
        (New-Object System.Drawing.PointF (S ($cx - $pw / 2)), (S ($cy + $ph / 2)))))
    if (-not $small) {
        $round = New-Object System.Drawing.Pen ($C::White), (S 10)
        $round.LineJoin = 'Round'
        $shadow = $tri.Clone(); $m = New-Object System.Drawing.Drawing2D.Matrix; $m.Translate((S 0), (S 4)); $shadow.Transform($m)
        $g.FillPath((New-Object System.Drawing.SolidBrush ($C::FromArgb(50, 0, 40, 90))), $shadow)
        $g.DrawPath((New-Object System.Drawing.Pen ($C::FromArgb(50, 0, 40, 90)), (S 10)), $shadow)
        $g.FillPath([System.Drawing.Brushes]::White, $tri)
        $g.DrawPath($round, $tri)
    }
    else { $g.FillPath([System.Drawing.Brushes]::White, $tri) }

    # Crescent moon (Moonlight) in the screen's top-left corner.
    if ($size -ge 40) {
        $r = 22; $mcx = $sx + 34; $mcy = $sy + 32
        $moon = New-Object System.Drawing.Drawing2D.GraphicsPath
        $moon.AddEllipse((S ($mcx - $r)), (S ($mcy - $r)), (S (2 * $r)), (S (2 * $r)))
        $cut = New-Object System.Drawing.Drawing2D.GraphicsPath
        $cut.AddEllipse((S ($mcx - $r + 11)), (S ($mcy - $r - 7)), (S (2 * $r)), (S (2 * $r)))
        $reg = New-Object System.Drawing.Region $moon; $reg.Exclude($cut)
        $g.FillRegion((New-Object System.Drawing.SolidBrush ($C::FromArgb(235, 255, 244, 214))), $reg)
    }

    $g.Dispose()
    return $bmp
}

function To-Png($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$bitmaps = foreach ($s in $sizes) { New-IconBitmap $s }
$images = foreach ($b in $bitmaps) { , (To-Png $b) }

$fs = [System.IO.File]::Create([System.IO.Path]::GetFullPath($Out))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $images[$i]
    $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$d.Length); $bw.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $images) { $bw.Write($d) }
$bw.Close()
Write-Host "Wrote $Out"

if ($Preview) {
    # Every size at 1:1, plus 16/24/32 enlarged 4x (pixelated) to judge small-size crispness.
    $sheet = New-Object System.Drawing.Bitmap 1000, 640
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    foreach ($row in @(@{ Y = 0; Bg = $C::FromArgb(255, 243, 243, 243) }, @{ Y = 320; Bg = $C::FromArgb(255, 32, 32, 32) })) {
        $g.FillRectangle((New-Object System.Drawing.SolidBrush $row.Bg), 0, $row.Y, 1000, 320)
        $x = 20
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $g.DrawImage($bitmaps[$i], $x, $row.Y + 20, $sizes[$i], $sizes[$i]); $x += $sizes[$i] + 20
        }
        $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
        $x = 20
        foreach ($i in 0, 2, 3) { $s = $sizes[$i]; $g.DrawImage($bitmaps[$i], $x, $row.Y + 160, $s * 4, $s * 4); $x += $s * 4 + 30 }
        $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'Default'
    }
    $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "Preview $Preview"
}
