# Local integration fixture

Run from a developer PowerShell in the repository root with the .NET 10 SDK and an FFmpeg build with libx264, libvpx-vp9 and libopus. The script accepts absolute paths through `-Dotnet` and `-Ffmpeg` when these tools are outside PATH. You can supply the verified FFmpeg binary installed by Snatch.

```powershell
.\tests\FixtureServer\Start-Fixture.ps1
```

The script generates two RGBA images, an eight-second H.264 video with a 440 Hz tone, its extracted audio and a two-second VP9/Opus WebM clip in `tests/FixtureServer/obj/media`. The server binds only to loopback and serves fixed, in-memory responses. Stop with Ctrl+C.

Open [the local post](http://127.0.0.1:47329/post) in a browser to exercise all four choices. The HTML contains a video and one structured image gallery.

| Check | Expected output |
| --- | --- |
| Video on the post | MP4 with the original H.264 and AAC streams. Compare its SHA-256 with `demo.mp4` using `Get-FileHash`. |
| Video on [demo.webm](http://127.0.0.1:47329/demo.webm) | H.264 and AAC in MP4 at 640 × 360 and 24 fps. |
| Video on [equal.mpd](http://127.0.0.1:47329/equal.mpd) | Select H.264 over equivalent VP9, merge with AAC and skip conversion. |
| Video on [vp9.mpd](http://127.0.0.1:47329/vp9.mpd) | Merge VP9 with AAC and convert only the video. |
| Audio on the post | A 320,000 bit/s MP3 with no video track. |
| Image on [cover](http://127.0.0.1:47329/cover) | Skip a 404 and invalid image, then preserve `two.png` byte for byte. Only cover URLs should be requested after the page. |
| Image on [no-cover](http://127.0.0.1:47329/no-cover) or [unavailable](http://127.0.0.1:47329/unavailable) | Localized missing-cover error. No file, video transfer or unrelated photo. |
| Image on the post | 640 × 360 JPEG. The first PNG carries an alpha channel with all pixels opaque. |
| Image on [two.png](http://127.0.0.1:47329/two.png) | A transparent PNG with the same SHA-256 as `two.png`. |
| Carousel on the post | JPEG first, transparent PNG second. Check the order and numbering. |

Inspect streams with `ffprobe -v error -show_entries stream=codec_name,width,height,avg_frame_rate,pix_fmt,bit_rate -of json <file>`. A direct [slower transfer](http://127.0.0.1:47329/slow.mp4) gives extra time to test cancellation. A cancelled job should leave no published file or staging folder.

The fixture exercises generic media extraction. It cannot establish compatibility with external social services.
