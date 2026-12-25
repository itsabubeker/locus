# Draws src/App/Logo.xaml at each icon size and writes assets/locus.ico.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

$stream = [IO.File]::OpenRead("$PSScriptRoot\..\src\App\Logo.xaml")
try { $drawing = [Windows.Markup.XamlReader]::Load($stream)['Logo'].Drawing } finally { $stream.Close() }

$images = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 256) {
    $visual = New-Object Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $context.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 64), ($size / 64)))
    $context.DrawDrawing($drawing)
    $context.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)

    $data = New-Object IO.MemoryStream
    if ($size -eq 256) {
        $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $encoder.Save($data)
    }
    else {
        # Small sizes are plain bitmaps: a header, the rows from bottom to top, then an empty mask.
        $straight = New-Object Windows.Media.Imaging.FormatConvertedBitmap $bitmap, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
        $stride = $size * 4
        $pixels = New-Object byte[] ($stride * $size)
        $straight.CopyPixels($pixels, $stride, 0)
        $writer = New-Object IO.BinaryWriter $data
        foreach ($value in 40, $size, ($size * 2)) { $writer.Write([int]$value) }
        $writer.Write([int16]1); $writer.Write([int16]32)
        foreach ($value in 0, $pixels.Length, 0, 0, 0, 0) { $writer.Write([int]$value) }
        for ($row = $size - 1; $row -ge 0; $row--) { $writer.Write($pixels, $row * $stride, $stride) }
        $writer.Write((New-Object byte[] ([int][math]::Ceiling($size / 32) * 4 * $size)))
    }
    [pscustomobject]@{ Size = $size; Bytes = $data.ToArray() }
}

$file = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter $file
$writer.Write([int16]0); $writer.Write([int16]1); $writer.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $side = [byte]($image.Size % 256)
    $writer.Write($side); $writer.Write($side); $writer.Write([int16]0)
    $writer.Write([int16]1); $writer.Write([int16]32)
    $writer.Write([int]$image.Bytes.Length); $writer.Write([int]$offset)
    $offset += $image.Bytes.Length
}
foreach ($image in $images) { $writer.Write($image.Bytes) }
[IO.File]::WriteAllBytes("$PSScriptRoot\locus.ico", $file.ToArray())
