using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;
using Snatch.Downloads;

namespace Snatch.Tests;

internal static class CoverDownloadTests
{
    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }

    internal static async Task Run()
    {
        var tools = new ToolPaths("yt-dlp", "gallery-dl", @"C:\tools\ffmpeg", "ffprobe", "deno");
        var youtube = new Uri("https://www.youtube.com/watch?list=A&v=abcdefghijk");
        var args = YtDlpProvider.CoverArguments(tools, youtube);
        Check(args.Contains("--simulate") && args.Contains("--skip-download") && args.Contains("--no-check-formats")
            && args.Contains("default,-generic")
            && args.Contains("--no-playlist") && args.Contains("--ignore-config") && args.Contains("--no-plugin-dirs")
            && args.Contains("--no-remote-components") && !args.Contains("--no-simulate")
            && !args.Contains("--cookies-from-browser") && args[^2] == "--" && args[^1] == youtube.AbsoluteUri,
            "Use bounded, metadata-only native extraction with a single positional URL");
        foreach (var page in new[] { youtube.AbsoluteUri, "https://youtu.be/abcdefghijk",
            "https://www.youtube.com/shorts/abcdefghijk", "https://instagram.com/reel/42",
            "https://tiktok.com/@creator/video/42", "https://facebook.com/person/videos/123", "https://vimeo.com/42" })
            Check(CoverDownloader.IsVideoPage(new(page)), "Single video routing");
        foreach (var page in new[] { "https://instagram.com/p/mixed", "https://x.com/user/status/23",
            "https://fakeyoutube.com/watch?v=123", "https://youtube.com/playlist?list=123",
            "https://instagram.com/reels/", "https://example.org/photo.png" })
            Check(!CoverDownloader.IsVideoPage(new(page)), "Preserve gallery and photo handling");

        Check(CoverDownloader.Allowed(youtube, new("https://i.ytimg.com/vi/abcdefghijk/hqdefault.jpg"))
            && !CoverDownloader.Allowed(youtube, new("https://i.ytimg.com.invalid/x.jpg"))
            && !CoverDownloader.Allowed(youtube, new("https://i.ytimg.com:1234/x.jpg"))
            && !CoverDownloader.Allowed(youtube, new("https://127.0.0.1/x.jpg"), native: true)
            && !CoverDownloader.Allowed(youtube, new("https://server.local/x.jpg"), native: true)
            && !CoverDownloader.Allowed(youtube, new("http://127.0.0.1/x.jpg")), "Constrain HTML thumbnail hosts");
        var items = GalleryProvider.Parse("""
            [[3,"https://example.org/movie",{"type":"video","poster":"https://example.org/real.jpg"}],
             [3,"https://example.org/photo.png",{"id":"one"}],
             [3,"https://example.org/photo2.jpg",{"id":"two"}]]
            """).Select(row => row.Entry).ToArray();
        Check(items is [{ Video: true, Poster.AbsolutePath: "/real.jpg" }, { Info.Id: "one" }, { Info.Id: "two" }]
            && GalleryProvider.FirstPhoto(items) == items[1] && GalleryProvider.FirstPhoto(items[..1]) == null,
            "Image selects the first photograph and Carousel retains original media and order");

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = stop.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var pageUri = new Uri($"http://{listener.LocalEndpoint}/post");
        var dir = Directory.CreateTempSubdirectory("snatch-image-");
        var job = new DownloadRequest(Guid.NewGuid(), pageUri.AbsoluteUri, MediaKind.Image, new());
        var transfer = new Transfer(job, pageUri, tools, dir.FullName, _ => { });
        async Task Respond(string status, string type, byte[] bytes)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
            var headers = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
            await stream.WriteAsync(bytes, token);
        }

        try
        {
            byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            var request = Respond("200 OK", "image/png", png);
            var result = await DirectMedia.SaveAsync(transfer, DirectMedia.ItemFrom(new(pageUri, "photo")),
                "photo", 1, 1, token);
            await request;
            Check(File.ReadAllBytes(result.Path).SequenceEqual(png), "Preserve original image bytes without an extension");
            foreach (var (status, type, error) in new[] {
                ("404 Not Found", "text/html", DownloadError.Unavailable),
                ("200 OK", "image/jpeg", DownloadError.Unsupported),
                ("200 OK", "video/mp4", DownloadError.Unsupported) })
            {
                request = Respond(status, type, "<html>Not an image</html>"u8.ToArray());
                try
                {
                    await DirectMedia.SaveAsync(transfer, DirectMedia.ItemFrom(new(pageUri, "fake.jpg")),
                        "cover", 1, 1, token, cover: true);
                    throw new Exception("Accepted invalid cover");
                }
                catch (DownloadFailure ex) when (ex.Error == error) { }
                await request;
            }
            request = Respond("200 OK", "video/mp4", []);
            try
            {
                await DirectMedia.ReadPageAsync(pageUri, true, token);
                throw new Exception("Expected a missing-cover error for a raw video");
            }
            catch (DownloadFailure ex) when (ex.Error == DownloadError.MissingCover) { }
            await request;
            Check(Directory.GetFiles(dir.FullName).Length == 1, "Publish no fake images");
        }
        finally { dir.Delete(true); }
    }
}
