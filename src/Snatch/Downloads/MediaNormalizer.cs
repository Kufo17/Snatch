using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Downloads;

/// <summary>Normalizes verified local provider output once, before any file becomes user-visible.</summary>
internal static class MediaNormalizer
{
    private const int Mp3Bitrate = 320_000;
    private static int _activeEncodes;

    internal static async Task<OutputFile> PrepareAsync(Transfer transfer, OutputFile output, int number,
        CancellationToken token)
    {
        var input = new FileInfo(output.Path);
        string extension = input.Extension.ToLowerInvariant();
        if (!DownloadPipeline.IsImage(extension) && !DownloadPipeline.IsAudio(extension) && !DownloadPipeline.IsVideo(extension))
            throw new DownloadFailure(DownloadError.Processing);

        var source = output.Probe ?? await MediaProbe.ReadAsync(transfer, input, token);
        MediaKind kind = SelectKind(transfer.Job.Kind, extension, source);
        bool alpha = kind == MediaKind.Image && await HasTransparencyAsync(transfer, input, source, token);
        string target = kind switch
        {
            MediaKind.Audio => ".mp3",
            MediaKind.Video => ".mp4",
            _ => alpha ? ".png" : ".jpg"
        };
        var final = new FileInfo(Path.Combine(transfer.Directory, $"ready-{number:D3}" + target));
        if (Matches(source, target, source))
        {
            if (extension == target) return output;
            input.MoveTo(final.FullName);
        }
        else
        {
            bool encode = target == ".mp4" && source.Video is { Compatible: false };
            bool remux = target == ".mp4" && !encode && source.Audio is null or { Codec: "aac" };
            var stage = remux ? JobStage.Merging : JobStage.Converting;
            transfer.Report(transfer.Job.Status(stage));
            int active = encode ? Interlocked.Increment(ref _activeEncodes) : 0;
            try
            {
                var encoder = VideoEncoder.Software;
                if (encode && WorthHardwareStartup(source))
                {
                    transfer.Profile?.Switch(PipelinePhase.SelectingEncoder);
                    encoder = await VideoEncoders.SelectAsync(transfer, source.Video!, token);
                }
                await RunWithFallbackAsync(encoder, ConvertAsync, failed =>
                {
                    VideoEncoders.Failed(transfer, failed);
                    // A failed driver may leave a partial output. Never reuse or overwrite it.
                    final = new FileInfo(Path.Combine(transfer.Directory, $"retry-{number:D3}.mp4"));
                    transfer.Report(transfer.Job.Status(stage));
                }, token);
            }
            finally
            {
                if (encode) Interlocked.Decrement(ref _activeEncodes);
            }

            async Task ConvertAsync(VideoEncoder encoder)
            {
                int concurrent = Math.Max(active, Volatile.Read(ref _activeEncodes));
                var arguments = Arguments(input.Name, final.Name, target, source, encoder, concurrent);
                var progress = new ConversionProgress(source.Duration);
                transfer.Profile?.Switch(remux ? PipelinePhase.Merging : PipelinePhase.Converting);
                await ProcessRunner.RunAsync(transfer.Tools.Ffmpeg, arguments, transfer.Directory, line =>
                {
                    if (kind != MediaKind.Image && progress.Read(line) is { } update)
                        transfer.Report(new(transfer.Job.Id, transfer.Job.Kind, stage, update.Percent, Remaining: update.Remaining));
                }, TimeSpan.FromHours(12), token, DownloadError.Processing);
                var result = await MediaProbe.ReadAsync(transfer, final, token);
                if (!Matches(result, target, source)) throw new DownloadFailure(DownloadError.Processing);
            }
        }
        return new(final.FullName, output.Info);
    }

    // Starting a driver costs more than encoding a handful of small frames in software.
    internal static bool WorthHardwareStartup(MediaProbe source) => source.Video is { } v &&
        (source.Duration <= 0 || source.Duration * v.Width * v.Height >= 2d * 1280 * 720);

    internal static async Task RunWithFallbackAsync(VideoEncoder selected, Func<VideoEncoder, Task> run,
        Action<VideoEncoder> failed, CancellationToken token)
    {
        try { await run(selected); }
        catch (DownloadFailure ex) when (selected != VideoEncoder.Software && !token.IsCancellationRequested
            && ex.Error is DownloadError.Processing or DownloadError.Unavailable)
        {
            token.ThrowIfCancellationRequested();
            failed(selected);
            await run(VideoEncoder.Software);
        }
    }

    internal static MediaKind SelectKind(MediaKind requested, string extension, MediaProbe source)
    {
        bool photo = DownloadPipeline.IsImage(extension);
        if (requested == MediaKind.Carousel)
            requested = photo ? MediaKind.Image : source.Video != null ? MediaKind.Video : MediaKind.Audio;
        return requested switch
        {
            MediaKind.Audio when source.Audio != null => MediaKind.Audio,
            MediaKind.Video when !photo && source.Video != null => MediaKind.Video,
            MediaKind.Image when photo && source.Video != null => MediaKind.Image,
            _ => throw new DownloadFailure(DownloadError.Unavailable)
        };
    }

