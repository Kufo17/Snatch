using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Downloads;

/// <summary>
/// Use gallery-dl to extract one post. Fetch its original media in order, without letting extractor
/// metadata select paths, launch a downloader, or recursively traverse a feed.
/// </summary>
internal sealed class GalleryProvider : IMediaProvider
{
    internal const int Limit = 100;
    internal sealed record Item(Uri Url, MediaInfo Info, bool Video = false, bool Manifest = false,
        bool Audio = false, Uri? Poster = null);

    internal static string[] Arguments(Uri uri, bool inspect, bool singleFile = false)
    {
        string[] mode = inspect ? ["--extractor-info"] :
            ["--dump-json", "--range", singleFile ? "1" : $"1-{Limit + 1}", "--child-range", $"1-{Limit + 1}"];
        return ["--config-ignore", "--no-input", "--no-colors", "--cache-file", ":memory:",
            "--retries", "0", "--http-timeout", "25", "-o", "output.stdout=utf-8",
            .. mode, "--", uri.AbsoluteUri];
    }

    internal static string Scope(string details)
    {
        // --extractor-info resolves the adapter from the URL without downloading a page.
        var fields = details.Split(" / ", StringSplitOptions.TrimEntries);
        if (fields.Length < 2 || !fields[0].StartsWith('"') || !fields[1].StartsWith('"'))
            throw new DownloadFailure(DownloadError.Extractor);
        if (fields[0] == "\"directlink\"") return "directlink";
        var category = fields[1].Trim('"');
        return category switch
        {
            "post" or "tweet" or "submission" or "pin" or "reel" or "status" or "artwork" or "work" or
            "image" or "file" or "photo" or "video" or "illustration" or "album" or "gallery" or "deviation" or
            "entry" or "article" or "picture" or "vmpost" or "redirect" or "pinit" => category,
            _ => throw new DownloadFailure(DownloadError.TooBroad)
        };
    }

    private static async Task<string> InspectAsync(Transfer transfer, Uri uri, CancellationToken token)
    {
        string? details = null;
        await ProcessRunner.RunAsync(transfer.Tools.GalleryDl, Arguments(uri, true), transfer.Directory,
            line => { if (line.TrimStart().StartsWith('"')) details ??= line; }, TimeSpan.FromMinutes(1), token);
        return Scope(details ?? "");
    }

    internal static string Value(JsonElement root, params string[] fields)
    {
        if (root.ValueKind != JsonValueKind.Object) return "";
        foreach (var field in fields)
            if (root.TryGetProperty(field, out var property) &&
                property.ValueKind is JsonValueKind.String or JsonValueKind.Number &&
                property.ToString() is { Length: > 0 } value)
                return value.Length > 512 ? value[..512] : value;
        return "";
    }

