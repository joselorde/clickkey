# Rasterise the code-native SVG geometry into a multi-resolution Windows icon.
# Uses only System.Drawing from Windows; no external modules are required.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$outputPath = Join-Path $PSScriptRoot 'ClickKey.ico'
$previewPath = Join-Path $PSScriptRoot 'ClickKey.png'
$bitmap = [System.Drawing.Bitmap]::new(1024, 1024)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.ScaleTransform(4, 4)
$background = [System.Drawing.Drawing2D.GraphicsPath]::new()
foreach ($corner in @(@(0,0,180),@(160,0,270),@(160,160,0),@(0,160,90))) {
    $background.AddArc($corner[0],$corner[1],96,96,$corner[2],90)
}
$background.CloseFigure()
$orange = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(241,90,36))
$graphics.FillPath($orange,$background)
$points = [System.Drawing.PointF[]]@(
    [System.Drawing.PointF]::new(61,61),[System.Drawing.PointF]::new(206,61),
    [System.Drawing.PointF]::new(198,96),[System.Drawing.PointF]::new(113,160),
    [System.Drawing.PointF]::new(188,160),[System.Drawing.PointF]::new(180,195),
    [System.Drawing.PointF]::new(42,195),[System.Drawing.PointF]::new(50,160),
    [System.Drawing.PointF]::new(136,96),[System.Drawing.PointF]::new(53,96))
$graphics.FillPolygon([System.Drawing.Brushes]::White,$points)
$graphics.Dispose(); $background.Dispose(); $orange.Dispose()
$images = @()
foreach ($size in @(16,20,24,32,40,48,64,128,256)) {
    $scaled = [System.Drawing.Bitmap]::new($size,$size)
    $canvas = [System.Drawing.Graphics]::FromImage($scaled)
    $canvas.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $canvas.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $canvas.DrawImage($bitmap,0,0,$size,$size)
    $stream = [System.IO.MemoryStream]::new()
    $scaled.Save($stream,[System.Drawing.Imaging.ImageFormat]::Png)
    $images += [pscustomobject]@{Size=$size;Bytes=$stream.ToArray()}
    if ($size -eq 256) { $scaled.Save($previewPath,[System.Drawing.Imaging.ImageFormat]::Png) }
    $stream.Dispose(); $canvas.Dispose(); $scaled.Dispose()
}
$bitmap.Dispose()
$file = [System.IO.File]::Create($outputPath)
$writer = [System.IO.BinaryWriter]::new($file)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($image in $images) {
        $dimension = if ($image.Size -eq 256) {0} else {$image.Size}
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$image.Bytes.Length); $writer.Write([uint32]$offset)
        $offset += $image.Bytes.Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image.Bytes) }
} finally { $writer.Dispose(); $file.Dispose() }
