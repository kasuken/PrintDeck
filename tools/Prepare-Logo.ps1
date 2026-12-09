param(
    [Parameter(Mandatory = $true)][string]$Source
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot
$assets = Join-Path $root 'src\PrintDeck.App\Assets'
$images = Join-Path $root 'docs\images'
[IO.Directory]::CreateDirectory($assets) | Out-Null
[IO.Directory]::CreateDirectory($images) | Out-Null

$sourceImage = [Drawing.Bitmap]::new((Resolve-Path $Source).Path)
$clean = [Drawing.Bitmap]::new($sourceImage.Width, $sourceImage.Height)
$left = $sourceImage.Width
$top = $sourceImage.Height
$right = 0
$bottom = 0
try {
    for ($y = 0; $y -lt $sourceImage.Height; $y++) {
        for ($x = 0; $x -lt $sourceImage.Width; $x++) {
            $pixel = $sourceImage.GetPixel($x, $y)
            if ($pixel.A -lt 220) { continue }
            $color = if ($pixel.R -gt 65) { [Drawing.Color]::FromArgb(107, 155, 244) } else { [Drawing.Color]::FromArgb(40, 100, 215) }
            $clean.SetPixel($x, $y, $color)
            $left = [Math]::Min($left, $x); $top = [Math]::Min($top, $y)
            $right = [Math]::Max($right, $x); $bottom = [Math]::Max($bottom, $y)
        }
    }
    if ($right -le $left -or $bottom -le $top) { throw 'The source logo has no opaque artwork.' }
    $width = $right - $left + 1
    $height = $bottom - $top + 1
    $side = [int]([Math]::Max($width, $height) * 1.2)
    $square = [Drawing.Bitmap]::new($side, $side)
    $graphics = [Drawing.Graphics]::FromImage($square)
    try {
        $graphics.DrawImage($clean, [Drawing.Rectangle]::new([int](($side - $width) / 2), [int](($side - $height) / 2), $width, $height),
            $left, $top, $width, $height, [Drawing.GraphicsUnit]::Pixel)
    } finally { $graphics.Dispose() }
    try {
        $iconImages = [Collections.Generic.List[byte[]]]::new()
        $sizes = @(16, 24, 32, 48, 64, 128, 256, 512)
        foreach ($size in $sizes) {
            $bitmap = [Drawing.Bitmap]::new($size, $size)
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $graphics.DrawImage($square, 0, 0, $size, $size)
                if ($size -eq 512) {
                    $bitmap.Save((Join-Path $assets 'PrintDeck.png'), [Drawing.Imaging.ImageFormat]::Png)
                    $bitmap.Save((Join-Path $images 'printdeck-logo.png'), [Drawing.Imaging.ImageFormat]::Png)
                } else {
                    $buffer = [IO.MemoryStream]::new()
                    try {
                        $bitmap.Save($buffer, [Drawing.Imaging.ImageFormat]::Png)
                        $iconImages.Add($buffer.ToArray())
                    } finally { $buffer.Dispose() }
                }
            } finally { $graphics.Dispose(); $bitmap.Dispose() }
        }
        $writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $assets 'PrintDeck.ico')))
        try {
            $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$iconImages.Count)
            $offset = 6 + 16 * $iconImages.Count
            for ($i = 0; $i -lt $iconImages.Count; $i++) {
                $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
                $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
                $writer.Write([byte]0); $writer.Write([byte]0)
                $writer.Write([uint16]1); $writer.Write([uint16]32)
                $writer.Write([uint32]$iconImages[$i].Length); $writer.Write([uint32]$offset)
                $offset += $iconImages[$i].Length
            }
            foreach ($bytes in $iconImages) { $writer.Write($bytes) }
        } finally { $writer.Dispose() }
    } finally { $square.Dispose() }
} finally { $sourceImage.Dispose(); $clean.Dispose() }

Write-Output 'Created PrintDeck PNG branding and multi-resolution Windows icon.'
