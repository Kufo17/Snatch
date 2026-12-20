using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Item = Snatch.Downloads.GalleryProvider.Item;

namespace Snatch.Downloads;

internal static class CoverDownloader
{
    private static bool On(Uri uri, string domain) => uri.IdnHost == domain ||
        uri.IdnHost.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    internal static string YouTubeId(Uri page)
    {
        var parts = page.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (On(page, "youtu.be") && parts is [var id]) return id;
        if (!On(page, "youtube.com")) return "";
        if (parts is ["shorts" or "embed" or "live", var video]) return video;
        if (parts is ["watch"])
            foreach (var part in page.Query.Split('?', '&'))
                if (part.StartsWith("v=", StringComparison.Ordinal)) return part[2..];
        return "";
    }

    // These paths identify a single video without needing a gallery lookup. Ambiguous posts
    // (Instagram /p/, X statuses, etc.) still go through the original photo selector first.
    internal static bool IsVideoPage(Uri page)
    {
        if (YouTubeId(page) != "") return true;
        var parts = page.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (On(page, "instagram.com")) return parts is ["reel" or "reels", _];
        if (On(page, "tiktok.com")) return parts is [_, "video", _] or ["v", _];
        if (On(page, "facebook.com")) return parts is ["reel", _] or [_, "videos", _]
            || parts is ["watch"] && page.Query.Split('?', '&').Any(q => q.StartsWith("v=", StringComparison.Ordinal));
        if (On(page, "vimeo.com")) return parts.Length > 0 && parts[0].All(char.IsAsciiDigit)
            || parts is ["video", _];
        return false;
    }

    // Untrusted page markup is same-origin only, apart from each platform's image CDNs.
    internal static bool Allowed(Uri page, Uri candidate, bool native = false)
    {
        if (candidate.UserInfo != "" || candidate.Scheme is not ("http" or "https")) return false;
        if (page.GetLeftPart(UriPartial.Authority) == candidate.GetLeftPart(UriPartial.Authority)) return true;
        if (candidate.Scheme != "https" || !candidate.IsDefaultPort) return false;
        // Native site adapters may use their own external image hosts. Do not accept an
        // arbitrary IP address, local host name or custom port from a remote post.
        if (native && candidate.HostNameType == UriHostNameType.Dns && !candidate.IsLoopback
            && candidate.IdnHost.Contains('.') && !On(candidate, "local") && !On(candidate, "localhost")) return true;
        return (On(page, "youtube.com") || On(page, "youtu.be")) && On(candidate, "ytimg.com")
            || On(page, "instagram.com") && (On(candidate, "cdninstagram.com") || On(candidate, "fbcdn.net"))
            || On(page, "facebook.com") && On(candidate, "fbcdn.net")
            || (On(page, "x.com") || On(page, "twitter.com")) && On(candidate, "twimg.com")
            || On(page, "vimeo.com") && On(candidate, "vimeocdn.com")
            || On(page, "tiktok.com") && (On(candidate, "tiktokcdn.com") || On(candidate, "tiktokcdn-us.com")
                || On(candidate, "tiktokcdn-eu.com") || On(candidate, "tiktok.com"));
    }

    internal static async Task<OutputFile> DownloadAsync(Transfer transfer, CancellationToken token,
        Item? video = null, string? html = null, DownloadError original = DownloadError.Unsupported)
    {
        var page = transfer.Source;
        bool identified = video != null || IsVideoPage(page);
        var tried = new HashSet<Uri>();
        DownloadError error = original;
        async Task<OutputFile?> TryAsync(VideoCover? cover, int limit)
        {
            if (cover == null) return null;
            identified = true;
            foreach (var uri in cover.Candidates)
            {
                token.ThrowIfCancellationRequested();
                if (tried.Count >= limit) break;
                if (!tried.Add(uri)) continue;
                try
                {
                    transfer.Profile?.Switch(PipelinePhase.Downloading);
                    transfer.Report(transfer.Job.Status(JobStage.Downloading));
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(20));
                    var file = await DirectMedia.SaveAsync(transfer, new(uri, cover.Info),
                        $"cover-{tried.Count}", 1, 1, deadline.Token, cover: true);
                    var probe = await MediaProbe.ReadAsync(transfer, new FileInfo(file.Path), token);
                    if (probe.Video != null && probe.Audio == null) return file with { Probe = probe };
                }
                catch (Exception ex) when (!token.IsCancellationRequested && DownloadQueue.Classify(ex) is
                    DownloadError.Unsupported or DownloadError.Network or DownloadError.Restricted or
                    DownloadError.Unavailable or DownloadError.Processing)
                {
                    if (DownloadQueue.Classify(ex) == DownloadError.Network) error = DownloadError.Network;
                }
            }
            return null;
        }

        // Reserve room for a gallery poster and page metadata even if every native link fails.
        const int nativeLimit = 8;
        try
        {
            transfer.Profile?.Switch(PipelinePhase.Extracting);
            if (await TryAsync(await YtDlpProvider.ReadCoverAsync(transfer, token), nativeLimit) is { } native)
                return native;
        }
        catch (Exception ex) when (!token.IsCancellationRequested && DownloadQueue.Classify(ex) is
            DownloadError.Extractor or DownloadError.Unsupported or DownloadError.Unavailable or
            DownloadError.Restricted or DownloadError.Network)
        {
            var reason = DownloadQueue.Classify(ex);
            if (reason is DownloadError.Restricted or DownloadError.Network) error = reason;
        }
        if (video?.Poster is { } poster && Allowed(page, poster) &&
            await TryAsync(new(video.Info, [poster]), nativeLimit + 1) is { } gallery) return gallery;

        try
        {
            html ??= await DirectMedia.ReadPageAsync(page, true, token);
            if (html != null && await TryAsync(CoverMetadata.FromHtml(html, page), nativeLimit + 2) is { } fallback)
                return fallback;
        }
        catch (DownloadFailure failure) when (failure.Error is DownloadError.Unsupported or
            DownloadError.Unavailable or DownloadError.Restricted)
        {
            if (failure.Error == DownloadError.Restricted) error = failure.Error;
        }
        token.ThrowIfCancellationRequested();
        if (identified && error is not (DownloadError.Network or DownloadError.Restricted))
            error = DownloadError.MissingCover;
        throw new DownloadFailure(error);
    }
}
