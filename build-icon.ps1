$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Native drawing mirrors assets/TimeTrace.svg; no build-time package is needed.
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($size in $sizes) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $shape = New-Object System.Drawing.Drawing2D.GraphicsPath
    $fill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(97,123,91))
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(252,250,246),13)
    $stream = New-Object System.IO.MemoryStream
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.ScaleTransform(($size / 256.0), ($size / 256.0))
        $shape.AddArc(0,0,108,108,180,90)
        $shape.AddArc(148,0,108,108,270,90)
        $shape.AddArc(148,148,108,108,0,90)
        $shape.AddArc(0,148,108,108,90,90)
        $shape.CloseFigure()
        $graphics.FillPath($fill,$shape)
        $graphics.DrawEllipse($pen,50,50,156,156)
        $pen.StartCap = $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $points = [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF(128,76)),(New-Object System.Drawing.PointF(128,128)),(New-Object System.Drawing.PointF(163,152)))
        $graphics.DrawLines($pen,$points)
        $bitmap.Save($stream,[System.Drawing.Imaging.ImageFormat]::Png)
        $images.Add($stream.ToArray())
    } finally {
        $stream.Dispose(); $pen.Dispose(); $fill.Dispose(); $shape.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
    }
}
$output = [System.IO.File]::Create((Join-Path $PSScriptRoot 'assets\TimeTrace.ico'))
$writer = New-Object System.IO.BinaryWriter($output)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($index=0; $index -lt $sizes.Count; $index++) {
        $dimension = if ($sizes[$index] -eq 256) { 0 } else { $sizes[$index] }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$index].Length); $writer.Write([uint32]$offset)
        $offset += $images[$index].Length
    }
    foreach ($image in $images) { $writer.Write($image) }
} finally { $writer.Dispose(); $output.Dispose() }
Write-Host 'Updated assets\TimeTrace.ico (16-256 px).'
