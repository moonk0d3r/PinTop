# Draws the PinTop app mark and writes it as a multi-size .ico. Usage: make-icon.ps1 <output.ico>
param([Parameter(Mandatory)][string]$Output)
Add-Type -AssemblyName PresentationCore, WindowsBase
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$frames = foreach ($size in $sizes) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $s = $size / 32.0
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform $s, $s))
    $back = New-Object Windows.Media.LinearGradientBrush ([Windows.Media.Color]::FromRgb(0xCF,0xC7,0xFF)), ([Windows.Media.Color]::FromRgb(0xA3,0x95,0xF7)), 60
    $dc.DrawRoundedRectangle($back, $null, (New-Object Windows.Rect 1,1,30,30), 8, 8)
    $dark = New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromRgb(0x20,0x1B,0x41))
    $pen = New-Object Windows.Media.Pen $dark, 1.7
    $pen.StartLineCap = $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
    $dc.PushTransform((New-Object Windows.Media.RotateTransform -33, 16, 16))
    $dc.PushTransform((New-Object Windows.Media.MatrixTransform 1.15, 0, 0, 1.15, 4.5, 4.2))
    $dc.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse('M7,3 H13 M10,12.6 V17.6'))
    $dc.DrawGeometry($dark, $pen, [Windows.Media.Geometry]::Parse('M8,3 V8.6 L5.4,11.4 V12.6 H14.6 V11.4 L12,8.6 V3 Z'))
    $dc.Close()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object IO.MemoryStream; $png.Save($ms)
    , $ms.ToArray()
}
$out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $b = [byte]($sizes[$i] % 256)
    $w.Write($b); $w.Write($b); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset); $offset += $frames[$i].Length
}
foreach ($f in $frames) { $w.Write([byte[]]$f) }
[IO.File]::WriteAllBytes($Output, $out.ToArray())
