<#
.SYNOPSIS
  Draws Microsoft Store listing art into design\store-art: 9:16 poster (1440x2160), 1:1 box art (2160x2160)
  and the optional Store display icons (300, 150, 71). Same mark as design/logo.svg.
#>
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "design\store-art"
New-Item -ItemType Directory -Force $out | Out-Null

function C([string]$hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }
function RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath; $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $p
}
# The mark without its tile: ring + signal square, in a 64-unit box at (ox, oy) with scale s.
function Mark($g, [single]$ox, [single]$oy, [single]$s, [bool]$tile) {
    $st = $g.Save(); $g.TranslateTransform($ox, $oy); $g.ScaleTransform($s, $s)
    if ($tile) { $g.FillPath((New-Object System.Drawing.SolidBrush (C "#262625")), (RoundRect 0 0 64 64 13)) }
    $pen = New-Object System.Drawing.Pen (C "#EDEDEA"), 9
    $g.DrawArc($pen, 17, 17, 30, 30, 40, 280)
    $g.FillPath((New-Object System.Drawing.SolidBrush (C "#FF6B3D")), (RoundRect 42.5 27.5 9 9 1))
    $g.Restore($st)
}
function New-Canvas([int]$w, [int]$h, [string]$bg) {
    $b = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = "AntiAlias"; $g.PixelOffsetMode = "HighQuality"; $g.TextRenderingHint = "AntiAliasGridFit"
    if ($bg) { $g.Clear((C $bg)) } else { $g.Clear([System.Drawing.Color]::Transparent) }
    return @($b, $g)
}
function Center-Text($g, [string]$text, [string]$font, [single]$size, [string]$style, [string]$color, [single]$y, [int]$w) {
    $f = New-Object System.Drawing.Font $font, $size, ([System.Drawing.FontStyle]$style), ([System.Drawing.GraphicsUnit]::Pixel)
    $sz = $g.MeasureString($text, $f)
    $g.DrawString($text, $f, (New-Object System.Drawing.SolidBrush (C $color)), [single](($w - $sz.Width) / 2), $y)
}
$display = "Segoe UI Variable Display"; if (-not ((New-Object System.Drawing.Text.InstalledFontCollection).Families.Name -contains $display)) { $display = "Segoe UI" }

# 1:1 box art 2160: graphite field, large mark, name underneath.
$b, $g = New-Canvas 2160 2160 "#141414"
Mark $g 640 470 14 $false
Center-Text $g "Convert Studio" $display 190 "Bold" "#EDEDEA" 1430 2160
Center-Text $g "Private media converter" $display 92 "Regular" "#A3A29D" 1680 2160
$g.Dispose(); $b.Save((Join-Path $out "box-art-2160.png")); $b.Dispose()

# 9:16 poster 1440 x 2160.
$b, $g = New-Canvas 1440 2160 "#141414"
Mark $g 320 520 12.5 $false
Center-Text $g "Convert Studio" $display 150 "Bold" "#EDEDEA" 1420 1440
Center-Text $g "Convert and compress video," $display 74 "Regular" "#A3A29D" 1640 1440
Center-Text $g "audio and images on your PC." $display 74 "Regular" "#A3A29D" 1740 1440
$g.FillRectangle((New-Object System.Drawing.SolidBrush (C "#FF6B3D")), 660, 1960, 120, 10)
$g.Dispose(); $b.Save((Join-Path $out "poster-1440x2160.png")); $b.Dispose()

# Store display icons: tile with the mark, full bleed.
foreach ($n in 300, 150, 71) {
    $ss = 4; $b, $g = New-Canvas ($n * $ss) ($n * $ss) $null
    Mark $g 0 0 ($n * $ss / 64.0) $true; $g.Dispose()
    $small = New-Object System.Drawing.Bitmap $n, $n
    $g2 = [System.Drawing.Graphics]::FromImage($small); $g2.InterpolationMode = "HighQualityBicubic"; $g2.PixelOffsetMode = "HighQuality"
    $g2.DrawImage($b, 0, 0, $n, $n); $g2.Dispose(); $b.Dispose()
    $small.Save((Join-Path $out "store-icon-$n.png")); $small.Dispose()
}
Get-ChildItem $out | Select-Object Name, Length
