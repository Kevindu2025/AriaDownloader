# Generates the app icon assets in src\AriaDownloader.App\Assets from code, so the
# repository does not need binary art in review and the mark stays consistent.
#
#   .\scripts\make-icon.ps1
#
# Output: AppIcon.ico (16..256 px) plus the scaled PNGs referenced by the
# WinUI template assets (title bar, store logo, splash screen).

[CmdletBinding()]
param(
    [string]$Assets
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = if ($PSScriptRoot) { Split-Path -Parent $PSScriptRoot } else { (Get-Location).Path }
if (-not $Assets) {
    $Assets = Join-Path $root 'src\AriaDownloader.App\Assets'
}

$outDir = (Resolve-Path $Assets).Path

function New-LogoBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [double]$size
    $pad = $s * 0.04
    $rect = New-Object System.Drawing.RectangleF $pad, $pad, ($s - 2 * $pad), ($s - 2 * $pad)
    $radius = $s * 0.22

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF 0, 0),
        (New-Object System.Drawing.PointF $s, $s),
        [System.Drawing.Color]::FromArgb(255, 0x3B, 0x82, 0xF6),
        [System.Drawing.Color]::FromArgb(255, 0x17, 0x4C, 0xC4))
    $g.FillPath($brush, $path)
    $brush.Dispose()

    # White download arrow: shaft + head, laid out on the icon's 0..1 grid.
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $shaft = $s * 0.085
    $g.FillRectangle($white, [float]($s * 0.5 - $shaft / 2), [float]($s * 0.26), [float]$shaft, [float]($s * 0.30))

    $head = New-Object System.Drawing.Drawing2D.GraphicsPath
    $head.AddPolygon(@(
        (New-Object System.Drawing.PointF ([float]($s * 0.32)), ([float]($s * 0.50))),
        (New-Object System.Drawing.PointF ([float]($s * 0.68)), ([float]($s * 0.50))),
        (New-Object System.Drawing.PointF ([float]($s * 0.50)), ([float]($s * 0.72)))
    ))
    $g.FillPath($white, $head)
    $head.Dispose()

    # Tray / baseline.
    $trayPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([float]($s * 0.075))
    $trayPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $trayPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($trayPen, [float]($s * 0.28), [float]($s * 0.82), [float]($s * 0.72), [float]($s * 0.82))
    $trayPen.Dispose()
    $white.Dispose()
    $path.Dispose()
    $g.Dispose()

    return $bmp
}

function Save-Png([int]$size, [string]$name, [int]$canvasWidth = 0, [int]$canvasHeight = 0) {
    $logo = New-LogoBitmap $size
    if ($canvasWidth -le 0) {
        $canvasWidth = $size
        $canvasHeight = $size
    }

    $canvas = New-Object System.Drawing.Bitmap $canvasWidth, $canvasHeight, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($canvas)
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.DrawImage($logo, [int](($canvasWidth - $size) / 2), [int](($canvasHeight - $size) / 2), $size, $size)
    $g.Dispose()
    $logo.Dispose()

    $target = Join-Path $outDir $name
    $canvas.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
    $canvas.Dispose()
    Write-Host "wrote $target"
}

Save-Png 88 'Square44x44Logo.scale-200.png'
Save-Png 24 'Square44x44Logo.targetsize-24_altform-unplated.png'
Save-Png 48 'Square44x44Logo.targetsize-48_altform-lightunplated.png'
Save-Png 300 'Square150x150Logo.scale-200.png'
Save-Png 50 'StoreLogo.png'
Save-Png 48 'LockScreenLogo.scale-200.png'
Save-Png 256 'SplashScreen.scale-200.png' 1240 600
Save-Png 128 'Wide310x150Logo.scale-200.png' 620 300

# ICO with PNG-compressed frames (Vista and later).
function Write-Ico([string]$path, [int[]]$sizes) {
    $frames = @()
    foreach ($size in $sizes) {
        $bmp = New-LogoBitmap $size
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        $frames += , @{ Size = $size; Data = $ms.ToArray() }
        $ms.Dispose()
    }

    $stream = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter $stream
    $writer.Write([uint16]0)             # reserved
    $writer.Write([uint16]1)             # type: icon
    $writer.Write([uint16]$frames.Count)

    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $dim = if ($frame.Size -ge 256) { 0 } else { $frame.Size }
        $writer.Write([byte]$dim)
        $writer.Write([byte]$dim)
        $writer.Write([byte]0)           # palette
        $writer.Write([byte]0)           # reserved
        $writer.Write([uint16]1)         # planes
        $writer.Write([uint16]32)        # bits per pixel
        $writer.Write([uint32]$frame.Data.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Data.Length
    }

    foreach ($frame in $frames) {
        $writer.Write($frame.Data)
    }

    $writer.Flush()
    [IO.File]::WriteAllBytes($path, $stream.ToArray())
    $writer.Dispose()
    $stream.Dispose()
    Write-Host "wrote $path"
}

Write-Ico (Join-Path $outDir 'AppIcon.ico') @(16, 24, 32, 48, 64, 128, 256)
Write-Host 'icon assets ready.'
