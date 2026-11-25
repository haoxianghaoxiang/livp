param(
    [string]$OutPath = (Join-Path $PSScriptRoot '..\..\assets\logo-source.png'),
    [int]$Size = 1024
)

# Draws the product mark: a white rounded plate carrying a stack of two photos,
# the front one holding a sun and a mountain ridge. Chosen because it reads as
# "photo album" at 16px without needing an external asset.
#
# ASCII only: PowerShell 5.1 mis-parses UTF-8 without a BOM.

Add-Type -AssemblyName System.Drawing

$plateInset  = [int]($Size * 0.0625)
$plateSide   = $Size - 2 * $plateInset
$plateRadius = [math]::Round($plateSide * 0.22)

$bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode      = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode    = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
$g.Clear([System.Drawing.Color]::Transparent)

# ---- white rounded plate ----
$plate = New-Object System.Drawing.Drawing2D.GraphicsPath
$r = $plateRadius
$x = $plateInset; $y = $plateInset; $w = $plateSide; $h = $plateSide
$plate.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90)
$plate.AddArc($x + $w - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
$plate.AddArc($x + $w - 2 * $r, $y + $h - 2 * $r, 2 * $r, 2 * $r, 0, 90)
$plate.AddArc($x, $y + $h - 2 * $r, 2 * $r, 2 * $r, 90, 90)
$plate.CloseFigure()
$plateBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
$g.FillPath($plateBrush, $plate)

# ---- geometry helpers, in plate-relative units 0..1 ----
function Pt([double]$u, [double]$v) {
    return New-Object System.Drawing.PointF(
        [float]($plateInset + $u * $plateSide),
        [float]($plateInset + $v * $plateSide))
}

$accent = [System.Drawing.Color]::FromArgb(0x00, 0x67, 0xC0)   # Fluent blue
$accentDark = [System.Drawing.Color]::FromArgb(0x00, 0x4E, 0x8F)
$backTone = [System.Drawing.Color]::FromArgb(0xB0, 0x00, 0x67, 0xC0)

# ---- back photo (rotated, peeking out top-right) ----
$state = $g.Save()
$g.TranslateTransform((Pt 0.58 0.40).X, (Pt 0.58 0.40).Y)
$g.RotateTransform(-12.0)
$bw = $plateSide * 0.50
$bh = $plateSide * 0.58
$backRect = New-Object System.Drawing.RectangleF(
    [float](-$bw / 2), [float](-$bh / 2), [float]$bw, [float]$bh)
$backPath = New-Object System.Drawing.Drawing2D.GraphicsPath
$backRadius = $plateSide * 0.045
$backPath.AddArc($backRect.X, $backRect.Y, 2 * $backRadius, 2 * $backRadius, 180, 90)
$backPath.AddArc($backRect.Right - 2 * $backRadius, $backRect.Y, 2 * $backRadius, 2 * $backRadius, 270, 90)
$backPath.AddArc($backRect.Right - 2 * $backRadius, $backRect.Bottom - 2 * $backRadius, 2 * $backRadius, 2 * $backRadius, 0, 90)
$backPath.AddArc($backRect.X, $backRect.Bottom - 2 * $backRadius, 2 * $backRadius, 2 * $backRadius, 90, 90)
$backPath.CloseFigure()
$backBrush = New-Object System.Drawing.SolidBrush($backTone)
$g.FillPath($backBrush, $backPath)
$g.Restore($state)

# ---- front photo ----
$fx = [float](Pt 0.10 0.26).X
$fy = [float](Pt 0.10 0.26).Y
$fw = [float]($plateSide * 0.62)
$fh = [float]($plateSide * 0.55)
$frontRadius = [float]($plateSide * 0.05)

$front = New-Object System.Drawing.Drawing2D.GraphicsPath
$front.AddArc($fx, $fy, 2 * $frontRadius, 2 * $frontRadius, 180, 90)
$front.AddArc($fx + $fw - 2 * $frontRadius, $fy, 2 * $frontRadius, 2 * $frontRadius, 270, 90)
$front.AddArc($fx + $fw - 2 * $frontRadius, $fy + $fh - 2 * $frontRadius, 2 * $frontRadius, 2 * $frontRadius, 0, 90)
$front.AddArc($fx, $fy + $fh - 2 * $frontRadius, 2 * $frontRadius, 2 * $frontRadius, 90, 90)
$front.CloseFigure()

$frontBrush = New-Object System.Drawing.SolidBrush($accent)
$g.FillPath($frontBrush, $front)

# clip the sun and ridge to the photo rectangle
$clipState = $g.Save()
$g.SetClip($front, [System.Drawing.Drawing2D.CombineMode]::Intersect)

# sun
$sunSize = [float]($fw * 0.26)
$sunX = $fx + $fw * 0.62
$sunY = $fy + $fh * 0.16
$sunBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
$g.FillEllipse($sunBrush, $sunX, $sunY, $sunSize, $sunSize)

# mountain ridge
$ridge = New-Object 'System.Collections.Generic.List[System.Drawing.PointF]'
$ridge.Add((Pt 0.10 0.81))
$ridge.Add((Pt 0.33 0.55))
$ridge.Add((Pt 0.48 0.70))
$ridge.Add((Pt 0.60 0.60))
$ridge.Add((Pt 0.72 0.81))
$ridgePath = New-Object System.Drawing.Drawing2D.GraphicsPath
$ridgePath.AddPolygon($ridge.ToArray())
$ridgeBrush = New-Object System.Drawing.SolidBrush($accentDark)
$g.FillPath($ridgeBrush, $ridgePath)

$g.Restore($clipState)

$full = [System.IO.Path]::GetFullPath($OutPath)
$dir = [System.IO.Path]::GetDirectoryName($full)
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
$bmp.Save($full, [System.Drawing.Imaging.ImageFormat]::Png)

$g.Dispose(); $bmp.Dispose()
$plate.Dispose(); $plateBrush.Dispose()
$backPath.Dispose(); $backBrush.Dispose()
$front.Dispose(); $frontBrush.Dispose()
$sunBrush.Dispose(); $ridgePath.Dispose(); $ridgeBrush.Dispose()

Write-Host ("[OK] " + $full)