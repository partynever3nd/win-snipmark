Add-Type -AssemblyName System.Drawing
$icon = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\..\src\ScreenshotTool.App\ScreenshotTool.ico"))
$sizes = 16,24,32,48,64,128,256
$icon.Write([short]0); $icon.Write([short]1); $icon.Write([short]$sizes.Count)
$offset = 6+16*$sizes.Count
$streams = foreach ($size in $sizes){
    $image=[Drawing.Bitmap]::new($size,$size)
    $g=[Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($size/64,$size/64)
    $bg=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(5,2),[Drawing.Point]::new(54,61),[Drawing.Color]::FromArgb(24,200,255),[Drawing.Color]::FromArgb(52,74,230))
    $shape=[Drawing.Drawing2D.GraphicsPath]::new()
    $shape.AddArc(1,1,30,30,180,90);$shape.AddArc(33,1,30,30,270,90)
    $shape.AddArc(33,33,30,30,0,90);$shape.AddArc(1,33,30,30,90,90)
    $shape.CloseFigure()
    $g.FillPath($bg,$shape)
    $pen=[Drawing.Pen]::new([Drawing.Color]::White,4.6)
    $pen.StartCap='Round';$pen.EndCap='Round'
    $g.TranslateTransform(32,32)
    foreach($i in 1..4){
        $g.DrawArc($pen,-18,-18,12,12,180,90)
        $g.DrawLine($pen,-18,-12,-18,-7);$g.DrawLine($pen,-12,-18,-7,-18)
        $g.RotateTransform(90)
    }
    $g.FillEllipse([Drawing.Brushes]::White,-7,-7,14,14)
    $ms=[IO.MemoryStream]::new()
    $image.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
    $icon.Write([byte]($size%256));$icon.Write([byte]($size%256));$icon.Write([short]0)
    $icon.Write([short]1);$icon.Write([short]32)
    $icon.Write([int]$ms.Length);$icon.Write([int]$offset)
    $offset += $ms.Length
    $pen.Dispose();$bg.Dispose();$shape.Dispose();$g.Dispose();$image.Dispose()
    $ms
}
foreach($ms in $streams){$icon.Write($ms.ToArray());$ms.Dispose()}
$icon.Dispose()
