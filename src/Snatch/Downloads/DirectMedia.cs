using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Item = Snatch.Downloads.GalleryProvider.Item;

namespace Snatch.Downloads;

internal static partial class DirectMedia
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseCookies = false, AllowAutoRedirect = false, MaxResponseDrainSize = 0,
        ConnectTimeout = TimeSpan.FromSeconds(20), PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }) { Timeout = TimeSpan.FromSeconds(40) };

    internal static Item ItemFrom(Uri source)
    {
        var title = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(source.AbsolutePath));
        var ext = Path.GetExtension(source.AbsolutePath).ToLowerInvariant();
        return new(source, new(title, "", title), DownloadPipeline.IsVideo(ext),
            Audio: DownloadPipeline.IsAudio(ext) && !DownloadPipeline.IsVideo(ext));
    }

    private static async Task<HttpResponseMessage> OpenAsync(Uri source, CancellationToken token)
    {
        for (int redirects = 0; redirects <= 5; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, source);
            request.Headers.UserAgent.ParseAdd("Snatch/" + Updates.AppUpdater.CurrentVersion);
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            response.Dispose();
            if (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Redirect or
                HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
                && response.Headers.Location is { } location &&
                Uri.TryCreate(source, location, out var next) && source.GetLeftPart(UriPartial.Authority) == next.GetLeftPart(UriPartial.Authority))
            {
                source = DownloadPipeline.WebAddress(next.AbsoluteUri);
                continue;
            }
            throw new DownloadFailure(DownloadQueue.HttpFailure((int)response.StatusCode));
        }
        throw new DownloadFailure(DownloadError.Unsupported);
    }

    // Only structured metadata. Do not enumerate page images, scripts, links or arbitrary embedded URLs.
    [GeneratedRegex("""<script\b[^>]*\btype\s*=\s*["']application/ld\+json["'][^>]*>(.*?)</script\s*>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, 500)]
    private static partial Regex LinkedData();

    internal static List<Item> ParseGallery(Uri source, string html)
    {
        var entries = new List<Item>();
        foreach (Match script in LinkedData().Matches(html))
        {
            try
            {
                using var json = JsonDocument.Parse(script.Groups[1].Value);
                var data = json.RootElement;
                if (GalleryProvider.Value(data, "@type") != "ImageGallery" ||
                    !data.TryGetProperty("image", out var images) || images.ValueKind != JsonValueKind.Array)
                    continue;
                if (entries.Count > 0 || images.GetArrayLength() > GalleryProvider.Limit)
                    throw new DownloadFailure(DownloadError.TooBroad);
                var title = GalleryProvider.Value(data, "name", "headline");
                var author = GalleryProvider.Value(data, "author", "creator");
                foreach (var image in images.EnumerateArray())
                {
                    var path = image.ValueKind == JsonValueKind.String ? image.GetString() :
                        GalleryProvider.Value(image, "contentUrl", "url");
                    if (string.IsNullOrWhiteSpace(path) || !Uri.TryCreate(source, path, out var uri)
                        || uri.GetLeftPart(UriPartial.Authority) != source.GetLeftPart(UriPartial.Authority))
                        throw new DownloadFailure(DownloadError.Unsupported);
                    var item = ItemFrom(DownloadPipeline.WebAddress(uri.AbsoluteUri));
                    entries.Add(item with { Info = new(title == "" ? item.Info.Title : title, author, item.Info.Id) });
                }
            }
            catch (JsonException) { }
        }
        return entries;
    }

    // A null page denotes an image response. Never buffer a video as an HTML page.
    internal static async Task<string?> ReadPageAsync(Uri source, bool image, CancellationToken token)
    {
        using var response = await OpenAsync(source, token);
        string? type = response.Content.Headers.ContentType?.MediaType;
        if (type?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true)
            return null;
        if (image && type?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true)
            throw new DownloadFailure(DownloadError.MissingCover);
        if (type is not ("text/html" or "application/xhtml+xml") || response.Content.Headers.ContentLength > 2_000_000)
            throw new DownloadFailure(DownloadError.Unsupported);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var memory = new MemoryStream();
        var buffer = new byte[32768];
        int read;
        while ((read = await ReadBodyAsync(body, buffer, timeout.Token)) > 0)
        {
            memory.Write(buffer, 0, read);
            if (memory.Length > 2_000_000) throw new DownloadFailure(DownloadError.Unsupported);
        }

        return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    internal static string Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12) return "";
        if (bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff) return ".jpg";
        if (bytes[0] == 0x89 && bytes[1..].StartsWith("PNG\r\n\u001a\n"u8)) return ".png";
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return ".gif";
        if (bytes.StartsWith("BM"u8)) return ".bmp";
        if (bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8)) return ".tiff";
        if (bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8)) return ".webp";
        if (bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WAVE"u8)) return ".wav";
        if (bytes.StartsWith("ID3"u8) || (bytes[0] == 0xff && (bytes[1] & 0xe6) == 0xe2)) return ".mp3";
        if (bytes.StartsWith("fLaC"u8)) return ".flac";
        if (bytes.StartsWith("OggS"u8)) return ".ogg";
        if (bytes[0] == 0xff && (bytes[1] & 0xf6) == 0xf0) return ".aac";
        if (bytes[4..].StartsWith("ftyp"u8))
        {
            return Encoding.ASCII.GetString(bytes.Slice(8, 4)) switch
            {
                "avif" or "avis" => ".avif",
                "heic" or "heix" or "mif1" or "hevc" => ".heic",
                "M4A " or "M4B " => ".m4a",
                "qt  " => ".mov",
                _ => ".mp4"
            };
        }
        if (bytes[..4] is [0x1a, 0x45, 0xdf, 0xa3]) return ".webm";
        return "";
    }

    // After response headers a server reset surfaces as an IOException. Keep it distinct
    // from a destination file write failure so only the transport side is retried.
    internal static async ValueTask<int> ReadBodyAsync(Stream body, Memory<byte> buffer, CancellationToken token,
        int minimum = 1)
    {
        try { return await body.ReadAtLeastAsync(buffer, minimum, false, token); }
        catch (IOException) { throw new DownloadFailure(DownloadError.Network); }
    }

    internal static async Task<OutputFile> SaveAsync(Transfer transfer, Item item, string stem, int index,
        int count, CancellationToken token, bool cover = false)
    {
        using var response = await OpenAsync(item.Url, token);
        var total = response.Content.Headers.ContentLength;
        const int maxCoverBytes = 32 * 1024 * 1024;
        if (cover && (total > maxCoverBytes ||
            response.Content.Headers.ContentType?.MediaType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true))
            throw new DownloadFailure(DownloadError.Unsupported);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(40));
        await using var body = await response.Content.ReadAsStreamAsync(deadline.Token);
        var buffer = new byte[65536];
        var progress = Stopwatch.StartNew();
        int read = await ReadBodyAsync(body, buffer, deadline.Token, 12);
        var extension = Detect(buffer.AsSpan(0, read));
        if (extension == ".mp4" && item.Audio) extension = ".m4a";
        if (extension.Length == 0 || (transfer.Job.Kind == MediaKind.Image && !DownloadPipeline.IsImage(extension)))
            throw new DownloadFailure(DownloadError.Unsupported);
        var path = Path.Combine(transfer.Directory, stem + extension);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan);
        transfer.Report(transfer.Job.Status(JobStage.Downloading) with {
            FileName = transfer.Job.Name(item.Info,transfer.Source,index)
        });
        long bytes = 0, last = 0;
        while (read > 0)
        {
            if (cover && bytes + read > maxCoverBytes) throw new DownloadFailure(DownloadError.Unsupported);
            await file.WriteAsync(buffer.AsMemory(0, read), token);
            bytes += read;
            if (progress.ElapsedMilliseconds - last >= 150)
            {
                transfer.Report(transfer.Job.Progress(bytes, total, bytes / progress.Elapsed.TotalSeconds, index, count));
                last = progress.ElapsedMilliseconds;
            }
            deadline.CancelAfter(TimeSpan.FromSeconds(40));
            read = await ReadBodyAsync(body, buffer, deadline.Token);
        }
        if (total != null && total != bytes) throw new DownloadFailure(DownloadError.Network);
        transfer.Report(transfer.Job.Progress(bytes, total, bytes / progress.Elapsed.TotalSeconds, index, count));
        return new(path, item.Info);
    }
}
