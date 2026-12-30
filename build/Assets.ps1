# Rebuild the multi-size icon from the untouched source artwork.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$root = [IO.Path]::GetFullPath("$PSScriptRoot\..\src\Snatch\Assets")
$image = [Windows.Media.Imaging.BitmapImage]::new([uri]"$PSScriptRoot\Birch-original.png")
$source = [Windows.Media.Imaging.FormatConvertedBitmap]::new($image,[Windows.Media.PixelFormats]::Bgra32,$null,0)
$w = $source.PixelWidth
$h = $source.PixelHeight
$data = [byte[]]::new(4*$w*$h)
$source.CopyPixels($data,4*$w,0)

# Retain the connected mark, dropping detached flecks and pale fringe at the outer edge.
Add-Type -TypeDefinition @"
using System.Collections.Generic;
public static class BirchIcon {
    public static byte[] Clean(byte[] pixels,int w,int h) {
        var keep = new bool[w*h];
        var stack = new Stack<int>();
        stack.Push(h/2*w + w/2);
        while (stack.Count > 0) {
            int i = stack.Pop();
            if (i<0 || i>=keep.Length || keep[i] || pixels[i*4+3]<22) continue;
            int x=i%w,y=i/w;
            if ((x<94 || x>1156 || y<94 || y>1178) && pixels[i*4]>160) continue;
            keep[i]=true;
            stack.Push(i-1);
            stack.Push(i+1);
            stack.Push(i-w);
            stack.Push(i+w);
        }
        for (int i=0;i<keep.Length;i++)
            if (!keep[i]) pixels[i*4+3]=0;
        return pixels;
    }
}
"@
$data=[BirchIcon]::Clean($data,$w,$h)
$clean = [Windows.Media.Imaging.BitmapSource]::Create($w,$h,96,96,[Windows.Media.PixelFormats]::Bgra32,$null,$data,4*$w)
$frames = @()
foreach($size in 16,20,24,32,40,48,64,128,256) {
    $visual = [Windows.Media.DrawingVisual]::new()
    [Windows.Media.RenderOptions]::SetBitmapScalingMode($visual,'HighQuality')
    $dc = $visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 100, $size / 100))
    if ($size -le 24) {
        $ink = [Windows.Media.BrushConverter]::new().ConvertFromString('#252B0D')
        $ivory = [Windows.Media.BrushConverter]::new().ConvertFromString('#F8EAD6')
        $edge = [Windows.Media.BrushConverter]::new().ConvertFromString('#92876C')
        $dc.DrawRoundedRectangle($ivory,[Windows.Media.Pen]::new($edge,3),[Windows.Rect]::new(4,4,92,92),15,15)
        $stroke = [Windows.Media.Pen]::new($ink,10)
        $stroke.LineJoin='Round'
        $stroke.StartLineCap='Round'
        $stroke.EndLineCap='Round'
        $dc.DrawGeometry($null,$stroke,[Windows.Media.Geometry]::Parse('M50,20 V60 M28,40 L50,62 72,40 M27,80 H73'))
    } else {
        $dc.DrawImage($clean,[Windows.Rect]::new(-2,-2,104,104))
    }
    $dc.Pop()
    $dc.Close()
    $bmp = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $enc = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $stream = [IO.MemoryStream]::new()
    $enc.Save($stream)
    $frames += ,$stream.ToArray()
    $stream.Dispose()
}
[IO.File]::WriteAllBytes("$root\Snatch.png",$frames[-1])
$writer = [IO.BinaryWriter]::new([IO.File]::Create("$root\Snatch.ico"))
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach($frame in $frames) {
    $writer.Write([byte[]]@($frame[19],$frame[19],0,0))
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([int]$frame.Length)
    $writer.Write([int]$offset)
    $offset += $frame.Length
}
foreach($frame in $frames) {$writer.Write([byte[]]$frame)}
$writer.Close()


Copy-Item -LiteralPath "$root\Snatch.png" -Destination "$PSScriptRoot\..\docs\images\icon.png"
