# Generates installer artwork into installer\art (System.Drawing):
#   wizard-*.bmp  : welcome/finish side image (brand gradient, buds, publisher credit)
#   small-*.bmp   : small header image on inner pages
# Saved as UTF-8 with BOM: Windows PowerShell 5.1 reads BOM-less files as ANSI and would garble the CJK text.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$outDir = Join-Path $PSScriptRoot '..\installer\art'
New-Item -ItemType Directory -Force $outDir | Out-Null

$Publisher = '片道切符'
$PublisherLine = '发布者 · ' + $Publisher
$Tagline = 'AirPods 无感连接'
$CjkFont = 'Microsoft YaHei UI'

function New-RoundRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-Bud([System.Drawing.Graphics]$g, [float]$s, [float]$ox, [float]$oy, [bool]$mirror, [System.Drawing.Brush]$brush, [System.Drawing.Brush]$shade) {
    $state = $g.Save()
    $g.TranslateTransform($ox * $s / 100, $oy * $s / 100)
    if ($mirror) { $g.ScaleTransform(-1, 1) }
    $g.RotateTransform(-8)
    $k = $s / 100
    $g.FillPath($brush, (New-RoundRectPath (1 * $k) (2 * $k) (11 * $k) (36 * $k) (5.5 * $k)))
    $g.FillEllipse($brush, -15 * $k, -13 * $k, 30 * $k, 26 * $k)
    $g.FillEllipse($shade, -23 * $k, -5 * $k, 12 * $k, 13 * $k)
    $g.Restore($state)
}

function Draw-Buds([System.Drawing.Graphics]$g, [float]$cx, [float]$cy, [float]$size) {
    $state = $g.Save()
    $g.TranslateTransform($cx - $size / 2, $cy - $size * 0.40)
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $tip = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 222, 226, 240))
    New-Bud $g $size 31 36 $false $white $tip
    New-Bud $g $size 69 36 $true $white $tip
    $g.Restore($state)
}

function Draw-Centered([System.Drawing.Graphics]$g, [string]$text, [string]$family, [float]$px, [System.Drawing.FontStyle]$style, [System.Drawing.Color]$color, [float]$cx, [float]$y) {
    $font = New-Object System.Drawing.Font $family, $px, $style, ([System.Drawing.GraphicsUnit]::Pixel)
    $brush = New-Object System.Drawing.SolidBrush $color
    $sz = $g.MeasureString($text, $font)
    $g.DrawString($text, $font, $brush, $cx - $sz.Width / 2, $y)
    $font.Dispose(); $brush.Dispose()
}

function Fill-Brand([System.Drawing.Graphics]$g, [int]$w, [int]$h) {
    $rect = New-Object System.Drawing.RectangleF 0, 0, $w, $h
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 64, 156, 255)), ([System.Drawing.Color]::FromArgb(255, 94, 92, 230)), 70.0
    $g.FillRectangle($grad, $rect)
    $grad.Dispose()
}

function New-Canvas([int]$w, [int]$h, [System.Drawing.Imaging.PixelFormat]$fmt) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h, $fmt
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.InterpolationMode = 'HighQualityBicubic'
    return $bmp, $g
}

# --- Welcome / finish side image (several DPI sizes; Setup picks the best match) ---
$wizardSizes = @(@(164, 314), @(192, 386), @(246, 459), @(328, 604), @(410, 797))
$wizardFiles = @()
foreach ($sz in $wizardSizes) {
    $w = $sz[0]; $h = $sz[1]; $k = $w / 164.0
    $bmp, $g = New-Canvas $w $h ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    Fill-Brand $g $w $h
    Draw-Buds $g ($w / 2) ($h * 0.34) (118 * $k)
    Draw-Centered $g 'PodLink' 'Segoe UI Semibold' (24 * $k) ([System.Drawing.FontStyle]::Regular) ([System.Drawing.Color]::White) ($w / 2) ($h * 0.53)
    Draw-Centered $g $Tagline $CjkFont (11 * $k) ([System.Drawing.FontStyle]::Regular) ([System.Drawing.Color]::FromArgb(215, 255, 255, 255)) ($w / 2) ($h * 0.53 + 34 * $k)
    Draw-Centered $g $PublisherLine $CjkFont (10 * $k) ([System.Drawing.FontStyle]::Regular) ([System.Drawing.Color]::FromArgb(235, 255, 255, 255)) ($w / 2) ($h - 30 * $k)
    $g.Dispose()
    $file = Join-Path $outDir "wizard-${w}x${h}.bmp"
    $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Bmp); $bmp.Dispose()
    $wizardFiles += $file
}

# --- Small header image ---
foreach ($n in 55, 69, 83, 110, 138) {
    $bmp, $g = New-Canvas $n $n ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    Fill-Brand $g $n $n
    Draw-Buds $g ($n / 2) ($n * 0.50) ($n * 0.95)
    $g.Dispose()
    $bmp.Save((Join-Path $outDir "small-$n.bmp"), [System.Drawing.Imaging.ImageFormat]::Bmp); $bmp.Dispose()
}

Write-Output "installer art written to $((Resolve-Path $outDir).Path)"
