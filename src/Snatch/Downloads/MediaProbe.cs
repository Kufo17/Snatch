using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Downloads;

internal sealed record VideoTrack(int Index, string Codec, int Width, int Height, string Pixels)
{
    internal bool Compatible => Codec == "h264" && (Pixels is "yuv420p" or "yuvj420p"
        || Pixels == "yuv444p" && (Width % 2 != 0 || Height % 2 != 0));
    internal bool DeepAlpha => Pixels is "rgba64be" or "rgba64le" or "ya16be" or "ya16le" or "gbrap16be" or "gbrap16le";
}

internal sealed record AudioTrack(int Index, string Codec, int BitRate, int SampleRate, int Channels);

internal sealed record MediaProbe(string Format, string Brand, VideoTrack? Video, AudioTrack? Audio,
    int? AlphaIndex, int StreamCount, double Duration)
{
    // A local file must never be interpreted as a playlist or a network URL.
    internal const string Formats =
        "mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,avi,flv,asf,mpegts,mpeg,mp3,aac,ogg,wav,flac,aiff," +
        "image2,jpeg_pipe,png_pipe,gif,bmp_pipe,webp_pipe,tiff_pipe,jpegxl_pipe,apng";

    internal static async Task<MediaProbe> ReadAsync(Transfer transfer, FileInfo file, CancellationToken token)
    {
        transfer.Profile?.Switch(PipelinePhase.Probing);
        if (!string.Equals(file.DirectoryName, transfer.Directory, StringComparison.OrdinalIgnoreCase)
            || !file.Exists || file.Length == 0 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)
            || file.Name.IndexOfAny([':', '%', '*', '?']) >= 0 || file.Name.StartsWith('-'))
            throw new DownloadFailure(DownloadError.Processing);

        var output = new StringBuilder();
        await ProcessRunner.RunAsync(transfer.Tools.Ffprobe, [
            "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", Formats,
            "-show_entries", "stream=index,codec_type,codec_name,width,height,pix_fmt,bit_rate,sample_rate,channels:" +
                "stream_disposition=attached_pic:stream_tags=title:format=format_name,duration:format_tags=major_brand",
            "-of", "json", file.Name
        ], transfer.Directory, line =>
        {
            if (output.Length + line.Length > 128_000) throw new DownloadFailure(DownloadError.Processing);
            output.AppendLine(line);
        }, TimeSpan.FromSeconds(45), token, DownloadError.Processing);
        return Parse(output.ToString());
    }

    internal static MediaProbe Parse(string json)
    {
        static string Text(JsonElement item, string key) =>
            item.TryGetProperty(key, out var value) ? value.ToString() : "";
        static int Number(JsonElement item, string key) =>
            int.TryParse(Text(item, key), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 0;
        static string Tag(JsonElement item, string key) =>
            item.TryGetProperty("tags", out var tags) ? Text(tags, key) : "";

        try
        {
            using var report = JsonDocument.Parse(json);
            var format = report.RootElement.GetProperty("format");
            var streams = report.RootElement.GetProperty("streams");
            double.TryParse(Text(format, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds);
            VideoTrack? video = null, alpha = null;
            AudioTrack? audio = null;
            foreach (var stream in streams.EnumerateArray())
            {
                string codec = Text(stream, "codec_name");
                if (codec is "" or "unknown") continue;
                int index = stream.GetProperty("index").GetInt32();
                if (index < 0 || index >= streams.GetArrayLength()) throw new DownloadFailure(DownloadError.Processing);
                if (Text(stream, "codec_type") == "audio")
                {
                    audio ??= new(index, codec, Number(stream, "bit_rate"), Number(stream, "sample_rate"),
                        Number(stream, "channels"));
                }
                if (Text(stream, "codec_type") != "video" || (stream.TryGetProperty("disposition", out var disposition)
                    && Number(disposition, "attached_pic") != 0)) continue;
                var track = new VideoTrack(index, codec, Number(stream, "width"), Number(stream, "height"),
                    Text(stream, "pix_fmt"));
                if (track.Width == 0 || track.Height == 0) continue;
                // HEIF and AVIF may store the alpha plane as an auxiliary monochrome stream.
                if (track.Pixels.StartsWith("gray", StringComparison.Ordinal) && Tag(stream, "title") == "Alpha")
                    alpha = track;
                else video ??= track;
            }
            if (video == null && audio == null) throw new DownloadFailure(DownloadError.Unavailable);
            if (alpha != null && (alpha.Width != video?.Width || alpha.Height != video.Height))
                throw new DownloadFailure(DownloadError.Processing);
            return new(Text(format, "format_name"), Tag(format, "major_brand"), video, audio, alpha?.Index,
                streams.GetArrayLength(), double.IsFinite(seconds) ? seconds : 0);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new DownloadFailure(DownloadError.Processing);
        }
    }
}
