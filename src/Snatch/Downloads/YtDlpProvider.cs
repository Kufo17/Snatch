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
    internal static string[] Arguments(ToolPaths tools, string url, bool audio, string stem = "media")
    {
        // Keep the best native stream until the single common conversion step.
        string[] formats = audio
            ? ["--format", "ba/b"]
            : ["--format", "bv*+ba/b/bv", "--merge-output-format", "mp4/mkv"];
        return [
            "--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--no-cache-dir",
            "--no-js-runtimes", "--js-runtimes", "deno:" + tools.Deno,
            "--ffmpeg-location", Path.GetDirectoryName(tools.Ffmpeg)!,
            "--no-playlist", "--playlist-items", "1", "--lazy-playlist", "--match-filter", "!is_live",
            "--abort-on-unavailable-fragments", "--retries", "0", "--fragment-retries", "0",
            "--extractor-retries", "0", "--socket-timeout", "25", "--concurrent-fragments", "3",
            "--windows-filenames", "--no-overwrites", "--no-simulate", "--encoding", "utf-8",
            "--output", stem + ".%(ext)s", "--output-na-placeholder", "null",
            "--print", "after_move:RESULT [%(filepath)j,%(title)j,%(uploader,artist,channel)j,%(id)j]",
            "--newline", "--progress", "--progress-delta", "0.15",
            "--progress-template", "download:DATA %(progress.downloaded_bytes)s %(progress.total_bytes)s " +
                "%(progress.total_bytes_estimate)s %(progress.speed)s",
            "--progress-template", "postprocess:PROCESS",
            .. formats, "--", url
        ];
    }

    internal static JobUpdate? ParseProgress(string line, DownloadRequest job)
    {
        static long? Number(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is > 0 and < long.MaxValue
                ? (long)n : null;
        if (line == "PROCESS") return job.Status(JobStage.Processing);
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
        await ProcessRunner.RunAsync(transfer.Tools.YtDlp, args, transfer.Directory, line =>
        {
            if (ParseProgress(line, transfer.Job) is { } progress) transfer.Report(progress);
            else if (line.StartsWith("RESULT ", StringComparison.Ordinal))
            {
                if (result != null) throw new DownloadFailure(DownloadError.TooBroad);
                result = ReadResult(line[7..]);
                if (Path.GetFileNameWithoutExtension(result.Path) != stem)
                    throw new DownloadFailure(DownloadError.Processing);
            }
        }, TimeSpan.FromHours(12), token);
        return result ?? throw new DownloadFailure(DownloadError.Unavailable);
    }
}
