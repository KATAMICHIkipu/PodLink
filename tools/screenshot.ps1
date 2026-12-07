# Captures the primary screen (physical pixels) to the given PNG path.
param([Parameter(Mandatory = $true)][string]$Out, [int]$X = -1, [int]$Y = 0, [int]$W = 0, [int]$H = 0)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System.Runtime.InteropServices;
public static class DpiUtil { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
"@
[DpiUtil]::SetProcessDPIAware() | Out-Null
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
if ($X -ge 0) { $b = New-Object System.Drawing.Rectangle $X, $Y, $W, $H }
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Write-Output "$($b.Width)x$($b.Height) -> $Out"
