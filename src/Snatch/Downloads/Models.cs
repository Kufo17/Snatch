using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;

namespace Snatch.Downloads;

public enum MediaKind { Video, Audio, Image, Carousel }
public enum JobStage
{
    Queued, Preparing, Extracting, Downloading, Merging, Probing, Converting, Finalizing,
    Retrying, Completed, Cancelled, Failed
}
public enum DownloadError
{
    InvalidUrl, Unsupported, Unavailable, Restricted, Network, RateLimit, DiskFull,
    Destination, Permission, Dependency, Processing, Extractor, TooBroad, Unknown, MissingCover
}

public sealed record JobUpdate(Guid Id, MediaKind Kind, JobStage Stage, double? Percent = null,
    long Bytes = 0, double BytesPerSecond = 0, DownloadError? Error = null,
    string? Detail = null, long? TotalBytes = null, TimeSpan? Remaining = null,
    string? FileName = null, string? SavedPath = null);

public sealed record DownloadOptions
{
    public string Folder { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Snatch");
    public string Template { get; init; } = "{title}";
}

internal sealed record DownloadRequest(Guid Id, string Url, MediaKind Kind, DownloadOptions Options)
{
    internal JobUpdate Status(JobStage stage, string? detail = null) => new(Id, Kind, stage, Detail: detail);

    internal string Name(MediaInfo info, Uri source, int index = 1) =>
        FileNaming.Render(Options.Template, info, FileNaming.Source(source), index, Kind == MediaKind.Carousel);

    internal JobUpdate Progress(long bytes, long? total, double speed, int index = 1, int count = 1)
    {
        double? percent = total is > 0
            ? 100 * (index - 1 + Math.Clamp((double)bytes / total.Value, 0, 1)) / count
            : null;
        return new(Id, Kind, JobStage.Downloading, percent, Math.Max(0, bytes),
            double.IsFinite(speed) ? Math.Max(0, speed) : 0, TotalBytes: total is > 0 ? total : null);
    }
}

internal sealed record MediaInfo(string Title, string Author, string Id);
internal sealed record OutputFile(string Path, MediaInfo Info, MediaProbe? Probe = null);
internal sealed record Transfer(DownloadRequest Job, Uri Source, ToolPaths Tools, string Directory,
    Action<JobUpdate> Report, PipelineProfile? Profile = null);

internal interface IMediaProvider
{
    Task<IReadOnlyList<OutputFile>> DownloadAsync(Transfer transfer, CancellationToken token);
}

internal sealed class DownloadFailure(DownloadError error) : Exception(error.ToString())
{
    public DownloadError Error { get; } = error;
}
