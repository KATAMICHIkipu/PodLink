# Generates src\PodLink.App\Assets\PodLink.ico (multi-size, PNG payloads) with System.Drawing.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot '..\src\PodLink.App\Assets\PodLink.ico'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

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
    # AirPods Pro style earbud, origin = head centre, 100x100 design space scaled by $s/100
    $state = $g.Save()
    $g.TranslateTransform($ox * $s / 100, $oy * $s / 100)
    if ($mirror) { $g.ScaleTransform(-1, 1) }
    $g.RotateTransform(-8)
    $k = $s / 100
    $stem = New-RoundRectPath (1 * $k) (2 * $k) (11 * $k) (36 * $k) (5.5 * $k)
    $g.FillPath($brush, $stem)                                              # stem
    $g.FillEllipse($brush, -15 * $k, -13 * $k, 30 * $k, 26 * $k)          # head
    $g.FillEllipse($shade, -23 * $k, -5 * $k, 12 * $k, 13 * $k)            # silicone ear tip
    $g.Restore($state)
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $m = [float]($size * 0.04)
    $bg = New-RoundRectPath $m $m ($size - 2 * $m) ($size - 2 * $m) ($size * 0.22)
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 64, 156, 255)), ([System.Drawing.Color]::FromArgb(255, 94, 92, 230)), 60.0
    $g.FillPath($grad, $bg)
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $tip = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 222, 226, 240))
    New-Bud $g $size 31 36 $false $white $tip
    New-Bud $g $size 69 36 $true $white $tip
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = @($sizes | ForEach-Object { , (New-IconPng $_) })
$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $images[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$len); $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Close()
Write-Output "icon written: $out"
