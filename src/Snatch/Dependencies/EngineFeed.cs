using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Dependencies;

internal sealed record Engine(string Name, string Repository, string AssetPattern, string[] Files,
    string InitialTag, string InitialHash)
{
    // Keep tested bootstrap releases independent of API availability and rate limits.
    internal static readonly Engine[] All =
    [
        new("yt-dlp", "yt-dlp/yt-dlp", "yt-dlp.exe", ["yt-dlp.exe"], "2026.12.12",
            "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6"),
        new("gallery-dl", "mikf/gallery-dl", "gallery-dl.exe", ["gallery-dl.exe"], "v1.32.23",
            "558efa58ac58504c2a2612f91598f6d60cd55d7a07bf7b075007c89ad2c68397"),
        new("Deno", "denoland/deno", "deno-x86_64-pc-windows-msvc.zip", ["deno.exe"], "v2.9.9",
            "efdeb5d780faba02b4af2dddaaae6b360c188f97f0e43774df56e0240b7aeade"),
        new("FFmpeg", "GyanD/codexffmpeg", "ffmpeg-{tag}-essentials_build.zip", ["ffmpeg.exe", "ffprobe.exe"],
            "9.1", "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd")
    ];

    internal bool IsCodeberg => Name == "gallery-dl";
    internal string Host => IsCodeberg ? "https://codeberg.org" : "https://github.com";
    internal string Api => IsCodeberg ? "https://codeberg.org/api/v1" : "https://api.github.com";
    internal string Asset(string tag) => AssetPattern.Replace("{tag}", tag);
    internal string BaseUrl(string tag) => $"{Host}/{Repository}/releases/download/{tag}/";
}

internal sealed record Release(Engine Engine, string Tag, string Hash)
{
    internal string Version => Tag.TrimStart('v');
    internal string Asset => Engine.Asset(Tag);
    internal string Url => Engine.BaseUrl(Tag) + Asset;
}

internal sealed class EngineFeed(HttpClient client)
{
    internal static HttpClient CreateClient()
    {
        var http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        }) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Snatch/" + Updates.AppUpdater.CurrentVersion);
        return http;
    }

    internal static Version ParseVersion(string? text)
    {
        if (text is null || text.Length > 32 || !Regex.IsMatch(text, @"\A[0-9]+(?:\.[0-9]+){1,3}\z")
            || !Version.TryParse(text, out var version))
            throw new InvalidDataException("Unexpected release version.");
        return version;
    }

    internal static bool ValidHash(string? hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit);

    internal static string ReadChecksum(string text, string file)
    {
        foreach (var line in text.Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 2 && fields[1] == file && ValidHash(fields[0]))
                return fields[0];
        }
        throw new InvalidDataException("Missing release checksum.");
    }

    internal async Task<Release?> LatestAsync(Engine engine, string? verifiedVersion, CancellationToken token)
    {
        var url = $"{engine.Api}/repos/{engine.Repository}/releases/latest";
        using var json = JsonDocument.Parse(await SmallFileAsync(url, token));
        var root = json.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Expected a stable release.");
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        ParseVersion(tag.StartsWith('v') ? tag[1..] : tag);
        var file = engine.Asset(tag);
        var asset = root.GetProperty("assets").EnumerateArray().Single(a => a.GetProperty("name").GetString() == file);
        if (asset.GetProperty("browser_download_url").GetString() != engine.BaseUrl(tag) + file)
            throw new InvalidDataException("Unexpected release location.");

        // Only request a separate checksum for a new, unpinned Codeberg download.
        if (tag.TrimStart('v') == verifiedVersion) return null;
        if (engine.IsCodeberg && tag == engine.InitialTag) return new(engine, tag, engine.InitialHash);

        string hash;
        if (engine.IsCodeberg)
        {
            string sums = await SmallFileAsync(engine.BaseUrl(tag) + "SHA256SUMS", token);
            hash = ReadChecksum(sums, file);
        }
        else
        {
            var digest = asset.GetProperty("digest").GetString();
            if (digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) || !ValidHash(digest[7..]))
                throw new InvalidDataException("Release has no SHA-256 digest.");
            hash = digest[7..];
        }
        return new(engine, tag, hash);
    }

    private async Task<string> SmallFileAsync(string url, CancellationToken token)
    {
        using var output = new MemoryStream();
        await TransferAsync(url, output, 1024 * 1024, TimeSpan.FromSeconds(30), token);
        return System.Text.Encoding.UTF8.GetString(output.ToArray());
    }

    internal async Task DownloadAsync(Release release, string target, CancellationToken token)
    {
        await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await TransferAsync(release.Url, file, 256 * 1024 * 1024, TimeSpan.FromMinutes(12), token);
        file.Position = 0;
        byte[] actual = await SHA256.HashDataAsync(file, token);
        if (!CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(release.Hash)))
            throw new InvalidDataException("Release checksum mismatch.");
    }

    private async Task TransferAsync(string url, Stream output, int limit, TimeSpan timeout, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            // Retry a stalled connection once without restarting a long transfer that already timed out.
            deadline.CancelAfter(TimeSpan.FromSeconds(attempt == 0 ? 12 : 30));
            try
            {
                output.Position = 0;
                output.SetLength(0);
                using var response = await OpenAsync(new Uri(url), deadline.Token);
                response.EnsureSuccessStatusCode();
                deadline.CancelAfter(timeout);
                if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Oversized release.");
                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
                byte[] buffer = new byte[65536];
                int n;
                while ((n = await stream.ReadAsync(buffer, deadline.Token)) != 0)
                {
                    if (output.Position + n > limit) throw new InvalidDataException("Oversized release.");
                    await output.WriteAsync(buffer.AsMemory(0, n), deadline.Token);
                }
                return;
            }
            catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
            {
                if (attempt != 0 || output.Position != 0 && output is FileStream)
                    throw new HttpRequestException("Release download timed out.", ex);
            }
            catch (HttpRequestException ex) when (attempt < 2
                && ex.StatusCode is null or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError) { }
            catch (HttpIOException) when (attempt < 2) { }
            await Task.Delay(TimeSpan.FromSeconds(1 << attempt), token);
        }
    }

    private async Task<HttpResponseMessage> OpenAsync(Uri url, CancellationToken token)
    {
        for (int redirects = 0; redirects <= 4; redirects++)
        {
            if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
                url.IdnHost is not ("github.com" or "api.github.com" or "release-assets.githubusercontent.com"
                    or "objects.githubusercontent.com" or "codeberg.org"))
                throw new InvalidDataException("Unexpected release host.");
            var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            using (response)
                url = new Uri(url, response.Headers.Location ?? throw new InvalidDataException("Empty redirect."));
        }
        throw new InvalidDataException("Too many release redirects.");
    }
}
