using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Downloads;

namespace Snatch.Tests;

public static class FormatTests
{
    private static void Check(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
    }

    private static string Option(string[] arguments, string flag)
    {
        int index = Array.IndexOf(arguments, flag);
        return index < 0 ? "" : arguments[index + 1];
    }

    public static async Task Run()
    {
        var source = MediaProbe.Parse("""
            {"streams":[
                {"index":0,"codec_type":"video","codec_name":"mjpeg","width":260,"height":260,"disposition":{"attached_pic":1}},
                {"index":1,"codec_type":"video","codec_name":"h264","width":1920,"height":1080,"pix_fmt":"yuv420p"},
                {"index":2,"codec_type":"audio","codec_name":"opus","sample_rate":"48000","channels":2}
            ],"format":{"format_name":"matroska,webm","duration":"4.8"}}
            """);
        Check(source.Video?.Index == 1 && source.Audio?.Index == 2 && source.Duration == 4.8, "Skip cover art.");
        Check(MediaNormalizer.SelectKind(MediaKind.Carousel, ".webm", source) == MediaKind.Video, "Mixed carousel.");
        var hybrid = MediaNormalizer.Arguments("item-001.mkv", "ready-001.mp4", ".mp4", source);
        Check(Option(hybrid, "-c:v") == "copy" && Option(hybrid, "-c:a") == "aac", "Keep compatible H.264.");
        Check(Option(hybrid, "-protocol_whitelist") == "file" && hybrid.Contains("-n") && hybrid.Contains("-nostdin"),
            "Only local, non-overwriting, noninteractive conversions.");
        Check(hybrid.Contains("0:1") && hybrid.Contains("0:2") && !hybrid.Contains("0:0"), "Use selected streams.");
        var mp4 = source with
        {
            Format = "mov,mp4,m4a,3gp,3g2,mj2", Brand = "isom", StreamCount = 2,
            Audio = new(1, "aac", 192000, 44100, 2), Video = source.Video! with { Index = 0 }
        };
        Check(MediaNormalizer.Matches(mp4, ".mp4", mp4), "Preserve compatible source unchanged.");
        Check(!MediaNormalizer.Matches(mp4 with { Audio = null }, ".mp4", mp4), "No silent loss of audio.");
        Check(!MediaNormalizer.Matches(mp4 with { Video = mp4.Video with { Width = 1280 } }, ".mp4", mp4), "No resize.");
        var vp9 = source with { Audio = mp4.Audio, Video = mp4.Video with { Codec = "vp9" } };
        var transcode = MediaNormalizer.Arguments("media.mkv", "ready.mp4", ".mp4", vp9);
        Check(Option(transcode, "-c:v") == "libx264" && Option(transcode, "-c:a") == "copy", "Keep compatible AAC.");
        Check(!transcode.Contains("-r") && !transcode.Contains("-s") && Option(transcode, "-fps_mode") == "passthrough",
            "Keep frame timestamps and dimensions.");

        var audio = MediaNormalizer.Arguments("media.mp4", "ready.mp3", ".mp3", mp4);
        Check(Option(audio, "-c:a") == "libmp3lame" && Option(audio, "-b:a") == "320k" && audio.Contains("-vn")
            && !audio.Contains("-ar"), "320 kbps MP3 with native sample rate.");
        var speech = source with { Video = null, Audio = new(0, "mp3", 64000, 8000, 1) };
        Check(Option(MediaNormalizer.Arguments("in.mp3", "out.mp3", ".mp3", speech), "-ar") == "32000",
            "MPEG-1 bitrate compatibility.");
        Check(MediaNormalizer.SelectKind(MediaKind.Carousel, ".webm", speech) == MediaKind.Audio, "Audio-only WebM.");
        Check(!MediaNormalizer.Matches(speech, ".mp3", speech), "Reject low bitrate as final MP3.");

        var photo = new MediaProbe("png_pipe", "", new(0, "png", 640, 360, "rgba"), null, null, 1, 0);
        Check(MediaNormalizer.SelectKind(MediaKind.Carousel, ".png", photo) == MediaKind.Image, "A still is not a video.");
        var jpeg = MediaNormalizer.Arguments("item.png", "ready.jpg", ".jpg", photo);
        var still = photo with { Format = "image2", Video = photo.Video! with { Codec = "mjpeg" } };
        Check(MediaNormalizer.Matches(still,".jpg",photo) && !MediaNormalizer.Matches(still,".png",photo),
            "Accept the generic image2 demuxer only with the intended codec.");
        Check(Option(jpeg, "-c:v") == "mjpeg" && Option(jpeg, "-q:v") == "1"
            && Option(jpeg, "-pix_fmt") == "yuvj444p", "High-quality JPEG without chroma subsampling.");
        var alpha = new byte[65537];
        Array.Fill(alpha, byte.MaxValue);
        Check(!await MediaNormalizer.ScanAlphaAsync(new MemoryStream(alpha), alpha.Length, CancellationToken.None),
            "Opaque RGBA needs JPEG.");
        alpha[^1]--;
        Check(await MediaNormalizer.ScanAlphaAsync(new MemoryStream(alpha), alpha.Length, CancellationToken.None),
            "One partially transparent pixel in another buffer must trigger PNG.");
        try
        {
            await MediaNormalizer.ScanAlphaAsync(new MemoryStream(alpha), alpha.Length + 1, CancellationToken.None);
            throw new Exception("Truncated plane must fail.");
        }
        catch (DownloadFailure failure) when (failure.Error == DownloadError.Processing) { }

        var auxiliary = photo with { AlphaIndex = 1 };
        var png = MediaNormalizer.Arguments("media.avif", "ready.png", ".png", auxiliary);
        Check(Option(png, "-filter_complex").Contains("alphamerge") && Option(png, "-c:v") == "png", "AVIF alpha.");
        try
        {
            MediaProbe.Parse("""{"streams":[{"index":5,"codec_name":"h264","codec_type":"video"}],"format":{}}""");
            throw new Exception("Invalid stream index must fail.");
        }
        catch (DownloadFailure failure) when (failure.Error == DownloadError.Processing) { }
    }
}
