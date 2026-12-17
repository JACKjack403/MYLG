# Use the launcher mark at taskbar and Explorer icon sizes.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework
$glyph = [Windows.Markup.XamlReader]::Parse(@'
<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Background="#366BAC" Width="32" Height="32" CornerRadius="9">
    <Path StrokeThickness="3" Stroke="White" StrokeStartLineCap="Round" StrokeEndLineCap="Round"
          Data="M6,14 V18 M11,10 V22 M16,6 V26 M21,11 V21 M26,14 V18"/>
</Border>
'@)
$glyph.Measure([Windows.Size]::new(32,32))
$glyph.Arrange([Windows.Rect]::new(0,0,32,32))
$glyph.UpdateLayout()
$sizes = @(16,24,32,48,64,128,256)
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\Live.ico"))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    $images=[Collections.Generic.List[byte[]]]::new()
    foreach ($s in $sizes) {
        $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($s,$s,3*$s,3*$s,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($glyph)
        $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
        $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $stream=[IO.MemoryStream]::new()
        $png.Save($stream)
        $images.Add($stream.ToArray())
        $writer.Write([byte]($s%256))
        $writer.Write([byte]($s%256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$stream.Length)
        $writer.Write([int]$offset)
        $offset+=$stream.Length
        $stream.Dispose()
    }
    foreach ($bytes in $images) { $writer.Write($bytes) }
} finally { $writer.Dispose() }
