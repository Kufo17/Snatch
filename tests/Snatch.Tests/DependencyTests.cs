using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;

namespace Snatch.Tests;

public static class DependencyTests
{
    public static void Run() => Task.Run(ExerciseAsync).GetAwaiter().GetResult();

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static async Task RejectAsync(Func<Task> action)
    {
        try { await action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Expected dependency validation to fail.");
    }

    private static async Task ExerciseAsync()
    {
        Check(EngineFeed.ParseVersion("2026.12.01") > EngineFeed.ParseVersion("2026.9.25"), "Date comparison.");
        Check(EngineFeed.ParseVersion("1.32.10") > EngineFeed.ParseVersion("1.32.9"), "Semantic comparison.");
        await RejectAsync(() => Task.FromResult(EngineFeed.ParseVersion("../1.2")));
        await RejectAsync(() => Task.FromResult(EngineFeed.ParseVersion("1.2-rc1")));
        string hash = new('c', 64);
        var sums = $"{new string('d', 64)}  gallery-dl_x86.exe\r\n{hash}  gallery-dl.exe\r\n";
        Check(EngineFeed.ReadChecksum(sums, "gallery-dl.exe") == hash, "Incorrect architecture.");
        await RejectAsync(() => Task.FromResult(EngineFeed.ReadChecksum(sums, "other.exe")));
        await RejectAsync(() => Task.FromResult(EngineFeed.ReadChecksum("bad  gallery-dl.exe", "gallery-dl.exe")));
        Check(Engine.All.All(e => EngineFeed.ValidHash(e.InitialHash)), "Malformed bootstrap digest.");

        var temp = Directory.CreateTempSubdirectory("Snatch-deps-");
        try
        {
            await TestArchiveAsync(temp.FullName);
            await TestTransactionsAsync(temp.FullName);
        }
        finally { temp.Delete(recursive: true); }
    }

    private static async Task TestArchiveAsync(string root)
    {
        var deno = Engine.All.Single(t => t.Name == "Deno");
        var release = new Release(deno, deno.InitialTag, deno.InitialHash);
        string folder = Directory.CreateDirectory(Path.Combine(root, "test")).FullName;
        string archive = Path.Combine(root, "fixture.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            using (var stream = zip.CreateEntry("../escaped").Open()) stream.WriteByte(1);
            using (var stream = zip.CreateEntry("deno.exe").Open()) stream.WriteByte(2);
        }
        await DependencyManager.ExtractAsync(release, archive, folder, default);
        Check(!File.Exists(Path.Combine(root, "escaped")), "ZIP traversal.");
        Check(File.ReadAllBytes(Path.Combine(folder, "deno.exe")).SequenceEqual(new byte[] { 2 }), "ZIP filename.");
        var ff = Engine.All.Single(t => t.Name == "FFmpeg");
        await RejectAsync(() => DependencyManager.ExtractAsync(
            new Release(ff, ff.InitialTag, ff.InitialHash), archive, folder, default));
    }

    // These fixtures are data only. A rejected digest must prevent all process launches.
    private static async Task TestTransactionsAsync(string root)
    {
        var handler = new FixtureServer();
        using var http = new HttpClient(handler);
        var manager = new DependencyManager(root, http);
        var active = Path.Combine(root, "active.json");
        Dictionary<string, object> tools = [];
        foreach (var engine in Engine.All)
        {
            string id = Guid.NewGuid().ToString("N");
            string folder = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
            var checksums = new Dictionary<string, string>();
            foreach (string file in engine.Files)
            {
                byte[] contents = [0, 1, 2, 3];
                File.WriteAllBytes(Path.Combine(folder, file), contents);
                checksums[file] = Convert.ToHexString(SHA256.HashData(contents));
            }
            tools[engine.Name] = new { Folder = id, Version = engine.InitialTag.TrimStart('v'), Hashes = checksums };
        }
        var original = JsonSerializer.Serialize(tools);
        File.WriteAllText(active, original);
        var results = await Task.WhenAll(manager.EnsureAsync(null, default), manager.EnsureAsync(null, default));
        Check(results[0] == results[1] && handler.Hits == 0, "Concurrent reuse must be offline.");
        Check(manager.InstalledVersions.Count == 5 &&
            manager.InstalledVersions["FFmpeg"] == manager.InstalledVersions["FFprobe"], "Version reporting.");

        handler.Tag = "2020.01.01";
        await RejectAsync(() => manager.UpdateAsync(null, default));
        Check(handler.Hits == 1, "Downgrade attempted a download.");
        handler.Tag = "2099.01.01";
        await RejectAsync(() => manager.UpdateAsync(null, default));
        Check(handler.Hits == 3 && File.ReadAllText(active) == original, "Bad digest replaced active manifest.");
        Check(!Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), "Leaked failed staging.");
        handler.Redirect = true;
        await RejectAsync(() => manager.UpdateAsync(null, default));
        Check(handler.Hits == 4, "Unexpected redirect was followed.");

        File.Copy(active, Path.Combine(root, "previous.json"));
        File.WriteAllText(active, "{invalid");
        Check(await manager.EnsureAsync(null, default) == results[0] && handler.Hits == 4, "Backup restore.");
        File.AppendAllText(results[0].YtDlp, "damaged");
        await RejectAsync(() => manager.EnsureAsync(null, default));
        Check(handler.Hits == 5, "Changed executable was reused.");
    }

    private sealed class FixtureServer : HttpMessageHandler
    {
        public string Tag { get; set; } = "";
        public bool Redirect { get; set; }
        public int Hits { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Hits++;
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            if (Redirect)
            {
                response.StatusCode = HttpStatusCode.Redirect;
                response.Headers.Location = new Uri("https://example.invalid/file");
            }
            else if (request.RequestUri?.Host == "api.github.com")
            {
                var asset = new
                {
                    name = "yt-dlp.exe", digest = "sha256:" + new string('a', 64),
                    browser_download_url = $"https://github.com/yt-dlp/yt-dlp/releases/download/{Tag}/yt-dlp.exe"
                };
                response.Content = new StringContent(JsonSerializer.Serialize(new
                {
                    tag_name = Tag, draft = false, prerelease = false, assets = new[] { asset }
                }));
            }
            else response.Content = new StringContent("mismatching bytes");
            return Task.FromResult(response);
        }
    }
}
