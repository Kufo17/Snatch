using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Updates;

internal sealed record Release(string Tag, SemanticVersion Version, string Notes, string Installer,
    long Size, string? Digest, string? Checksums);

internal sealed class RateLimited(DateTimeOffset retryAt) : Exception
{
    internal DateTimeOffset RetryAt { get; } = retryAt;
}

internal sealed class GitHubReleases(HttpClient client)
{
    internal const string InstallerName = "Snatch-Setup-x64.exe";
    internal const string ChecksumsName = "SHA256SUMS.txt";
    private const int InstallerLimit = 256 * 1024 * 1024;
    private const string Endpoint = "https://api.github.com/repos/" + AppUpdater.Repository + "/releases/latest";

    internal static HttpClient CreateClient() => new(new SocketsHttpHandler
    {
        UseCookies = false, AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal async Task<Release?> LatestAsync(CancellationToken token)
    {
        byte[] json = await SmallFileAsync(Endpoint, 1024 * 1024, token);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.GetProperty("prerelease").GetBoolean() || root.GetProperty("draft").GetBoolean()) return null;
        string tag = root.GetProperty("tag_name").GetString() ?? throw new InvalidDataException();
        var version = SemanticVersion.Parse(tag);
        if (!version.Stable) return null;
        string body = root.TryGetProperty("body", out var notes) ? notes.GetString() ?? "" : "";
        // Only plain text is displayed. No remote images, links or Markdown execution.
        string text = new(body.Take(8192).Where(c => c is '\r' or '\n' or '\t' || !char.IsControl(c)
            && c is not (>= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')).ToArray());

        var assets = root.GetProperty("assets").EnumerateArray();
        var setup = assets.Single(a => a.GetProperty("name").GetString() == InstallerName);
        long size = setup.GetProperty("size").GetInt64();
        if (size is <= 0 or > InstallerLimit) throw new InvalidDataException();
        string url = AssetUrl(setup, tag, InstallerName);
        string? digest = setup.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
        if (digest != null)
        {
            if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || !ValidHash(digest[7..]))
                throw new InvalidDataException();
            return new(tag, version, text, url, size, digest[7..], null);
        }
        // Older GitHub assets lack digest metadata. Only use a manifest on this exact release.
        var manifest = assets.Single(a => a.GetProperty("name").GetString() == ChecksumsName);
        return new(tag, version, text, url, size, null, AssetUrl(manifest, tag, ChecksumsName));
    }

    private static bool ValidHash(string s) => s.Length == 64 && s.All(Uri.IsHexDigit);

    private static string AssetUrl(JsonElement asset, string tag, string name)
    {
        string? url = asset.GetProperty("browser_download_url").GetString();
        string prefix = AppUpdater.RepositoryUrl + "/releases/download/";
        if (asset.GetProperty("state").GetString() != "uploaded" ||
            url != $"{prefix}{tag}/{name}" && url != $"{prefix}{Uri.EscapeDataString(tag)}/{name}")
            throw new InvalidDataException();
        return url;
    }

    internal async Task<byte[]> ExpectedHashAsync(Release release, CancellationToken token)
    {
        if (release.Digest != null) return Convert.FromHexString(release.Digest);
        var bytes = await SmallFileAsync(release.Checksums!, 64 * 1024, token);
        var match = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split('\n')
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Single(parts => parts.Length == 2 && (parts[1] == InstallerName || parts[1] == "*" + InstallerName));
        if (!ValidHash(match[0])) throw new InvalidDataException();
        return Convert.FromHexString(match[0]);
    }

    internal async Task DownloadAsync(Release release, byte[] hash, string path, IProgress<double>? progress,
        CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await TransferAsync(release.Installer, file, release.Size, progress, token);
        file.Position = 0;
        byte[] actual = await SHA256.HashDataAsync(file, token);
        if (file.Length != release.Size || !CryptographicOperations.FixedTimeEquals(hash, actual))
            throw new CryptographicException();
    }

    private async Task<byte[]> SmallFileAsync(string url, int limit, CancellationToken token)
    {
        using var output = new MemoryStream();
        await TransferAsync(url, output, limit, null, token);
        return output.ToArray();
    }

    private async Task TransferAsync(string url, Stream output, long limit, IProgress<double>? progress,
        CancellationToken token)
    {
        var target = new Uri(url);
        bool api = url == Endpoint;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        for (int hop = 0; hop <= 3; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            request.Headers.UserAgent.ParseAdd("Snatch/" + AppUpdater.CurrentVersion);
            if (api)
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
                throw new RateLimited(RetryAt(response));
            if (!api && response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.MovedPermanently
                or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                // Keep redirects on GitHub's HTTPS release storage. No credentials are sent.
                var next = response.Headers.Location;
                if (next == null || !next.IsAbsoluteUri || next.Scheme != "https" || !next.IsDefaultPort ||
                    next.UserInfo != "" || next.Host is not ("release-assets.githubusercontent.com"
                        or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                    throw new InvalidDataException();
                target = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > limit)
                throw new InvalidDataException();
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            byte[] buffer = new byte[65536];
            int read, last = -1;
            while ((read = await input.ReadAsync(buffer, timeout.Token)) != 0)
            {
                if (output.Length + read > limit) throw new InvalidDataException();
                await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                int percent = (int)(output.Length * 100 / limit);
                if (progress != null && percent != last) { progress.Report(percent); last = percent; }
            }
            return;
        }
        throw new InvalidDataException();
    }

    private static DateTimeOffset RetryAt(HttpResponseMessage response)
    {
        var now = DateTimeOffset.UtcNow;
        var retry = response.Headers.RetryAfter;
        if (retry?.Date is { } date && date > now) return date;
        if (retry?.Delta is { } delay && delay > TimeSpan.Zero) return now.Add(delay);
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values) &&
            long.TryParse(values.FirstOrDefault(), out long unix) && unix > now.ToUnixTimeSeconds() && unix <= 253402300799)
            return DateTimeOffset.FromUnixTimeSeconds(unix);
        return now.AddMinutes(1);
    }
}
