using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;

namespace Snatch.Downloads;

internal sealed class YtDlpProvider : IMediaProvider
{
    private static string[] Common(ToolPaths tools) => [
        "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-cache-dir",
        "--no-js-runtimes", "--js-runtimes", "deno:" + tools.Deno,
        "--ffmpeg-location", Path.GetDirectoryName(tools.Ffmpeg)!,
        "--no-playlist", "--playlist-items", "1", "--lazy-playlist", "--match-filter", "!is_live",
        "--retries", "0", "--extractor-retries", "0", "--socket-timeout", "25", "--encoding", "utf-8"
    ];

    // Native adapters only. A generic page image need not belong to the video.
    internal static string[] CoverArguments(ToolPaths tools, Uri page) => [
        .. Common(tools), "--simulate", "--skip-download", "--no-check-formats", "--ignore-no-formats-error",
        "--use-extractors", "default,-generic", "--print",
        "%(.{_type,extractor,webpage_url,title,uploader,id,thumbnail,thumbnails,vcodec,video_ext,playlist_index,width,height,ext,media_type})j",
        "--", page.AbsoluteUri
    ];

    internal static async Task<VideoCover?> ReadCoverAsync(Transfer transfer, CancellationToken token)
    {
        VideoCover? result = null;
        await ProcessRunner.RunAsync(transfer.Tools.YtDlp, CoverArguments(transfer.Tools, transfer.Source),
            transfer.Directory, line =>
            {
                if (line.StartsWith('{')) result = CoverMetadata.FromYtDlp(line, transfer.Source);
            }, TimeSpan.FromMinutes(2), token);
        return result;
    }

    internal static string[] Arguments(ToolPaths tools, string url, bool audio, string stem = "media")
    {
        // Prefer AVC and AAC only after picture dimensions, frame rate, dynamic range
        // and the extractor's quality tier. A hard codec filter could discard 4K or 60 fps.
        // Keep audio-only requests independent of the MP4 playback preferences.
        string[] formats = audio
            ? ["--format", "ba/b"]
            : ["--format", "bv*+ba/b/bv", "--merge-output-format", "mp4/mkv",
               "--format-sort", "res,fps,hdr:12,height,width,lang,quality,+vcodec:avc,channels,abr,+acodec:m4a"];
        return [
            .. Common(tools), "--abort-on-unavailable-fragments", "--fragment-retries", "0",
            "--concurrent-fragments", "3", "--windows-filenames", "--no-overwrites", "--no-simulate",
            "--output", stem + ".%(ext)s", "--output-na-placeholder", "null",
            "--print", "before_dl:NAME [%(title)j,%(uploader,artist,channel)j,%(id)j]",
            "--print", "before_dl:STAGE DOWNLOAD",
            "--print", "after_move:RESULT [%(filepath)j,%(title)j,%(uploader,artist,channel)j,%(id)j]",
            "--newline", "--progress", "--progress-delta", "0.15",
            "--progress-template", "download:DATA %(progress.downloaded_bytes)s %(progress.total_bytes)s " +
                "%(progress.total_bytes_estimate)s %(progress.speed)s",
            "--progress-template", "postprocess:POST %(progress.postprocessor)s %(progress.status)s",
            .. formats, "--", url
        ];
    }

    internal static JobUpdate? ParseProgress(string line, DownloadRequest job)
    {
        static long? Number(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is > 0 and < long.MaxValue
                ? (long)n : null;
        if (line == "STAGE DOWNLOAD") return job.Status(JobStage.Downloading);
        if (line == "POST Merger started") return job.Status(JobStage.Merging);
        if (!line.StartsWith("DATA ", StringComparison.Ordinal)) return null;
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || Number(parts[1]) is not { } bytes) return null;
        return job.Progress(bytes, Number(parts[2]) ?? Number(parts[3]), Number(parts[4]) ?? 0);
    }

    internal static OutputFile ReadResult(string json)
    {
        try
        {
            var fields = JsonSerializer.Deserialize<string?[]>(json);
            if (fields is not [string path, var title, var author, var id])
                throw new DownloadFailure(DownloadError.Extractor);
            return new(path, new(title ?? "", author ?? "", id ?? ""));
        }
        catch (JsonException) { throw new DownloadFailure(DownloadError.Extractor); }
    }

    public async Task<IReadOnlyList<OutputFile>> DownloadAsync(Transfer transfer, CancellationToken token) =>
        [await DownloadItemAsync(transfer, transfer.Source, "media", token)];

    internal static async Task<OutputFile> DownloadItemAsync(Transfer transfer, Uri uri, string stem,
        CancellationToken token, bool audioOnly = false)
    {
        OutputFile? result = null;
        var args = Arguments(transfer.Tools, uri.AbsoluteUri, transfer.Job.Kind == MediaKind.Audio || audioOnly, stem);
        transfer.Profile?.Switch(PipelinePhase.Extracting);
        if (transfer.Job.Kind == MediaKind.Carousel)
            transfer.Report(transfer.Job.Status(JobStage.Extracting));
        // yt-dlp splits download and postprocessor progress between stdout and stderr.
        // Serialize both readers so a late DATA packet cannot undo a merge transition.
        object gate = new();
        bool merging = false;
        void Receive(string line)
        {
            lock (gate) Handle(line);
        }
        void Handle(string line)
        {
            if (line.StartsWith("NAME ", StringComparison.Ordinal))
            {
                // Metadata is optional and must never cause a transfer to fail.
                try
                {
                    if (JsonSerializer.Deserialize<string?[]>(line[5..]) is [var title,var author,var id])
                    {
                        var name = transfer.Job.Name(new(title ?? "",author ?? "",id ?? ""),transfer.Source);
                        transfer.Report(transfer.Job.Status(JobStage.Downloading) with { FileName = name });
                    }
                }
                catch (JsonException) { }
            }
            else if (ParseProgress(line, transfer.Job) is { } progress)
            {
                if (merging || result != null) return;
                merging = progress.Stage == JobStage.Merging;
                transfer.Profile?.Switch(progress.Stage == JobStage.Merging
                    ? PipelinePhase.Merging : PipelinePhase.Downloading);
                transfer.Report(progress);
            }
            else if (line == "POST Merger finished") transfer.Profile?.Switch(PipelinePhase.Finalizing);
            else if (line.StartsWith("RESULT ", StringComparison.Ordinal))
            {
                transfer.Profile?.Switch(PipelinePhase.Finalizing);
                if (result != null) throw new DownloadFailure(DownloadError.TooBroad);
                result = ReadResult(line[7..]);
                if (Path.GetFileNameWithoutExtension(result.Path) != stem)
                    throw new DownloadFailure(DownloadError.Processing);
            }
        }
        await ProcessRunner.RunAsync(transfer.Tools.YtDlp, args, transfer.Directory, Receive,
            TimeSpan.FromHours(12), token, standardError: line =>
            {
                if (line is "POST Merger started" or "POST Merger finished") Receive(line);
            });
        return result ?? throw new DownloadFailure(DownloadError.Unavailable);
    }
}
