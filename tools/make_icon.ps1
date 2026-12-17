param([string]$OutIco, [string]$PreviewPng)
# App icon: blue tile, white page with folded corner, two-way conversion arrows.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function New-Master {
    $S = 1024
    $bmp = New-Object Drawing.Bitmap $S, $S, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([Drawing.Color]::Transparent)

    # tile (square with small corners)
    $r = 56; $m = 24
    $tile = New-Object Drawing.Drawing2D.GraphicsPath
    $tile.AddArc($m, $m, 2*$r, 2*$r, 180, 90); $tile.AddArc($S-$m-2*$r, $m, 2*$r, 2*$r, 270, 90)
    $tile.AddArc($S-$m-2*$r, $S-$m-2*$r, 2*$r, 2*$r, 0, 90); $tile.AddArc($m, $S-$m-2*$r, 2*$r, 2*$r, 90, 90); $tile.CloseFigure()
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0,0), (New-Object Drawing.Point $S,$S), ([Drawing.Color]::FromArgb(255,0x3B,0x82,0xF6)), ([Drawing.Color]::FromArgb(255,0x1D,0x4E,0xD8))
    $g.FillPath($bg, $tile)

    # page with folded corner
    $px = 250; $py = 170; $pw = 524; $ph = 684; $fold = 170
    $page = New-Object Drawing.Drawing2D.GraphicsPath
    $page.AddLines([Drawing.Point[]]@(
        (New-Object Drawing.Point $px, $py), (New-Object Drawing.Point ($px+$pw-$fold), $py),
        (New-Object Drawing.Point ($px+$pw), ($py+$fold)), (New-Object Drawing.Point ($px+$pw), ($py+$ph)),
        (New-Object Drawing.Point $px, ($py+$ph)))); $page.CloseFigure()
    $g.FillPath([Drawing.Brushes]::White, $page)
    $foldPath = New-Object Drawing.Drawing2D.GraphicsPath
    $foldPath.AddLines([Drawing.Point[]]@(
        (New-Object Drawing.Point ($px+$pw-$fold), $py), (New-Object Drawing.Point ($px+$pw-$fold), ($py+$fold)),
        (New-Object Drawing.Point ($px+$pw), ($py+$fold)))); $foldPath.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255,0xBF,0xDB,0xFE))), $foldPath)

    # conversion arrows: two arcs with heads (orange, like the "combine" accent)
    $cx = $px + $pw/2; $cy = $py + $ph/2 + 50; $rad = 175
    $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255,0xF9,0x73,0x16)), 70
    $pen.StartCap = 'Flat'; $pen.EndCap = 'Flat'
    $rect = New-Object Drawing.RectangleF ($cx-$rad), ($cy-$rad), (2*$rad), (2*$rad)
    $g.DrawArc($pen, $rect, 200, 120)
    $g.DrawArc($pen, $rect, 20, 120)
    $brush = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255,0xF9,0x73,0x16))
    foreach ($a in 320, 140) {
        $t = $a * [Math]::PI / 180
        $tip = New-Object Drawing.PointF ($cx + $rad*[Math]::Cos($t)), ($cy + $rad*[Math]::Sin($t))
        $dir = $t + [Math]::PI/2              # tangent, clockwise
        $nx = [Math]::Cos($t); $ny = [Math]::Sin($t)
        $dx = [Math]::Cos($dir); $dy = [Math]::Sin($dir)
        $head = [Drawing.PointF[]]@(
            (New-Object Drawing.PointF ($tip.X + $dx*95), ($tip.Y + $dy*95)),
            (New-Object Drawing.PointF ($tip.X + $nx*80 - $dx*10), ($tip.Y + $ny*80 - $dy*10)),
            (New-Object Drawing.PointF ($tip.X - $nx*80 - $dx*10), ($tip.Y - $ny*80 - $dy*10)))
        $g.FillPolygon($brush, $head)
    }
    $g.Dispose()
    return $bmp
}

function Resize($src, $size) {
    $b = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($b)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.SmoothingMode = 'AntiAlias'
    $g.DrawImage($src, 0, 0, $size, $size); $g.Dispose(); return $b
}

$master = New-Master
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
    $ms = New-Object IO.MemoryStream; (Resize $master $s).Save($ms, [Drawing.Imaging.ImageFormat]::Png); , $ms.ToArray()
}
# ICO: header, directory, PNG-compressed images (Windows Vista+)
$fs = [IO.File]::Create($OutIco); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Dispose()

# preview: every size side by side on light and dark backgrounds
$prev = New-Object Drawing.Bitmap 760, 300
$g = [Drawing.Graphics]::FromImage($prev); $g.Clear([Drawing.Color]::FromArgb(245,247,251))
$g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(32,32,32))), 0, 150, 760, 150)
$x = 10
foreach ($s in $sizes) {
    $img = Resize $master $s
    $g.DrawImageUnscaled($img, $x, 10); $g.DrawImageUnscaled($img, $x, 160); $x += [Math]::Min($s, 128) + 12
}
$g.Dispose(); $prev.Save($PreviewPng)
"ico bytes: " + (Get-Item $OutIco).Length