    internal static IEnumerable<(Item Entry, bool Child)> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        foreach (var row in document.RootElement.EnumerateArray())
        {
            int code = row[0].GetInt32();
            if (code < 0) throw new DownloadFailure(ProcessRunner.Classify(row[1].ToString()));
            if (code != 3 && code != 6) continue;
            var data = row[2];
            var link = row[1].GetString() ?? "";
            bool manifest = link.StartsWith("ytdl:", StringComparison.Ordinal);
            var uri = DownloadPipeline.WebAddress(manifest ? link[5..] : link);
            var ext = Value(data, "extension");
            ext = (ext == "" ? Path.GetExtension(uri.AbsolutePath) : "." + ext).ToLowerInvariant();
            manifest |= ext is ".m3u8" or ".mpd";
            var title = Value(data, "subcategory") == "file" ? Value(data, "filename", "title")
                : Value(data, "title", "caption", "description", "content", "filename");
            var author = Value(data, "username", "uploader", "author", "artist", "screen_name", "user");
            if (author == "" && (data.TryGetProperty("user", out var user)
                || data.TryGetProperty("author", out user)))
                author = Value(user, "username", "name", "screen_name", "full_name");
            var id = Value(data, "post_id", "tweet_id", "shortcode", "pin_id", "id", "media_id", "pageid", "filename");
            bool audio = (DownloadPipeline.IsAudio(ext) && !DownloadPipeline.IsVideo(ext))
                || Value(data, "type", "media_type") == "audio";
            bool video = !audio && (manifest || DownloadPipeline.IsVideo(ext) ||
                !DownloadPipeline.IsImage(ext) && Value(data, "type", "media_type") is "video" or "2");
            yield return (new(uri, new(title == "" ? id : title, author, id), video, manifest, audio,
                video ? CoverMetadata.GalleryPoster(data, uri) : null), code == 6);
        }
    }

    private static async Task ExtractAsync(Transfer transfer, Uri uri, List<Item> items,
        CancellationToken token, int depth = 0)
    {
        if (depth > 2) throw new DownloadFailure(DownloadError.TooBroad);
        var scope = await InspectAsync(transfer, uri, token);
        if (scope == "directlink")
        {
            items.Add(DirectMedia.ItemFrom(uri));
            return;
        }
        var output = new StringBuilder();
        await ProcessRunner.RunAsync(transfer.Tools.GalleryDl, Arguments(uri, false, scope == "file"), transfer.Directory, line =>
        {
            if (output.Length + line.Length > 16_000_000)
                throw new DownloadFailure(DownloadError.TooBroad);
            output.AppendLine(line);
        }, TimeSpan.FromMinutes(3), token);

        try
        {
            foreach (var (entry, child) in Parse(output.ToString()))
            {
                if (child)
                {
                    // Follow a single post redirect only after rechecking the child extractor's scope.
                    if (items.Count != 0 || scope is not ("gallery" or "pinit" or "redirect" or "vmpost" or "submission"))
                        throw new DownloadFailure(DownloadError.TooBroad);
                    await ExtractAsync(transfer, entry.Url, items, token, depth + 1);
                }
                else items.Add(entry);
                if (items.Count > Limit) throw new DownloadFailure(DownloadError.TooBroad);
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new DownloadFailure(DownloadError.Extractor);
        }
    }

    internal static Item? FirstPhoto(IEnumerable<Item> items) =>
        items.FirstOrDefault(item => !item.Video && !item.Audio);

    public async Task<IReadOnlyList<OutputFile>> DownloadAsync(Transfer transfer, CancellationToken token)
    {
        bool image = transfer.Job.Kind == MediaKind.Image;
        if (image && CoverDownloader.IsVideoPage(transfer.Source))
            return [await CoverDownloader.DownloadAsync(transfer, token)];

        var items = new List<Item>();
        try { await ExtractAsync(transfer, transfer.Source, items, token); }
        catch (DownloadFailure failure) when (failure.Error == DownloadError.Unsupported && items.Count == 0)
        {
            string? page;
            try { page = await DirectMedia.ReadPageAsync(transfer.Source, image, token); }
            catch (DownloadFailure unavailable) when (image && unavailable.Error is
                DownloadError.Unsupported or DownloadError.Restricted or DownloadError.Unavailable)
            {
                // A native video adapter can work even if the public HTML is too large or inaccessible.
                return [await CoverDownloader.DownloadAsync(transfer, token, html: "", original: unavailable.Error)];
            }
            if (page == null) items.Add(DirectMedia.ItemFrom(transfer.Source) with { Video = false, Audio = false });
            else items.AddRange(DirectMedia.ParseGallery(transfer.Source, page));
            if (items.Count == 0)
            {
                if (!image) throw;
                return [await CoverDownloader.DownloadAsync(transfer, token, html: page)];
            }
        }
        catch (DownloadFailure failure) when (image && items.Count == 0 &&
            failure.Error is DownloadError.Unavailable or DownloadError.Extractor or DownloadError.Restricted)
        {
            return [await CoverDownloader.DownloadAsync(transfer, token, original: failure.Error)];
        }

        if (image)
        {
            if (FirstPhoto(items) is { } photo) items = [photo];
            else if (items is [{ Video: true } video])
            {
                if (video.Url == transfer.Source && !video.Manifest)
                    throw new DownloadFailure(DownloadError.MissingCover);
                return [await CoverDownloader.DownloadAsync(transfer, token, video)];
            }
            else if (items.Count == 0)
                return [await CoverDownloader.DownloadAsync(transfer, token, original: DownloadError.Unavailable)];
            else throw new DownloadFailure(DownloadError.Unavailable);
        }
        if (items.Count == 0) throw new DownloadFailure(DownloadError.Unavailable);
        if (items.Count > Limit) throw new DownloadFailure(DownloadError.TooBroad);

        var outputs = new List<OutputFile>();
        foreach (var item in items)
        {
            int index = outputs.Count + 1;
            string stem = $"item-{index:D3}";
            OutputFile output;
            if (item.Manifest)
                output = await YtDlpProvider.DownloadItemAsync(transfer, item.Url, stem, token, item.Audio);
            else
            {
                transfer.Profile?.Switch(PipelinePhase.Downloading);
                transfer.Report(transfer.Job.Status(JobStage.Downloading));
                output = await DirectMedia.SaveAsync(transfer, item, stem, index, items.Count, token);
            }
            outputs.Add(output);
        }
        return outputs;
    }
}
