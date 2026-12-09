# Renders the TaskDock logo (same geometry as LogoImage in App.xaml)
# to Assets/logo.png (512px) and a multi-size Assets/logo.ico.
# Run from the repo root:  powershell -ExecutionPolicy Bypass -File tools\make-logo.ps1

Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$root   = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function New-LogoDrawing {
    $group = New-Object System.Windows.Media.DrawingGroup

    # transparent bounds so the drawing is always 256x256
    $bounds = New-Object System.Windows.Media.RectangleGeometry (New-Object System.Windows.Rect 0, 0, 256, 256)
    $group.Children.Add((New-Object System.Windows.Media.GeometryDrawing ([System.Windows.Media.Brushes]::Transparent), $null, $bounds))

    # rounded tile with violet -> blue gradient
    $tile = New-Object System.Windows.Media.RectangleGeometry ((New-Object System.Windows.Rect 16, 16, 224, 224), 60, 60)
    $grad = New-Object System.Windows.Media.LinearGradientBrush
    $grad.StartPoint = '0,0'; $grad.EndPoint = '1,1'
    $grad.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#8B6CFF')), 0))
    $grad.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#3D8BFF')), 1))
    $group.Children.Add((New-Object System.Windows.Media.GeometryDrawing $grad, $null, $tile))

    # soft top highlight
    $hl = New-Object System.Windows.Media.LinearGradientBrush
    $hl.StartPoint = '0,0'; $hl.EndPoint = '0,1'
    $hl.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#38FFFFFF')), 0))
    $hl.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#00FFFFFF')), 0.6))
    $group.Children.Add((New-Object System.Windows.Media.GeometryDrawing $hl, $null, $tile))

    # white check mark
    $pen = New-Object System.Windows.Media.Pen ([System.Windows.Media.Brushes]::White), 28
    $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
    $check = [System.Windows.Media.Geometry]::Parse('M 70,136 L 106,172 L 166,112')
    $group.Children.Add((New-Object System.Windows.Media.GeometryDrawing $null, $pen, $check))

    # amber "pinned" dot
    $dot = New-Object System.Windows.Media.EllipseGeometry (New-Object System.Windows.Point 186, 76), 17, 17
    $amber = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString('#FFC94D'))
    $group.Children.Add((New-Object System.Windows.Media.GeometryDrawing $amber, $null, $dot))

    return $group
}

function Get-LogoPng([int]$size) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform ($size / 256.0), ($size / 256.0)))
    $dc.DrawDrawing((New-LogoDrawing))
    $dc.Pop()
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object System.IO.MemoryStream
    $enc.Save($ms)
    return ,$ms.ToArray()
}

# 512px PNG for README / store use
[System.IO.File]::WriteAllBytes((Join-Path $assets 'logo.png'), (Get-LogoPng 512))

# ICO with PNG-compressed entries (supported since Windows Vista)
$sizes  = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) { ,(Get-LogoPng $s) }

$ms = New-Object System.IO.MemoryStream
$w  = New-Object System.IO.BinaryWriter $ms
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $data = $images[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) { $w.Write($data) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'logo.ico'), $ms.ToArray())

Write-Host "Wrote $assets\logo.png and logo.ico"
