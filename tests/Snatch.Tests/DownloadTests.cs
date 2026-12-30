using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;
using Snatch.Downloads;

namespace Snatch.Tests;

public static class DownloadTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject(Action operation, DownloadError error)
    {
        try { operation(); }
        catch (DownloadFailure ex) when (ex.Error == error) { return; }
        throw new Exception($"Expected rejection with {error}.");
    }

    public static async Task Run()
    {
        TestArguments();
        TestProgress();
        TestGallery();
        TestNaming();
        await TestRetriesAsync();
        await TestQueueAsync();
        await TestNotificationAsync();
        using var disconnected = new BrokenStream();
        try
        {
            await DirectMedia.ReadBodyAsync(disconnected, new byte[32], CancellationToken.None);
            throw new Exception("Expected the failed read to propagate");
        }
        catch (DownloadFailure failure) when (failure.Error == DownloadError.Network) { }
    }

    private sealed class BrokenStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("Disconnected"));
    }

    private static void TestArguments()
    {
        var tools = new ToolPaths("yt-dlp.exe", "gallery-dl.exe", @"C:\test path\ffmpeg.exe",
            "ffprobe.exe", @"C:\test path\deno.exe");
        string url = "https://example.org/watch?id=1&note=--exec%20%22cmd%22";
        string[] video = YtDlpProvider.Arguments(tools, url, false);
        string[] audio = YtDlpProvider.Arguments(tools, url, true);
        string[] gallery = GalleryProvider.Arguments(new Uri(url), false);
        foreach (var args in new[] { video, audio, gallery })
        {
            Check(args[^2] == "--" && args[^1] == url, "URL must be one positional argument.");
            Check(!args.Contains("--exec") && !args.Contains("--cookies-from-browser"), "No side-effect options.");
        }
        Check(video.Contains("--no-playlist") && video[Array.IndexOf(video, "--playlist-items") + 1] == "1",
            "Bound downloads, including bare playlists.");
        Check(video.Contains("--ignore-config") && video.Contains("--no-plugin-dirs")
            && video.Contains("--no-remote-components") && video.Contains("deno:" + tools.Deno),
            "Only use verified binaries and their bundled runtime modules.");
        Check(video.Contains("bv*+ba/b/bv") && !video.Contains("--recode-video"), "Prefer original streams.");
        Check(video[Array.IndexOf(video, "--format-sort") + 1] ==
            "res,fps,hdr:12,height,width,lang,quality,+vcodec:avc,channels,abr,+acodec:m4a",
            "Preserve resolution, frame rate, HDR and quality before preferring AVC and AAC.");
        Check(!audio.Contains("--format-sort"), "Audio extraction must retain native audio quality ranking.");
        Check(video.Contains("before_dl:STAGE DOWNLOAD") &&
            video.Contains("postprocess:POST %(progress.postprocessor)s %(progress.status)s"),
            "Report actual download and merge boundaries.");
        Check(!audio.Contains("--extract-audio") && audio.Contains("ba/b") && !audio.Contains("--audio-quality"),
            "Select the best available audio without transcoding twice.");
        Check(gallery.Contains("--config-ignore") && gallery.Contains("--range") && gallery.Contains("--dump-json"),
            "Limit extraction and control paths.");
        Reject(() => DownloadPipeline.WebAddress("file:///c:/secret"), DownloadError.InvalidUrl);
        Reject(() => DownloadPipeline.WebAddress("https://name:pw@example.org/"), DownloadError.InvalidUrl);
        Reject(() => DownloadPipeline.WebAddress("--exec"), DownloadError.InvalidUrl);
    }

    private static void TestProgress()
    {
        var job = new DownloadRequest(Guid.NewGuid(), "https://example.org", MediaKind.Video, new());
        Check(YtDlpProvider.ParseProgress("DATA 123 492 null 1.024e3", job)
            is { Percent: 25, BytesPerSecond: 1024, TotalBytes: 492 }, "Progress and speed.");
        Check(YtDlpProvider.ParseProgress("DATA 500 NA 1000 NA", job)
            is { Percent: 50, BytesPerSecond: 0 }, "Estimated size fallback.");
        Check(YtDlpProvider.ParseProgress("DATA 123 NA NA NA", job)
            is { Percent: null, TotalBytes: null }, "Unknown sizes are indeterminate.");
        Check(YtDlpProvider.ParseProgress("DATA 200 100 NA 1", job)?.Percent == 100, "Clamp estimates.");
        Check(YtDlpProvider.ParseProgress("DATA NaN 100 NA 1", job) == null, "Reject malformed data.");
        Check(YtDlpProvider.ParseProgress("STAGE DOWNLOAD", job)?.Stage == JobStage.Downloading, "Download boundary.");
        Check(YtDlpProvider.ParseProgress("POST Merger started", job)?.Stage == JobStage.Merging, "Real merge.");
        Check(YtDlpProvider.ParseProgress("POST MoveFiles started", job) == null &&
            YtDlpProvider.ParseProgress("POST Merger finished", job) == null, "Ignore unrelated postprocessor events.");
        Check(job.Progress(1, 2, 0, 2, 2).Percent == 75, "Aggregate carousel progress.");
        Check(YtDlpProvider.ReadResult("""["C:\\test\\media.mp4","Відео 🌊",null,"123"]""")
            .Info == new MediaInfo("Відео 🌊", "", "123"), "Unicode metadata.");
        Reject(() => YtDlpProvider.ReadResult("null"), DownloadError.Extractor);
        Check(ProcessRunner.Classify("HTTP Error 429") == DownloadError.RateLimit, "Rate limit.");
        Check(ProcessRunner.Classify("Media id 184294001 HTTP Error 404") == DownloadError.Unavailable, "Digits inside media ID.");
        Check(ProcessRunner.Classify("https://sample.com/403404") == DownloadError.Extractor, "Digits inside URL.");
        Check(ProcessRunner.Classify("HTTP/2 503") == DownloadError.Network, "Service unavailable.");
        Check(ProcessRunner.Classify("HTTP Error 503: Service Unavailable") == DownloadError.Network, "A temporary outage is retryable.");
        Check(ProcessRunner.Classify("Unable to download webpage: HTTP Error 400: Bad Request") == DownloadError.Unavailable,
            "Permanent HTTP errors take priority over extractor text.");
        Check(ProcessRunner.Classify("HTTP/1.1 501 Not Implemented") == DownloadError.Unavailable, "Permanent server error.");
        Check(DownloadQueue.Classify(new System.Net.Http.HttpRequestException(null, null, System.Net.HttpStatusCode.NotFound))
            == DownloadError.Unavailable, "Do not retry a missing dependency.");
        Check(ProcessRunner.Classify("Login required") == DownloadError.Restricted, "Login required.");
        Check(ProcessRunner.Classify("HTTP Error 404") == DownloadError.Unavailable, "Missing media.");
        Check(ProcessRunner.Classify("No space left on device") == DownloadError.DiskFull, "Disk full.");
        Check(ProcessRunner.Classify("ffmpeg exited") == DownloadError.Processing, "Processing failure.");
        Check(ProcessRunner.Classify("connection refused") == DownloadError.Network, "Offline failure.");
    }

    private static void TestGallery()
    {
        Check(GalleryProvider.Scope("\"instagram\" / \"post\"") == "post", "Single post.");
        Check(GalleryProvider.Scope("\"wikimediacommons\" / \"file\" / \"wikimedia\"") == "file", "Single file.");
        foreach (string scope in new[] { "tweet", "submission", "reel", "pin" })
            Check(GalleryProvider.Scope($"\"site\" / \"{scope}\"") == scope, "Single-post categories.");
        Reject(() => GalleryProvider.Scope("\"instagram\" / \"posts\""), DownloadError.TooBroad);
        Reject(() => GalleryProvider.Scope("\"twitter\" / \"timeline\""), DownloadError.TooBroad);
        var items = GalleryProvider.Parse("""
            [[2,{"id":7}],[3,"https://example.org/2.mp4",{"id":2,"user":{"username":"D"}}],
             [3,"https://example.org/1.png",{"id":1}]]
            """).ToArray();
        Check(items.Length == 2 && items[0].Entry.Video && items[0].Entry.Info.Author == "D"
            && items[1].Entry.Info.Id == "1", "Keep mixed items in extraction order.");
        Reject(() => GalleryProvider.Parse("""[[3,"file:///c:/evil",{}]]""").ToArray(), DownloadError.InvalidUrl);
        Reject(() => GalleryProvider.Parse("""[[3,"ytdl:javascript:alert(0)",{}]]""").ToArray(), DownloadError.InvalidUrl);
        Check(GalleryProvider.Parse("""[[3,"https://example.org/music.mp3",{"extension":"mp3"}]]""")
            .Single().Entry.Audio, "Detect soundtrack attachments separately from stills.");
        Reject(() => GalleryProvider.Parse("""[[-1,{"error":"AuthenticationError"}]]""").ToArray(), DownloadError.Restricted);

        var source = new Uri("https://example.org/posts/x");
        var page = """
            <img src='/unrelated.png'><script type="application/ld+json">
            {"@type":"ImageGallery","name":"Photos","image":[{"contentUrl":"/full.png","thumbnailUrl":"/thumb.png"},"2.jpg"]}
            </script>
            """;
        var images = DirectMedia.ParseGallery(source, page);
        Check(images.Count == 2 && images[0].Url.AbsolutePath == "/full.png" &&
            images[1].Url.AbsolutePath == "/posts/2.jpg", "Only original images from the declared gallery.");
        Reject(() => DirectMedia.ParseGallery(source, page.Replace("/full.png", "https://other.org/x.png")),
            DownloadError.Unsupported);
        Check(DirectMedia.Detect("MZ Not an image!"u8) == "", "Do not publish executables.");
        Check(DirectMedia.Detect("GIF89a123456"u8) == ".gif", "Identify media by content.");
        Check(DirectMedia.Detect("RIFF....WEBP"u8) == ".webp", "WebP signature.");
    }

    private static void TestNaming()
    {
        foreach (var name in new[] { "CON", "nul.txt", "COM1", "LPT².log", "PRN .jpg" })
            Check(FileNaming.Sanitize(name).StartsWith('_'), $"Device name {name}.");
        Check(FileNaming.Sanitize(" Тест 🌊. ") == "Тест 🌊", "Preserve Unicode.");
        Check(!FileNaming.Sanitize(new string('a', 159) + "🌊").Any(char.IsSurrogate), "No half-surrogate.");
        Check(FileNaming.Sanitize("abc\u202eexe") == "abcexe", "Remove directional overrides.");
        Check(FileNaming.Sanitize("..\\..\\x/abc:?.").IndexOfAny(Path.GetInvalidFileNameChars()) == -1,
            "Sanitize path components.");
        Check(!FileNaming.ValidFolder(@"C:\..\x") && !FileNaming.ValidFolder(@"\\.\NUL")
            && !FileNaming.ValidFolder(@"C:\folder:ads") && !FileNaming.ValidFolder(@"C:\NUL\X")
            && FileNaming.ValidFolder(@"C:\Media\Медіа"), "Validate destination.");
        Check(FileNaming.Render("{author} - {title}", new("A", "B", ""), "", 3, true) == "003 - B - A",
            "Automatic order prefix.");
        Check(FileNaming.Render("{id}-{index}", new("", "", "7"), "", 4, true) == "7-004", "Explicit index.");
        Check(FileNaming.Render("{title} {index}", new(new string('x', 300), "", ""), "", 23, true)
            .StartsWith("023 - ", StringComparison.Ordinal), "Preserve indices after truncation.");

        var options = new DownloadOptions { Folder = @"C:\Default\" };
        Check(FileNaming.Destination(options) == @"C:\Default", "Use the configured download folder.");
        Reject(() => FileNaming.Destination(options with { Folder = @"..\outside" }), DownloadError.Destination);

        var dir = Directory.CreateTempSubdirectory("Snatch-download-");
        try
        {
            string old = Path.Combine(dir.FullName, "test.png");
            string input = Path.Combine(dir.FullName, "new.png");
            File.WriteAllText(old, "old");
            File.WriteAllText(input, "new");
            string path = FileNaming.Publish(input, dir.FullName, "test");
            Check(Path.GetFileName(path) == "test (2).png" && File.ReadAllText(path) == "new"
                && File.ReadAllText(old) == "old", "Existing files survive a collision.");
            Reject(() => FileNaming.Publish(path, dir.FullName, "../out"), DownloadError.Destination);
        }
        finally { dir.Delete(true); }
    }

    private static async Task TestNotificationAsync()
    {
        const string path = @"D:\Downloads\Spring (2).mp4";
        var finished = new TaskCompletionSource<JobUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var queue = new DownloadQueue((job,report,_) =>
        {
            report(job.Status(JobStage.Downloading) with { FileName = "Spring" });
            report(job.Progress(35,100,20));
            report(job.Status(JobStage.Finalizing) with { FileName=Path.GetFileName(path),SavedPath=path });
            return Task.CompletedTask;
        },Task.Delay);
        JobUpdate? progress = null;
        queue.Changed += state =>
        {
            if (state.Percent != null) progress = state;
            if (state.Stage is JobStage.Completed or JobStage.Failed) finished.TrySetResult(state);
        };
        queue.Enqueue("https://example.org",MediaKind.Video,new());
        var last = await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(progress is { FileName:"Spring", Percent:35, SavedPath:null }, "Keep the title during progress.");
        Check(last is { FileName:"Spring (2).mp4", SavedPath:path }, "Reveal the actual collision-safe file.");
    }

    private static async Task TestRetriesAsync()
    {
        async Task<(int Calls, int[] Delays, JobUpdate Last)> Exercise(DownloadError error, int failures)
        {
            List<int> delays = [];
            int calls = 0;
            var done = new TaskCompletionSource<JobUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var queue = new DownloadQueue((_, _, _) =>
            {
                if (++calls <= failures) throw new DownloadFailure(error);
                return Task.CompletedTask;
            }, (delay, _) => { delays.Add((int)delay.TotalSeconds); return Task.CompletedTask; });
            queue.Changed += state =>
            {
                if (state.Stage is JobStage.Completed or JobStage.Failed) done.TrySetResult(state);
            };
            queue.Enqueue("https://example.org", MediaKind.Audio, new());
            var last = await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return (calls, delays.ToArray(), last);
        }
        var transient = await Exercise(DownloadError.Network, 2);
        Check(transient is (3, [1, 2], { Stage: JobStage.Completed }), "Exponential retries.");
        var limited = await Exercise(DownloadError.RateLimit, 20);
        Check(limited is (3, [10, 20], { Error: DownloadError.RateLimit }), "Bound retries.");
        var permanent = await Exercise(DownloadError.Restricted, 1);
        Check(permanent is (1, [], { Error: DownloadError.Restricted }), "Never retry permanent errors.");
    }

    private static async Task TestQueueAsync()
    {
        var started = new ConcurrentDictionary<Guid, bool>();
        var ended = new ConcurrentDictionary<Guid, JobStage>();
        var firstThree = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fourth = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var queue = new DownloadQueue(async (request, _, token) =>
        {
            started.TryAdd(request.Id, true);
            if (started.Count >= 3) firstThree.TrySetResult();
            if (started.Count >= 4) fourth.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        }, Task.Delay);
        queue.Changed += state =>
        {
            if (state.Stage is JobStage.Completed or JobStage.Cancelled or JobStage.Failed)
                ended.TryAdd(state.Id, state.Stage);
        };
        Guid Add() => queue.Enqueue("https://example.org", MediaKind.Video, new());
        Guid first = Add(), second = Add(), third = Add(), skipped = Add(), next = Add();
        await firstThree.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(started.Count == 3 && started.ContainsKey(third) && started.ContainsKey(first) && started.ContainsKey(second), "FIFO and concurrency.");
        queue.Cancel(skipped);
        queue.Cancel(first);
        await fourth.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(started.ContainsKey(next) && !started.ContainsKey(skipped), "Queued cancellation.");
        await queue.DisposeAsync();
        Check(ended.Count == 5 && ended.Values.All(state => state == JobStage.Cancelled),
            "Worker cancellation and shutdown.");
    }
}
