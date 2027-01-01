using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Updates;

namespace Snatch.Tests;

public static class UpdateTests
{
    private const string Tag = "v1.10.0";
    private static readonly byte[] Sample = "sample installer bytes"u8.ToArray();
    private static readonly string Digest = Convert.ToHexString(SHA256.HashData(Sample));
    private static readonly string AssetBase = AppUpdater.RepositoryUrl + "/releases/download/" + Tag + "/";
    private static readonly string Endpoint = $"https://api.github.com/repos/{AppUpdater.Repository}/releases/latest";

    private static void Assert(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Versions()
    {
        string[] chain = ["1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta",
            "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "v1.0.0", "1.9.9", "1.10.0", "2.0.0",
            "100000000000000000000.0.1"];
        for (int i = 1; i < chain.Length; i++)
            Assert(SemanticVersion.Parse(chain[i]).CompareTo(SemanticVersion.Parse(chain[i-1])) > 0, chain[i]);
        Assert(SemanticVersion.Parse("v1.0.0+build.5").CompareTo(SemanticVersion.Parse("1.0.0+77")) == 0,
            "Build metadata does not affect precedence");
        foreach (string bad in new[] { "", "1", "01.2.3", "2.1", "v1.2.3.4", "1.2.3-03", "1.0.0-",
            "1.2.3+abc..def", "1.2.3+bad+bad", "../1.0.1", "1.2.3\n", "1.0.0-beta/evil", "1.0.0+bad!" })
        {
            try { SemanticVersion.Parse(bad); throw new Exception("Unexpected valid tag " + bad); }
            catch (FormatException) { }
        }
    }

    private static string Metadata(string tag = Tag, bool draft = false, bool preview = false,
        string? sha = null, bool fallback = false, bool noChecksum = false, string? url = null)
    {
        string prefix = AppUpdater.RepositoryUrl + "/releases/download/" + tag + "/";
        var assets = new List<object> {
            new {name=GitHubReleases.InstallerName, state="uploaded", size=Sample.Length,
                digest=fallback ? null : "sha256:" + (sha ?? Digest),
                browser_download_url=url ?? prefix + GitHubReleases.InstallerName}
        };
        if (fallback && !noChecksum)
            assets.Add(new {name=GitHubReleases.ChecksumsName, state="uploaded",
                browser_download_url=prefix + GitHubReleases.ChecksumsName});
        return JsonSerializer.Serialize(new { tag_name=tag, body="Release notes\u202e", draft, prerelease=preview, assets });
    }

    private sealed class Handler(Func<string,HttpResponseMessage> response) : HttpMessageHandler
    {
        public int Count { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Assert(request.Headers.Authorization == null && request.Method == HttpMethod.Get, "Anonymous checks only");
            return Task.FromResult(response(request.RequestUri!.AbsoluteUri));
        }
    }

    private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    private static HttpResponseMessage Binary(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    public static async Task Run()
    {
        Versions();
        var dir = Directory.CreateTempSubdirectory("snatch-updater-");
        try
        {
            using var client = new HttpClient(new Handler(_ => Text(Metadata("v2.0.0"))));
            var upgrade = new AppUpdater(Path.Combine(dir.FullName,"birch"),client,"1.1.0");
            Assert(await upgrade.CheckAsync(true,CancellationToken.None) is
                { Status:UpdateStatus.Available, Version:"2.0.0" }, "Birch is offered to 1.1.0");
            using var patchFeed = new HttpClient(new Handler(_ => Text(Metadata("v2.0.1"))));
            var patch = new AppUpdater(Path.Combine(dir.FullName,"patch"),patchFeed,"2.0.0");
            Assert(await patch.CheckAsync(true,CancellationToken.None) is
                { Status:UpdateStatus.Available, Version:"2.0.1" }, "Patch is offered to 2.0.0");
            await CheckStates(dir.FullName);
            await SafeDownload(dir.FullName);
            await FallbackAndRedirects(dir.FullName);
        }
        finally { dir.Delete(true); }
    }

    private static async Task CheckStates(string root)
    {
        var token = CancellationToken.None;
        var handler = new Handler(url =>
        {
            Assert(url == Endpoint, "Check contacted unexpected endpoint");
            return Text(Metadata());
        });
        using var client = new HttpClient(handler);
        string path = Path.Combine(root,"check");
        AppUpdater NewClient(string installed = "1.9.0") => new(path,client,installed);
        var result = await NewClient().CheckAsync(false,token);
        Assert(result is { Status:UpdateStatus.Available, Version:"1.10.0", Notes:"Release notes" }, "Release and notes");
        Assert(result.ReleaseUrl == AppUpdater.RepositoryUrl + "/releases/tag/" + Tag, "Official release link");
        Assert((await NewClient("1.10.0").CheckAsync(false,token)).Status == UpdateStatus.Current, "Recompute cached version");
        Assert(handler.Count == 1, "Automatic check cooldown across launches");
        Assert((await NewClient("2.0.0").CheckAsync(true,token)).Status == UpdateStatus.Current &&
            handler.Count == 2, "Manual refresh and no downgrade");
        var cache = Path.Combine(path,"updates","check.json");
        File.WriteAllText(cache,"{broken}");
        await NewClient().CheckAsync(false,token);
        Assert(handler.Count == 3, "Recover from damaged cache");
        var expired = JsonNode.Parse(File.ReadAllText(cache))!;
        expired["Checked"] = DateTimeOffset.UtcNow.AddHours(-25);
        File.WriteAllText(cache,expired.ToJsonString());
        await NewClient().CheckAsync(false,token);
        Assert(handler.Count == 4, "New check after 24 hours");
        var previous = JsonNode.Parse(File.ReadAllText(cache))!.AsObject();
        previous.Remove("Series");
        previous["Tag"] = "v2.0.1";
        File.WriteAllText(cache,previous.ToJsonString());
        using var reset = new HttpClient(new Handler(_ => Text(Metadata("v1.0.0"))));
        Assert(await new AppUpdater(path,reset,"1.0.0").CheckAsync(false,token) is
            { Status:UpdateStatus.Current, Version:"1.0.0" }, "Ignore deleted releases after the version reset");
        foreach (var (content,status) in new (string,UpdateStatus)[] {
            (Metadata(draft:true),UpdateStatus.NoRelease),
            (Metadata(preview:true),UpdateStatus.NoRelease),
            (Metadata("v2.0.0-rc.1"),UpdateStatus.NoRelease),
            ("{",UpdateStatus.InvalidRelease),
            ("{}",UpdateStatus.InvalidRelease),
            (Metadata("1.2.3/escape"),UpdateStatus.InvalidRelease),
            (Metadata(sha:"bad"),UpdateStatus.InvalidRelease),
            (Metadata(fallback:true,noChecksum:true),UpdateStatus.InvalidRelease),
            (Metadata(url:"https://github.com/other/Snatch/releases/download/v1.10.0/Snatch-Setup-x64.exe"),UpdateStatus.InvalidRelease),
            (Metadata().Replace("\"assets\":", "\"assets\":[],\"assets\":"),UpdateStatus.InvalidRelease)
        })
        {
            using var fake = new HttpClient(new Handler(_ => Text(content)));
            Assert((await new AppUpdater(path, fake, "1.0.0").CheckAsync(true,token)).Status == status, "Reject bad release metadata");
        }
        using var missing = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert((await new AppUpdater(path,missing,"1.0.0").CheckAsync(true,token)).Status == UpdateStatus.NoRelease, "No release");
        using var offline = new HttpClient(new Handler(_ => throw new HttpRequestException()));
        Assert((await new AppUpdater(path,offline,"1.0.0").CheckAsync(true,token)).Status == UpdateStatus.Offline, "Offline");
        var rate = new Handler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(5));
            return response;
        });
        using var limited = new HttpClient(rate);
        for (int i = 0; i < 2; i++)
            Assert((await new AppUpdater(path,limited,"1.0.0").CheckAsync(true,token)).Status == UpdateStatus.RateLimited, "Rate limit");
        Assert(rate.Count == 1, "Respect Retry-After even across restarts");
    }

    private static async Task SafeDownload(string root)
    {
        string path = Path.Combine(root,"download");
        var token = CancellationToken.None;
        bool corrupt = true;
        using var client = new HttpClient(new Handler(url => url == Endpoint ? Text(Metadata()) :
            Binary(corrupt ? new byte[Sample.Length] : Sample)));
        var updater = new AppUpdater(path,client,"1.0.0");
        string target = Path.Combine(path,"updates",GitHubReleases.InstallerName);
        await updater.CheckAsync(true,token);
        Assert(!File.Exists(target), "Checking cannot download an installer");
        Assert((await updater.DownloadAsync(null,token)).Status == UpdateStatus.IntegrityFailure, "Digest mismatch");
        Assert(!File.Exists(target) && !await updater.LaunchAsync(token), "Rejected installer unavailable");
        corrupt = false;
        Assert((await updater.DownloadAsync(null,token)).Status == UpdateStatus.Ready, "Verified installer ready");
        Assert(File.ReadAllBytes(target).SequenceEqual(Sample), "Installer content");
        File.WriteAllBytes(target, new byte[Sample.Length]);
        Assert(!await updater.LaunchAsync(token) && updater.Current.Status == UpdateStatus.IntegrityFailure,
            "Installer tampered after verification");
        Assert(!Directory.EnumerateFiles(Path.GetDirectoryName(target)!, "*.part").Any(), "No temporary files left");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await updater.DownloadAsync(null,cancelled.Token); throw new Exception("Missed cancellation"); }
        catch (OperationCanceledException) { }
    }

    private static async Task FallbackAndRedirects(string root)
    {
        string path = Path.Combine(root,"fallback");
        var token = CancellationToken.None;
        bool unsafeRedirect = true;
        var handler = new Handler(url =>
        {
            if (url == Endpoint) return Text(Metadata(fallback:true));
            if (url == AssetBase + GitHubReleases.ChecksumsName)
                return Text(Digest + "  " + GitHubReleases.InstallerName + "\n");
            if (url == AssetBase + GitHubReleases.InstallerName)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri(unsafeRedirect ? "https://example.org/file"
                    : "https://release-assets.githubusercontent.com/file");
                return redirect;
            }
            Assert(url == "https://release-assets.githubusercontent.com/file", "Untrusted redirect");
            return Binary(Sample);
        });
        using var client = new HttpClient(handler);
        var updater = new AppUpdater(path,client,"1.0.0");
        await updater.CheckAsync(true,token);
        Assert((await updater.DownloadAsync(null,token)).Status == UpdateStatus.InvalidRelease, "Unsafe redirect");
        unsafeRedirect = false;
        Assert((await updater.DownloadAsync(null,token)).Status == UpdateStatus.Ready, "SHA256SUMS fallback");
        int before = handler.Count;
        updater = new AppUpdater(path,client,"1.0.0");
        await updater.CheckAsync(false,token);
        Assert(!await updater.LaunchAsync(token) && handler.Count == before, "Cached result cannot launch installer");
        Assert((await updater.DownloadAsync(null,token)).Status == UpdateStatus.Ready &&
            handler.Count == before + 4, "Cached result rechecked before downloading");
    }
}
