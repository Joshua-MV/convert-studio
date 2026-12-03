<#
.SYNOPSIS
  Draws the Convert Studio mark (an open ring "C" with a signal-orange square in its gap) and writes every
  app asset: MSIX tile/logo PNGs, the splash screen, AppLogo96.png and the multi-size AppIcon.ico.
  The geometry matches design/logo.svg (64 x 64 units). Run after changing the mark.
#>
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root "src\ConvertStudio.App\Assets"

function New-Color([string]$hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }
$tileColor = New-Color "#262625"
$ringColor = New-Color "#EDEDEA"
$signal = New-Color "#FF6B3D"

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# Draws the 64-unit mark into graphics $g at offset ($ox, $oy) with scale $s (pixels per unit).
function Draw-Mark($g, [single]$ox, [single]$oy, [single]$s, [bool]$tile = $true) {
    $state = $g.Save()
    $g.TranslateTransform($ox, $oy)
    $g.ScaleTransform($s, $s)
    if ($tile) {
        $bg = New-RoundedPath 0 0 64 64 13
        $g.FillPath((New-Object System.Drawing.SolidBrush $tileColor), $bg)
    }
    $pen = New-Object System.Drawing.Pen $ringColor, 9
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Flat
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Flat
    # Circle centre (32,32), radius 15; the gap is the 80 degrees facing right.
    $g.DrawArc($pen, 17, 17, 30, 30, 40, 280)
    $sq = New-RoundedPath 42.5 27.5 9 9 1
    $g.FillPath((New-Object System.Drawing.SolidBrush $signal), $sq)
    $g.Restore($state)
}

# Renders at 4x and downsamples for clean edges at small sizes.
function Save-Png([int]$w, [int]$h, [scriptblock]$draw, [string]$name, [string]$background = $null) {
    $ss = 4
    $big = New-Object System.Drawing.Bitmap ($w * $ss), ($h * $ss), ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    if ($background) { $g.Clear((New-Color $background)) } else { $g.Clear([System.Drawing.Color]::Transparent) }
    & $draw $g ($w * $ss) ($h * $ss)
    $g.Dispose()
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g2 = [System.Drawing.Graphics]::FromImage($bmp)
    $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g2.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g2.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g2.DrawImage($big, 0, 0, $w, $h)
    $g2.Dispose(); $big.Dispose()
    $path = Join-Path $assets $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return $path
}

# Tile at a fraction of the shorter side, centred (1.0 = fills the canvas).
function Centered([double]$fraction) {
    return [scriptblock]::Create("param(`$g, `$W, `$H) `$s = [Math]::Min(`$W, `$H) * $($fraction.ToString([System.Globalization.CultureInfo]::InvariantCulture)) / 64.0; Draw-Mark `$g ((`$W - 64 * `$s) / 2) ((`$H - 64 * `$s) / 2) `$s")
}
$fullTile = Centered 1.0

$written = @()
foreach ($t in 16, 24, 32, 48, 64, 256) {
    $written += Save-Png $t $t $fullTile "Square44x44Logo.targetsize-$t.png"
    $written += Save-Png $t $t $fullTile "Square44x44Logo.targetsize-${t}_altform-unplated.png"
}
$written += Save-Png 44 44 $fullTile "Square44x44Logo.scale-100.png"
$written += Save-Png 88 88 $fullTile "Square44x44Logo.scale-200.png"
$written += Save-Png 150 150 (Centered 0.62) "Square150x150Logo.scale-100.png"
$written += Save-Png 300 300 (Centered 0.62) "Square150x150Logo.scale-200.png"
$written += Save-Png 310 150 (Centered 0.6) "Wide310x150Logo.scale-100.png"
$written += Save-Png 620 300 (Centered 0.6) "Wide310x150Logo.scale-200.png"
$written += Save-Png 50 50 $fullTile "StoreLogo.scale-100.png"
$written += Save-Png 100 100 $fullTile "StoreLogo.scale-200.png"
$written += Save-Png 620 300 (Centered 0.4) "SplashScreen.scale-100.png"
$written += Save-Png 1240 600 (Centered 0.4) "SplashScreen.scale-200.png"
$written += Save-Png 96 96 $fullTile "AppLogo96.png"
# 300 x 300 icon for the Premium add-on's Store listing (not shipped in the package).
$addon = Save-Png 300 300 $fullTile "PremiumAddon300.png"
Move-Item $addon (Join-Path $root "design\premium-addon-300.png") -Force

# AppIcon.ico: PNG-compressed entries (supported since Windows Vista).
$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($t in $sizes) { [System.IO.File]::ReadAllBytes((Join-Path $assets "Square44x44Logo.targetsize-$t.png")) }
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $ms
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets "AppIcon.ico"), $ms.ToArray())
"Wrote $($written.Count) PNGs and AppIcon.ico to $assets"