    internal static bool Matches(MediaProbe media, string target, MediaProbe source)
    {
        if (target == ".mp3")
            return media.Format == "mp3" && media.Audio is { Codec: "mp3", BitRate: Mp3Bitrate } && media.Video == null;
        if (media.Video is not { } video || source.Video is not { } original) return false;
        if (video.Width != original.Width || video.Height != original.Height) return false;
        return target switch
        {
            ".mp4" => media.Format.StartsWith("mov,mp4,", StringComparison.Ordinal)
                && media.Brand is "isom" or "mp41" or "mp42" or "avc1" or "iso2" or "iso3" or "iso4"
                    or "iso5" or "iso6" or "iso7" or "iso8" or "iso9" or "M4V "
                && video.Compatible
                && (source.Audio == null ? media.Audio == null : media.Audio?.Codec == "aac")
                && media.StreamCount == (source.Audio == null ? 1 : 2),
            // FFprobe can select the generic still-image demuxer based on the source bytes.
            ".png" => media.Format is "png_pipe" or "image2" && video.Codec == "png",
            ".jpg" => media.Format is "jpeg_pipe" or "image2" && video.Codec == "mjpeg",
            _ => false
        };
    }

    private static string[] Input(string name, int decoderThreads = 3) => [
        "-nostdin", "-hide_banner", "-v", "error", "-nostats", "-n", "-xerror",
        "-protocol_whitelist", "file", "-format_whitelist", MediaProbe.Formats,
        "-threads", decoderThreads.ToString(CultureInfo.InvariantCulture), "-noautorotate", "-i", name
    ];

    internal static string[] Arguments(string sourceName, string outputName, string target, MediaProbe media,
        VideoEncoder encoder = VideoEncoder.Software, int activeEncodes = 1)
    {
        int decoders = target == ".mp4" && media.Video is { Compatible: false }
            ? Math.Clamp(Environment.ProcessorCount / Math.Max(1, activeEncodes), 1,
                encoder == VideoEncoder.Software ? 3 : 8) : 2;
        var args = new List<string>(Input(sourceName, decoders))
        {
            "-map_metadata", "-1", "-map_chapters", "-1", "-sn", "-dn", "-stats_period", "0.25", "-progress", "pipe:1"
        };
        var audio = media.Audio;
        if (target == ".mp3" && audio != null)
        {
            args.AddRange(["-map", $"0:{audio.Index}", "-vn", "-c:a", "libmp3lame", "-b:a", "320k"]);
            if (audio.Channels > 2) args.AddRange(["-ac", "2"]);
            // MPEG-2/2.5 Layer III cannot represent 320 kbps. Use the lowest MPEG-1 rate when necessary.
            if (audio.SampleRate is > 0 and < 32000) args.AddRange(["-ar", "32000"]);
        }
        else if (target == ".mp4" && media.Video is { } video)
        {
            args.AddRange(["-map", $"0:{video.Index}"]);
            if (video.Compatible) args.AddRange(["-c:v", "copy"]);
            else args.AddRange(VideoEncoders.Arguments(encoder, video, activeEncodes));
            if (audio != null)
            {
                args.AddRange(["-map", $"0:{audio.Index}"]);
                if (audio.Codec == "aac") args.AddRange(["-c:a", "copy"]);
                else args.AddRange(["-c:a", "aac", "-b:a", audio.Channels > 2 ? "384k" : "256k"]);
            }
            // Local playback doesn't require a second full-file pass to relocate the MP4 index.
        }
        else if (target is ".jpg" or ".png" && media.Video is { } image)
        {
            if (target == ".png" && media.AlphaIndex is int alpha)
                args.AddRange(["-filter_complex", $"[0:{image.Index}][0:{alpha}]alphamerge[rgba]", "-map", "[rgba]"]);
            else args.AddRange(["-map", $"0:{image.Index}"]);
            args.AddRange(["-frames:v", "1", "-threads:v", "2", "-an"]);
            if (target == ".png")
                args.AddRange(["-c:v", "png", "-pix_fmt", image.DeepAlpha ? "rgba64be" : "rgba"]);
            else
                args.AddRange(["-c:v", "mjpeg", "-q:v", "1", "-pix_fmt", "yuvj444p"]);
        }
        else throw new DownloadFailure(DownloadError.Processing);
        args.Add(outputName);
        return args.ToArray();
    }

    private static async Task<bool> HasTransparencyAsync(Transfer transfer, FileInfo input, MediaProbe media,
        CancellationToken token)
    {
        var image = media.Video!;
        if (media.AlphaIndex == null && (image.Codec == "mjpeg" ||
            image.Pixels is "rgb24" or "bgr24" or "gray" or "yuv420p" or "yuv444p" or "rgb48be")) return false;
        // A PNG can have an unused alpha channel. Scan actual alpha samples in bounded chunks.
        // Palette images need expansion. Preserve all 16 bits for deep RGBA sources.
        bool deep = image.DeepAlpha && media.AlphaIndex == null;
        var args = new List<string>(Input(input.Name)) { "-map", $"0:{media.AlphaIndex ?? image.Index}" };
        if (media.AlphaIndex == null) args.AddRange(["-vf", deep ? "alphaextract" : "format=rgba,alphaextract"]);
        args.AddRange(["-frames:v", "1", "-pix_fmt", deep ? "gray16le" : "gray", "-c:v", "rawvideo",
            "-f", "rawvideo", "pipe:1"]);
        bool transparent = false;
        await ProcessRunner.RunAsync(transfer.Tools.Ffmpeg, args, transfer.Directory, _ => { },
            TimeSpan.FromMinutes(2), token, DownloadError.Processing, async (stream, stop) =>
            {
                transparent = await ScanAlphaAsync(stream, (long)image.Width * image.Height * (deep ? 2 : 1), stop);
            });
        return transparent;
    }

    internal static async Task<bool> ScanAlphaAsync(Stream stream, long expected, CancellationToken token)
    {
        var buffer = new byte[65536];
        bool transparent = false;
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            expected -= count;
            if (expected < 0) break;
            if (buffer.AsSpan(0, count).IndexOfAnyExcept(byte.MaxValue) >= 0) transparent = true;
        }
        if (expected != 0) throw new DownloadFailure(DownloadError.Processing);
        return transparent;
    }
}
