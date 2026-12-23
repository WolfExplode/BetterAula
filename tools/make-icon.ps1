# Draws the app icon (a keycap on a dark tile) with WPF and packs a multi-size .ico.
# Usage: .\tools\make-icon.ps1
# Writes src\BetterAula\Assets\BetterAula.ico and logo-256.png (the keycap without the tile).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$assets = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\BetterAula\Assets'

function Brush([string]$color) { [System.Windows.Media.SolidColorBrush]::new([System.Windows.Media.ColorConverter]::ConvertFromString($color)) }

function Render-Frame([int]$size, [bool]$tile) {
    $visual = [System.Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    # Everything below is drawn on a 100 x 100 canvas.
    $dc.PushTransform([System.Windows.Media.ScaleTransform]::new($size / 100, $size / 100))
    if ($tile) { $dc.DrawRoundedRectangle((Brush '#101318'), $null, [System.Windows.Rect]::new(0, 0, 100, 100), 22, 22) }
    else { $dc.PushTransform([System.Windows.Media.ScaleTransform]::new(1.38, 1.38, 50, 50)) }
    # Keycap: the skirt, then the lighter top face the finger rests on.
    $dc.DrawRoundedRectangle((Brush '#14718A'), $null, [System.Windows.Rect]::new(16, 17, 68, 68), 13, 13)
    $dc.DrawRoundedRectangle((Brush '#2EC5EA'), $null, [System.Windows.Rect]::new(23, 19, 54, 52), 10, 10)
    # The letter A as strokes, so it stays crisp when small.
    $pen = [System.Windows.Media.Pen]::new((Brush '#04141A'), 8)
    $pen.StartLineCap = $pen.EndLineCap = $pen.LineJoin = 'Round'
    $dc.DrawGeometry($null, $pen, [System.Windows.Media.Geometry]::Parse('M 37,59 L 50,31 L 63,59 M 42,50 L 58,50'))
    if (-not $tile) { $dc.Pop() }
    $dc.Pop()
    $dc.Close()
    $bitmap = [System.Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = [System.Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [System.IO.MemoryStream]::new()
    $encoder.Save($stream)
    return ,$stream.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = foreach ($size in $sizes) { ,(Render-Frame $size $true) }
$out = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($out)
$writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $edge = [byte]($sizes[$i] % 256) # 0 means 256
    $writer.Write($edge); $writer.Write($edge); $writer.Write([UInt16]0)
    $writer.Write([UInt16]1); $writer.Write([UInt16]32)
    $writer.Write([UInt32]$frames[$i].Length); $writer.Write([UInt32]$offset)
    $offset += $frames[$i].Length
}
foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
[System.IO.File]::WriteAllBytes((Join-Path $assets 'BetterAula.ico'), $out.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $assets 'logo-256.png'), (Render-Frame 256 $false))
if ($args[0]) { foreach ($s in 16, 32, 256) { [System.IO.File]::WriteAllBytes((Join-Path $args[0] "icon-$s.png"), (Render-Frame $s $true)) } }
Write-Host 'Icon written.'
