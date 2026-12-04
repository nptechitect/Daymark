# Rebuild the Windows icon and 215px Microsoft Entra upload logo. No external tools required.
Add-Type -AssemblyName System.Drawing
$frames = @()
foreach ($size in @(16, 20, 24, 32, 48, 64, 128, 215, 256)) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = 'AntiAlias'
    $graphics.ScaleTransform($size / 64.0, $size / 64.0)
    $graphics.Clear([System.Drawing.Color]::Transparent)
    $brush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(0,112,112))
    $graphics.FillEllipse($brush, 2, 2, 60, 60)
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, 5)
    $pen.StartCap = 'Round'
    $pen.EndCap = 'Round'
    $graphics.DrawArc($pen, 13, 13, 38, 38, 290, 310)
    $graphics.DrawLines($pen, [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(32,21),
        [System.Drawing.PointF]::new(32,32),
        [System.Drawing.PointF]::new(41,37)))
    $memory = [System.IO.MemoryStream]::new()
    $bitmap.Save($memory, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 215) {
        [System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'Daymark-Entra-Logo.png'), $memory.ToArray())
    } else {
        $frames += ,@($size, $memory.ToArray())
    }
    $memory.Dispose()
    $pen.Dispose()
    $brush.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}
$path = Join-Path $PSScriptRoot 'App.ico'
$writer = [System.IO.BinaryWriter]::new([System.IO.File]::Create($path))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $dimension = if ($frame[0] -eq 256) { 0 } else { $frame[0] }
        $writer.Write([byte]$dimension)
        $writer.Write([byte]$dimension)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame[1].Length)
        $writer.Write([uint32]$offset)
        $offset += $frame[1].Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame[1]) }
} finally { $writer.Dispose() }
