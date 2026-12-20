using System;
using System.Linq;
using System.Text.Json;
using Snatch.Downloads;

namespace Snatch.Tests;

internal static class CoverMetadataTests
{
    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    internal static void Run()
    {
        var youtube = new Uri("https://www.youtube.com/shorts/abcdefghijk");
        var cover = CoverMetadata.FromYtDlp("""
            {"extractor":"youtube","title":"Море","uploader":"Alice","id":"abcdefghijk","thumbnails":[
              {"url":"https://i.ytimg.com/vi/abcdefghijk/hqdefault.jpg","width":480,"height":360},
              {"url":"https://i.ytimg.com/vi/abcdefghijk/hq2.jpg"},
              {"url":"https://i.ytimg.com/vi/wrong-video/maxresdefault.jpg"},
              {"url":"https://i.ytimg.com/vi_webp/abcdefghijk/maxresdefault.webp","preference":0},
              {"url":"https://i.ytimg.com/vi/abcdefghijk/maxresdefault.jpg","preference":-1}],
             "thumbnail":"https://i.ytimg.com/vi/abcdefghijk/maxresdefault.jpg"}
            """, youtube);
        Check(cover?.Info == new MediaInfo("Море", "Alice", "abcdefghijk")
            && cover.Candidates.Select(url => url.Segments[^1]).SequenceEqual(
                ["maxresdefault.jpg", "maxresdefault.webp", "hqdefault.jpg"]),
            "Prefer original JPEG over equally sized WebP. Ignore other videos and alternate frames.");

        Check(CoverMetadata.FromYtDlp("""
            {"extractor":"youtube","id":"abc-ad-efgh","thumbnail":"https://i.ytimg.com/vi/abc-ad-efgh/hqdefault.jpg"}
            """, new("https://youtu.be/abc-ad-efgh"))?.Candidates.Count == 1,
            "A matching YouTube ID is opaque even when it contains ad-like text.");
        var instagram = new Uri("https://www.instagram.com/p/example/");
        cover = CoverMetadata.FromYtDlp("""
            {"extractor":"Instagram","vcodec":"h264","thumbnails":[
              {"url":"https://img.cdninstagram.com/full.jpg","width":1080,"height":"1920"},
              {"url":"https://img.cdninstagram.com/crop.jpg","width":1080,"height":1080},
              {"url":"https://img.cdninstagram.com/preview.jpg","width":640,"height":800,"preference":10}]}
            """, instagram);
        Check(cover?.Candidates.First().AbsolutePath == "/full.jpg", "Rank by real dimensions, regardless of order.");
        var photo = CoverMetadata.FromYtDlp("""
            {"extractor":"Instagram","_type":"video","thumbnails":[{"url":"https://img.cdninstagram.com/crop.jpg"}]}
            """, instagram);
        Check(photo == null, "An extractor can supply thumbnails for a regular photo without video formats.");

        var tiktok = new Uri("https://www.tiktok.com/@example/video/1234567891234567890");
        cover = CoverMetadata.FromYtDlp("""
            {"extractor":"TikTok","thumbnails":[
              {"id":"cover","url":"https://cdn.tiktokcdn.com/small.jpg"},
              {"id":"originCover","url":"https://cdn.tiktokcdn.com/full.jpg"},
              {"id":"dynamicCover","url":"https://cdn.tiktokcdn.com/animated.webp"}],
             "thumbnail":"https://cdn.tiktokcdn.com/animated.webp"}
            """, tiktok);
        Check(cover?.Candidates is [{ AbsolutePath: "/full.jpg" }, { AbsolutePath: "/small.jpg" }],
            "Prefer TikTok's original still cover. Never substitute its animated preview.");
        cover = CoverMetadata.FromYtDlp("""
            {"extractor":"twitter","video_ext":"mp4","thumbnails":[
              {"id":"large","url":"https://pbs.twimg.com/preview.jpg?name=large","width":1080,"height":1080},
              {"id":"orig","url":"https://pbs.twimg.com/preview.jpg?name=orig","width":1080,"height":1080}]}
            """, new Uri("https://x.com/account/status/12345"));
        Check(cover?.Candidates.First().Query == "?name=orig", "Prefer original X artwork at equal dimensions.");
        using var entry = JsonDocument.Parse("""
            {"poster":"https://example.org/poster.jpg","thumbnail":{"url":"https://example.org/full.png","width":640,"height":480},
             "user":{"thumbnail":"https://example.org/avatar.jpg"}}
            """);
        Check(CoverMetadata.GalleryPoster(entry.RootElement, instagram)?.AbsolutePath == "/full.png",
            "Only a video's own declared poster fields are candidates.");

        foreach (var json in new[] { "{", "[]", """{"extractor":"generic","ext":"mp4"}""",
            """{"extractor":"Youtube","_type":"playlist","entries":[]}""",
            """{"extractor":"Youtube","playlist_index":1}""",
            """{"extractor":"Soundcloud","vcodec":"none"}""" })
            Check(CoverMetadata.FromYtDlp(json, youtube) == null, "Reject generic, audio, playlist and malformed metadata.");
        cover = CoverMetadata.FromYtDlp("""
            {"extractor":"vimeo","ext":"mp4","thumbnails":[
              {"url":"file:///c:/private.jpg"},{"url":"https://user:secret@cdn.example.org/photo.jpg"},
              {"url":"https://cdn.example.org/video.mp4"},{"url":"https://cdn.example.org/profile_images/img.jpg"},
              {"url":"https://cdn.example.org/banner.jpg","id":"avatar"},{"url":"javascript:x"},
              {"url":"not a url"},{"url":"https://cdn.example.org/logo.png"}]}
            """, new Uri("https://vimeo.com/1234"));
        Check(cover?.Candidates.Count == 0, "A video without safe, genuine thumbnails is distinct from a non-video.");
        var signed = "https://i.vimeocdn.com/video/123.jpg?signature=" + new string('a', 700);
        Check(CoverMetadata.FromYtDlp($$"""{"extractor":"vimeo","video_ext":"mp4","thumbnail":"{{signed}}"}""",
            new Uri("https://vimeo.com/1234"))?.Candidates.Single().AbsoluteUri == signed, "Preserve signed URL length.");

        var page = new Uri("https://example.org/videos/1");
        const string video = """
            <script type="application/ld+json">
              {"@type":"VideoObject","name":"Launch","author":{"name":"Team"},"thumbnailUrl":"/cover.jpg",
               "publisher":{"logo":"/brand.jpg"},"contentUrl":"/movie.mp4"}
            </script>
            """;
        cover = CoverMetadata.FromHtml("<img src='/profile.png'>" + video, page);
        Check(cover?.Info == new MediaInfo("Launch", "Team", "") && cover.Candidates.Single().AbsolutePath == "/cover.jpg",
            "Only explicit video thumbnails qualify, never publisher logos or other assets.");
        Check(CoverMetadata.FromHtml(video + video, page) == null, "Ambiguous page with multiple videos.");
        Check(CoverMetadata.FromHtml(video.Replace("/cover.jpg", "https://other.example.org/cover.jpg"), page)
            ?.Candidates.Count == 0, "Generic HTML cannot direct requests to unrelated hosts.");
        Check(CoverMetadata.FromHtml(video.Replace("/cover.jpg", "https://i.ytimg.com/vi/other-video/hqdefault.jpg"), youtube)
            ?.Candidates.Count == 0, "Do not fetch artwork for another video from a trusted CDN.");
        const string preview = """
            <meta content='video.other' property="og:type">
            <meta property="og:image" content="/small.jpg">
            <meta property="og:image:width" content="400"><meta property="og:image:height" content="200">
            <meta property="og:image" content="/large.jpg?x=1&amp;y=2">
            <meta property="og:image:width" content="1200"><meta property="og:image:height" content="600">
            """;
        Check(CoverMetadata.FromHtml(preview, page)?.Candidates.First().PathAndQuery == "/large.jpg?x=1&y=2",
            "Read Open Graph fields in either attribute order and preserve query strings.");
        foreach (var html in new[] { preview.Replace("video.other", "article"), "<body>" + preview,
            "<!--" + preview + "-->", "<script>" + preview + "</script>", "<img src='/photo.jpg'>" })
            Check(CoverMetadata.FromHtml(html, page) == null, "Ignore ambiguous previews, comments and embedded content.");
    }
}
