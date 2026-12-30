using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;

namespace Snatch.Downloads;

internal sealed class DownloadPipeline(DependencyManager manager, Action<PipelineProfile>? observe = null)
{
    private sealed class ToolProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private static readonly IMediaProvider Video = new YtDlpProvider();
    private static readonly IMediaProvider Gallery = new GalleryProvider();

    internal static Uri WebAddress(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 16384 || url.Any(char.IsControl)
            || !Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")
            || address.UserInfo.Length != 0 || address.Host.Length == 0)
            throw new DownloadFailure(DownloadError.InvalidUrl);
        return address;
    }

    internal async Task RunAsync(DownloadRequest job, Action<JobUpdate> report, CancellationToken token)
    {
        using var profile = observe == null ? null : new PipelineProfile(observe);
        var source = WebAddress(job.Url);
        string destination = FileNaming.Destination(job.Options);
        Directory.CreateDirectory(destination);
        report(job.Status(JobStage.Preparing));
        ToolPaths tools;
        try
        {
            tools = await manager.EnsureAsync(new ToolProgress(name => report(job.Status(JobStage.Preparing, name))), token);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or HttpRequestException or
            UnauthorizedAccessException) && DownloadQueue.Classify(ex) != DownloadError.DiskFull)
        {
            throw new DownloadFailure(DownloadError.Dependency);
        }

        string stagingPath = Path.Combine(destination, ".snatch-" + Guid.NewGuid().ToString("N"));
        var staging = Directory.CreateDirectory(stagingPath);
        if (staging.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new DownloadFailure(DownloadError.Destination);
        try
        {
            staging.Attributes |= FileAttributes.Hidden;
            var transfer = new Transfer(job, source, tools, stagingPath, report, profile);
            profile?.Switch(PipelinePhase.Extracting);
            report(job.Status(JobStage.Extracting));
            var provider = job.Kind is MediaKind.Video or MediaKind.Audio ? Video : Gallery;
            var outputs = await provider.DownloadAsync(transfer, token);
            if (outputs.Count == 0 || (job.Kind != MediaKind.Carousel && outputs.Count != 1))
                throw new DownloadFailure(DownloadError.Unavailable);
            var ready = new List<OutputFile>(outputs.Count);
            foreach (var output in outputs)
            {
                report(job.Status(JobStage.Probing) with { FileName = job.Name(output.Info, source, ready.Count + 1) });
                ready.Add(await MediaNormalizer.PrepareAsync(transfer, output, ready.Count + 1, token));
            }

            // Commit only after the entire post is verified. Never roll back by deleting user-visible files.
            token.ThrowIfCancellationRequested();
            profile?.Switch(PipelinePhase.Finalizing);
            report(job.Status(JobStage.Finalizing));
            var written = new List<string>();
            for (int i = 0; i < ready.Count; i++)
            {
                var stem = FileNaming.Render(job.Options.Template, ready[i].Info,
                    FileNaming.Source(source), i + 1, job.Kind == MediaKind.Carousel);
                written.Add(FileNaming.Publish(ready[i].Path, destination, stem));
            }
            if (written.Any(path => !File.Exists(path)))
                throw new DownloadFailure(DownloadError.Destination);
            report(job.Status(JobStage.Finalizing) with {
                FileName = Path.GetFileName(written[0]), SavedPath = written[0]
            });
        }
        finally
        {
            try { Directory.Delete(stagingPath, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static bool IsImage(string ext) => ext is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or
        ".webp" or ".avif" or ".heic" or ".heif" or ".tiff" or ".tif" or ".jxl";

    internal static bool IsVideo(string ext) => ext is ".mp4" or ".m4v" or ".mov" or ".mkv" or ".webm" or
        ".avi" or ".flv" or ".wmv" or ".ts" or ".mpeg" or ".mpg" or ".3gp" or ".ogv";

    internal static bool IsAudio(string ext) => ext is ".mp3" or ".aac" or ".m4a" or ".m4b" or ".ogg" or
        ".oga" or ".opus" or ".wav" or ".alac" or ".flac" or ".aiff" or ".wma" or ".webm" or ".mka";
}
