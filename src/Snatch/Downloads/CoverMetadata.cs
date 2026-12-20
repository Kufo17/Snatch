using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Snatch.Downloads.GalleryProvider;

namespace Snatch.Downloads;

internal sealed record VideoCover(MediaInfo Info, IReadOnlyList<Uri> Candidates);

internal static partial class CoverMetadata
{
    private sealed record Image(string Url, int Width = 0, int Height = 0, int Preference = 0, string Id = "");

    private static int Number(string text) => int.TryParse(text, out var n) ? n : 0;

    private static Image Thumbnail(JsonElement item) => item.ValueKind == JsonValueKind.String
        ? new(item.GetString()!)
        : new(Text(item, "contentUrl", "url"), Number(Value(item, "width")), Number(Value(item, "height")),
              Number(Value(item, "preference")), Value(item, "id"));

    // Signed CDN links can be much longer than the 512-character limit for naming fields.
    private static string Text(JsonElement item, params string[] keys)
    {
        foreach (var key in keys)
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var field)
                && field.ValueKind == JsonValueKind.String)
                return field.GetString()!;
        return "";
    }

    [GeneratedRegex(@"(?:^|[/_.-])(?:avatars?|profile[_-]?(?:images?|pics?)|logo|favicon|ads?|storyboards?|sprites?|dynamicCover)(?:[/_.-]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex Unrelated();

    private static IReadOnlyList<Uri> Ranked(List<Image> images, Uri page, bool html = false)
    {
        var videoId = CoverDownloader.YouTubeId(page);
        var candidates = new List<(Uri Url, long Pixels, bool Original, int Preference, bool Jpeg)>();
        foreach (var image in images)
        {
            var url = image.Url;
            if (string.IsNullOrWhiteSpace(url) || url.Length > 16384 || url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
                || !Uri.TryCreate(html ? page : null, url, out var uri)
                || !uri.IsAbsoluteUri || uri == page || uri.UserInfo.Length != 0) continue;
            try { uri = DownloadPipeline.WebAddress(uri.AbsoluteUri); }
            catch (DownloadFailure) { continue; }
            if (!CoverDownloader.Allowed(page, uri, native: !html)) continue;
            var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            if (DownloadPipeline.IsVideo(ext) || DownloadPipeline.IsAudio(ext) || ext is ".m3u8" or ".mpd") continue;
            long pixels = (long)Math.Max(1, image.Width) * Math.Max(1, image.Height);
            // yt-dlp also lists generated YouTube frame alternatives (hq1, sd2, ...).
            // Only the default artwork belongs here. Its largest variants often lack dimensions.
            bool youtube = uri.IdnHost.EndsWith(".ytimg.com", StringComparison.OrdinalIgnoreCase)
                || uri.IdnHost == "img.youtube.com";
            if (videoId != "" && !youtube) continue;
            if (youtube)
            {
                if (uri.Segments is not [_, "vi/" or "vi_webp/", var id, var file] ||
                    (videoId != "" && id != videoId + "/")) continue;
                pixels = Path.GetFileNameWithoutExtension(file).Replace("_live", "") switch
                {
                    "maxresdefault" => 6, "hq720" => 5, "sddefault" => 4, "hqdefault" or "0" => 3,
                    "mqdefault" => 2, "default" => 1, _ => 0
                };
                if (pixels == 0) continue;
            }
            else if (Unrelated().IsMatch(image.Id) || Unrelated().IsMatch(Uri.UnescapeDataString(uri.AbsolutePath)))
                continue;
            candidates.Add((uri, pixels, image.Id is "orig" or "originCover",
                youtube ? 0 : image.Preference, ext is ".jpg" or ".jpeg"));
        }
        return candidates.OrderByDescending(c => c.Pixels).ThenByDescending(c => c.Original)
            .ThenByDescending(c => c.Preference).ThenByDescending(c => c.Jpeg)
            .Select(c => c.Url).Distinct().ToArray();
    }

    internal static Uri? GalleryPoster(JsonElement data, Uri page)
    {
        var images = new List<Image>();
        foreach (var key in new[] { "thumbnail", "thumbnail_url", "cover", "poster" })
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value))
                images.Add(Thumbnail(value));
        return Ranked(images, page).FirstOrDefault();
    }

    internal static VideoCover? FromYtDlp(string json, Uri page)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var data = document.RootElement;
            if (data.ValueKind != JsonValueKind.Object || data.TryGetProperty("entries", out _)
                || Value(data, "_type") is not ("" or "video") || Value(data, "playlist_index") != ""
                || Value(data, "extractor") is "" or "generic"
                || Value(data, "media_type") is "audio" or "music" or "photo" or "image"
                || Value(data, "vcodec") == "none" || Value(data, "video_ext") == "none")
                return null;
            if (Value(data, "vcodec", "video_ext") == "" && Value(data, "media_type") != "video"
                && !DownloadPipeline.IsVideo("." + Value(data, "ext")) && !CoverDownloader.IsVideoPage(page))
                return null;

            var images = new List<Image>();
            if (data.TryGetProperty("thumbnails", out var list) && list.ValueKind == JsonValueKind.Array)
                images.AddRange(list.EnumerateArray().Select(Thumbnail));
            var best = Text(data, "thumbnail");
            if (best != "" && images.All(i => i.Url != best)) images.Add(new(best));
            var id = Value(data, "id");
            return new(new(Value(data, "title"), Value(data, "uploader"), id), Ranked(images, page));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    // Read declarations only. Skip comments, inline scripts and body markup, including linked
    // recommendations. Generic social previews on photo, article and profile pages are ambiguous.
    [GeneratedRegex("""<!--.*?-->|<script\b([^>]*)>(.*?)</script\s*>|<meta\s+([^>]+)>|</head\s*>|<body\b""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, 500)]
    private static partial Regex HeadTags();

    [GeneratedRegex("""(?:^|\s)([\w:-]+)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex Attributes();

    private static string Attribute(string tag, string key)
    {
        foreach (Match m in Attributes().Matches(tag))
            if (m.Groups[1].Value.Equals(key, StringComparison.OrdinalIgnoreCase))
                return WebUtility.HtmlDecode(m.Groups[2].Value + m.Groups[3].Value + m.Groups[4].Value);
        return "";
    }

    private static MediaInfo? VideoObject(string json, List<Image> images)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var video = document.RootElement;
            if (Value(video, "@type") == "WebPage" && video.TryGetProperty("mainEntity", out var main))
                video = main;
            if (Value(video, "@type") != "VideoObject") return null;
            foreach (var key in new[] { "thumbnailUrl", "thumbnail" })
            {
                if (!video.TryGetProperty(key, out var value)) continue;
                if (value.ValueKind == JsonValueKind.Array) images.AddRange(value.EnumerateArray().Select(Thumbnail));
                else images.Add(Thumbnail(value));
            }
            var author = video.TryGetProperty("author", out var writer) && writer.ValueKind == JsonValueKind.Object
                ? Value(writer, "name") : Value(video, "author");
            return new(Value(video, "name", "headline"), author, Value(video, "identifier"));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    internal static VideoCover? FromHtml(string html, Uri page)
    {
        try
        {
            var structured = new List<Image>();
            var social = new List<Image>();
            MediaInfo? info = null;
            string type = "", title = "";
            foreach (Match tag in HeadTags().Matches(html))
            {
                if (tag.Value.StartsWith("<!--", StringComparison.Ordinal)) continue;
                if (tag.Groups[1].Success)
                {
                    if (Attribute(tag.Groups[1].Value, "type").Equals("application/ld+json", StringComparison.OrdinalIgnoreCase)
                        && VideoObject(tag.Groups[2].Value, structured) is { } video)
                    {
                        if (info != null) return null;
                        info = video;
                    }
                    continue;
                }
                if (!tag.Groups[3].Success) break;
                var attributes = tag.Groups[3].Value;
                var content = Attribute(attributes, "content");
                switch (Attribute(attributes, "property").ToLowerInvariant())
                {
                    case "og:title": title = content; break;
                    case "og:type": type = content.ToLowerInvariant(); break;
                    case "og:image": case "og:image:url": case "og:image:secure_url": social.Add(new(content)); break;
                    case "og:image:width" when social.Count > 0: social[^1] = social[^1] with { Width = Number(content) }; break;
                    case "og:image:height" when social.Count > 0: social[^1] = social[^1] with { Height = Number(content) }; break;
                }
            }
            if (type is "video" or "instapp:video" || type.StartsWith("video.", StringComparison.Ordinal))
            {
                info ??= new(title, "", "");
                structured.AddRange(social);
            }
            return info == null ? null : new(info, Ranked(structured, page, html: true));
        }
        catch (RegexMatchTimeoutException) { return null; }
    }
}
