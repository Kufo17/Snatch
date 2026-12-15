# Original mark and crystalline confirmation. Committed assets need no build-time generation.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$root = [IO.Path]::GetFullPath("$PSScriptRoot\..\src\Snatch\Assets")
[IO.Directory]::CreateDirectory($root) | Out-Null
function New-SnatchGradient([string]$top,[string]$bottom,[double]$angle) {
    [Windows.Media.LinearGradientBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($top),[Windows.Media.ColorConverter]::ConvertFromString($bottom),$angle)
}
$frames = @()
foreach($size in 16,20,24,32,40,48,64,128,256) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 100, $size / 100))
    $gloss = New-SnatchGradient '#F1CCFF' '#9655D6' 58
    $surface = New-SnatchGradient '#9F5CD3' '#391959' 70
    $surface.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.ColorConverter]::ConvertFromString('#341D53'),0.34))
    $surface.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.ColorConverter]::ConvertFromString('#27133D'),0.62))
    $surface.GradientStops[1].Color = [Windows.Media.ColorConverter]::ConvertFromString('#AE57EF')
    $dc.DrawRoundedRectangle($surface,[Windows.Media.Pen]::new($gloss,2.3),[Windows.Rect]::new(2.2,2.2,95.6,95.6),26,26)
    $stroke = [Windows.Media.Pen]::new([Windows.Media.Brushes]::White, $(if($size -le 24){8.6}else{6.6}))
    $stroke.LineJoin='Round'
    $stroke.StartLineCap='Round'
    $stroke.EndLineCap='Round'
    $dc.DrawGeometry($null,$stroke,[Windows.Media.Geometry]::Parse('M50,23 L50,60 M34,45 L50,61 L66,45 M29,67 L29,74 L71,74 L71,67'))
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

# Three soft strikes tuned to an open D major voicing. Each has a short-lived
# inharmonic overtone, a quiet sympathetic resonance and a slight settling of pitch.
# The last two delayed taps give depth without relying on external audio samples.
$rate = 48000
$n = [int]($rate * 0.59)
$samples = [double[]]::new($n)
foreach ($note in @(
    @{ Start=0;     Frequency=587.330; Gain=0.73; Decay=12.5 },
    @{ Start=0.063; Frequency=739.989; Gain=0.46; Decay=14.0 },
    @{ Start=0.117; Frequency=1108.73; Gain=0.56; Decay=10.5 }
)) {
    $start = [int]($rate * $note.Start)
    $omega = 2 * [Math]::PI * $note.Frequency
    for ($i=$start; $i -lt $n; $i++) {
        $t = ($i - $start) / $rate
        $phase = $omega * ($t + 0.00014 * (1 - [Math]::Exp(-85*$t)))
        $onset = 1 - [Math]::Exp(-430*$t)
        $body = [Math]::Sin($phase) + 0.135 * [Math]::Sin($phase * 1.004)
        $ring = 0.14 * [Math]::Sin(2.012*$phase) + 0.084 * [Math]::Sin(2.731*$phase)
        $tone = $body * [Math]::Exp(-$note.Decay*$t) + $ring * [Math]::Exp(-31*$t)
        $samples[$i] += $note.Gain * $onset * $onset * $tone
    }
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create("$root\Complete.wav"))
$writer.Write([Text.Encoding]::ASCII.GetBytes('RIFF'))
$writer.Write([int](36 + $n * 2))
$writer.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '))
$writer.Write([int]16)
$writer.Write([uint16]1)
$writer.Write([uint16]1)
$writer.Write([int]$rate)
$writer.Write([int]($rate * 2))
$writer.Write([uint16]2)
$writer.Write([uint16]16)
$writer.Write([Text.Encoding]::ASCII.GetBytes('data'))
$writer.Write([int]($n * 2))
for ($i=0; $i -lt $n; $i++) {
    $x = $samples[$i]
    if ($i -gt 1488) { $x += 0.075 * $samples[$i-1488] }
    if ($i -gt 4272) { $x += 0.043 * $samples[$i-4272] }
    $writer.Write([int16]($x * 7200 * [Math]::Min(1,($n-$i)/2400)))
}
$writer.Close()
