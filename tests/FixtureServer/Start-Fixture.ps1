param(
    [string]$Ffmpeg = 'ffmpeg.exe',
    [string]$Dotnet = 'dotnet.exe'
)
$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot 'obj\media'
New-Item -ItemType Directory -Force -Path $folder | Out-Null
Push-Location -LiteralPath $folder
try {
    function New-FixtureMedia {
        & $Ffmpeg -nostdin -y -hide_banner -loglevel error @args
        if ($LASTEXITCODE -ne 0) { throw 'Could not generate local media.' }
    }
    New-FixtureMedia -f lavfi -i 'testsrc2=size=640x360:rate=24:duration=8' -f lavfi -i 'sine=frequency=440:duration=8' '-c:v' libx264 -preset veryfast '-c:a' aac -movflags +faststart demo.mp4
    # Both PNGs carry alpha channels. Only the second has non-opaque pixels.
    New-FixtureMedia -i demo.mp4 -ss 1 '-frames:v' 1 -vf 'format=rgba' one.png
    New-FixtureMedia -i demo.mp4 -ss 3 '-frames:v' 1 -vf 'format=rgba,colorchannelmixer=aa=0.5' two.png
    New-FixtureMedia -i demo.mp4 -vn '-c:a' copy demo.m4a
    New-FixtureMedia -i demo.mp4 -an '-c:v' copy video.mp4
    New-FixtureMedia -i demo.mp4 -an '-c:v' libvpx-vp9 -deadline realtime -cpu-used 8 video.webm
    New-FixtureMedia -i demo.mp4 -t 2 '-c:v' libvpx-vp9 -deadline realtime -cpu-used 8 '-c:a' libopus demo.webm
}
finally { Pop-Location }
& $Dotnet run --project (Join-Path $PSScriptRoot 'FixtureServer.csproj') -- $folder
if ($LASTEXITCODE -ne 0) { throw 'Fixture server exited with an error.' }
