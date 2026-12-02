# Draws SharpWriter's icon: "#W" in bright white on DOS blue, the colours of
# the DOS Blue theme, with an amber cursor bar. Each size is drawn rather than
# scaled, so the small ones stay crisp. Run once; the .ico is committed.
#
#   powershell -File installer\make-icon.ps1

param([string]$Out = (Join-Path $PSScriptRoot '..\SharpWriter\Assets\sharpwriter.ico'))

Add-Type -AssemblyName System.Drawing

$blue = [Drawing.Color]::FromArgb(0x00, 0x00, 0xAA)
$rim = [Drawing.Color]::FromArgb(0x55, 0x55, 0xFF)
$white = [Drawing.Color]::FromArgb(0xFF, 0xFF, 0xFF)
$amber = [Drawing.Color]::FromArgb(0xFF, 0xB0, 0x00)

# 256 is stored as a PNG, as Windows expects; the smaller sizes as classic
# 32-bit bitmaps, which every icon reader handles - some older ones, including
# .NET Framework's, cannot read a small PNG entry.
function Encode([Drawing.Bitmap]$bitmap) {
    $size = $bitmap.Width
    $stream = [IO.MemoryStream]::new()
    if ($size -ge 256) {
        $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
        return , $stream.ToArray()
    }
    $w = [IO.BinaryWriter]::new($stream)
    $w.Write([uint32]40); $w.Write([int32]$size); $w.Write([int32]($size * 2))   # height counts the mask too
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]0)
    $w.Write([uint32]($size * $size * 4)); $w.Write([int32]0); $w.Write([int32]0); $w.Write([uint32]0); $w.Write([uint32]0)
    for ($y = $size - 1; $y -ge 0; $y--) {          # bottom-up
        for ($x = 0; $x -lt $size; $x++) {
            $c = $bitmap.GetPixel($x, $y)
            $w.Write([byte]$c.B); $w.Write([byte]$c.G); $w.Write([byte]$c.R); $w.Write([byte]$c.A)
        }
    }
    $maskRow = [int]([Math]::Ceiling($size / 32.0) * 4)                             # alpha does the work; the mask is clear
    $w.Write((New-Object byte[] ($maskRow * $size)))
    $w.Flush()
    return , $stream.ToArray()
}

$images = New-Object 'System.Collections.Generic.List[object]'
foreach ($size in 16, 24, 32, 48, 64, 256) {
    $bitmap = [Drawing.Bitmap]::new($size, $size)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    # A rounded square, like a key cap.
    $d = [Math]::Max(4.0, $size / 3.0)
    $e = $size - 1.0
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(0.0, 0.0, $d, $d, 180, 90)
    $path.AddArc($e - $d, 0.0, $d, $d, 270, 90)
    $path.AddArc($e - $d, $e - $d, $d, $d, 0, 90)
    $path.AddArc(0.0, $e - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.FillPath([Drawing.SolidBrush]::new($blue), $path)
    $g.DrawPath([Drawing.Pen]::new($rim, [float][Math]::Max(1.0, $size / 32.0)), $path)

    # "#W", or just "W" where two characters would not be legible.
    $wide = $size -ge 32
    $text = if ($wide) { '#W' } else { 'W' }
    $em = if ($wide) { $size * 0.42 } else { $size * 0.7 }
    $font = [Drawing.Font]::new('Consolas', [float]$em, [Drawing.FontStyle]::Bold, [Drawing.GraphicsUnit]::Pixel)
    $format = [Drawing.StringFormat]::new()
    $format.Alignment = [Drawing.StringAlignment]::Center
    $format.LineAlignment = [Drawing.StringAlignment]::Center
    $g.DrawString($text, $font, [Drawing.SolidBrush]::new($white),
                  [Drawing.RectangleF]::new(0, [float]($size * 0.02), $size, $size), $format)

    $bar = [int][Math]::Max(1, [Math]::Round($size / 14.0))
    $g.FillRectangle([Drawing.SolidBrush]::new($amber), [int]($size * 0.22), [int]($size * 0.80), [int]($size * 0.56), $bar)
    $g.Dispose()

    $images.Add(@($size, (Encode $bitmap)))
    $bitmap.Dispose()
}

# An .ico is a directory of entries, each pointing at one image.
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$ico = [IO.BinaryWriter]::new([IO.File]::Create($Out))
$ico.Write([uint16]0); $ico.Write([uint16]1); $ico.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $bytes = [byte[]]$image[1]
    $dimension = if ($image[0] -ge 256) { 0 } else { $image[0] }
    $ico.Write([byte]$dimension); $ico.Write([byte]$dimension); $ico.Write([byte]0); $ico.Write([byte]0)
    $ico.Write([uint16]1); $ico.Write([uint16]32)
    $ico.Write([uint32]$bytes.Length); $ico.Write([uint32]$offset)
    $offset += $bytes.Length
}
foreach ($image in $images) { $ico.Write([byte[]]$image[1]) }
$ico.Close()
"wrote $Out ($((Get-Item $Out).Length) bytes, $($images.Count) sizes)"
