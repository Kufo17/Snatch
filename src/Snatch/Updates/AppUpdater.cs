using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Updates;

public enum UpdateStatus
{
    Idle, Current, Available, Ready, Offline, RateLimited, NoRelease, InvalidRelease,
    IntegrityFailure, DownloadFailed, LaunchFailed, Unconfigured
}

public sealed record UpdateResult(UpdateStatus Status, string Version = "", string Notes = "", string ReleaseUrl = "");

/// <summary>Application releases have a fixed upstream and a lifecycle separate from media tools.</summary>
public sealed class AppUpdater
{
    internal const string Repository = "Kufo17/Snatch";
    public static string RepositoryUrl => "https://github.com/" + Repository;
    public static string CurrentVersion { get; } =
        typeof(AppUpdater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? typeof(AppUpdater).Assembly.GetName().Version!.ToString(3);

    private static readonly HttpClient Client = GitHubReleases.CreateClient();
    private readonly GitHubReleases feed;
    private readonly SemanticVersion installed;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string folder;
    private string Installer => Path.Combine(folder, GitHubReleases.InstallerName);
    private string CacheFile => Path.Combine(folder, "check.json");
    private Release? release;
    private byte[]? verified;
    private DateTimeOffset retryAt;

    // The cache is informational. Neither an installer location nor a trusted digest is loaded from disk.
    // Caches from before the version reset can advertise releases that no longer exist.
    private const int ReleaseSeries = 1;
    private sealed record Cache(DateTimeOffset Checked, DateTimeOffset RetryAt, UpdateStatus Status,
        string Tag, string Notes, int Series);
    public UpdateResult Current { get; private set; } = new(UpdateStatus.Idle);

    public AppUpdater(string dataRoot) : this(dataRoot, Client, CurrentVersion) { }

    internal AppUpdater(string dataRoot, HttpClient client, string version)
    {
        installed = SemanticVersion.Parse(version);
        folder = Path.Combine(Path.GetFullPath(dataRoot), "updates");
        feed = new GitHubReleases(client);
    }

    public Task<UpdateResult> CheckAsync(bool manual, CancellationToken token) =>
        RunAsync(ct => CheckCoreAsync(manual, ct), token);

    public Task<UpdateResult> DownloadAsync(IProgress<double>? progress, CancellationToken token) =>
        RunAsync(ct => DownloadCoreAsync(progress, ct), token);

    private Task<UpdateResult> RunAsync(Func<CancellationToken, Task<UpdateResult>> operation, CancellationToken token) =>
        Task.Run(async () =>
        {
            await gate.WaitAsync(token);
            try { return Current = await operation(token); }
            finally { gate.Release(); }
        }, token);

    private UpdateResult Describe(string tag, string notes)
    {
        var version = SemanticVersion.Parse(tag);
        if (!version.Stable) return new(UpdateStatus.NoRelease);
        bool available = version.CompareTo(installed) > 0;
        return new(available ? UpdateStatus.Available : UpdateStatus.Current,
            version.Value, available ? notes : "", $"{RepositoryUrl}/releases/tag/{Uri.EscapeDataString(tag)}");
    }

    private async Task<UpdateResult> CheckCoreAsync(bool manual, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var cache = ReadCache();
        if (cache != null && cache.RetryAt > retryAt) retryAt = cache.RetryAt;
        if (now < retryAt) return new(UpdateStatus.RateLimited);
        if (!manual && cache?.Series == ReleaseSeries && cache.Status != UpdateStatus.RateLimited &&
            now - cache.Checked < TimeSpan.FromHours(24))
        {
            if (Current.Status == UpdateStatus.Ready) return Current;
            return cache.Status is UpdateStatus.Available or UpdateStatus.Current
                ? Describe(cache.Tag, cache.Notes) : new(cache.Status);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        UpdateResult result;
        try
        {
            var latest = await feed.LatestAsync(timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            release = latest;
            verified = null;
            result = release == null ? new(UpdateStatus.NoRelease) : Describe(release.Tag, release.Notes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (Expected(ex))
        {
            verified = null;
            release = null;
            result = new(Failure(ex, UpdateStatus.InvalidRelease));
        }
        SaveCache(new(now, retryAt, result.Status, release?.Tag ?? "", result.Notes, ReleaseSeries));
        return result;
    }

    private async Task<UpdateResult> DownloadCoreAsync(IProgress<double>? progress, CancellationToken token)
    {
        if (Current.Status == UpdateStatus.Ready || Current.Version == "" ||
            Current.Status == UpdateStatus.Current) return Current;
        if (retryAt > DateTimeOffset.UtcNow) return Current with { Status = UpdateStatus.RateLimited };
        var selected = Current;
        if (release == null)
        {
            // An available version restored from last startup must be confirmed by GitHub.
            selected = await CheckCoreAsync(true, token);
            if (selected.Status != UpdateStatus.Available || selected.Version != Current.Version) return selected;
        }
        var candidate = release;
        if (candidate == null || candidate.Version.CompareTo(installed) <= 0 ||
            candidate.Version.Value != selected.Version) return new(UpdateStatus.InvalidRelease);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            EnsureFolder();
            var hash = await feed.ExpectedHashAsync(candidate, timeout.Token);
            await feed.DownloadAsync(candidate, hash, temp, progress, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            File.Move(temp, Installer, true);
            verified = hash;
            return selected with { Status = UpdateStatus.Ready };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (Expected(ex))
        {
            verified = null;
            var status = Failure(ex, UpdateStatus.DownloadFailed);
            if (status == UpdateStatus.RateLimited)
                SaveCache(new(DateTimeOffset.UtcNow, retryAt, UpdateStatus.Available, candidate.Tag, selected.Notes, ReleaseSeries));
            return selected with { Status = status };
        }
        finally { TryDelete(temp); }
    }

    /// <summary>Call only from the user's explicit install command. On success the app should exit.</summary>
    public async Task<bool> LaunchAsync(CancellationToken token)
    {
        bool started = false;
        await RunAsync(async ct =>
        {
            if (Current.Status != UpdateStatus.Ready || verified == null || release == null) return Current;
            try
            {
                EnsureFolder();
                var file = new FileInfo(Installer);
                if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length != release.Size)
                    throw new CryptographicException();
                // Hold the file open without write/delete sharing until Windows starts the interactive installer.
                await using var stream = File.Open(Installer, FileMode.Open, FileAccess.Read, FileShare.Read);
                byte[] actual = await SHA256.HashDataAsync(stream, ct);
                if (!CryptographicOperations.FixedTimeEquals(actual, verified)) throw new CryptographicException();
                ct.ThrowIfCancellationRequested();
                using var process = Process.Start(new ProcessStartInfo(Installer)
                    { UseShellExecute = false, WorkingDirectory = folder });
                started = process != null;
                return started ? Current : Current with { Status = UpdateStatus.LaunchFailed };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (Expected(ex))
            {
                verified = null;
                return Current with { Status = ex is CryptographicException
                    ? UpdateStatus.IntegrityFailure : UpdateStatus.LaunchFailed };
            }
        }, token);
        return started;
    }

    private UpdateStatus Failure(Exception ex, UpdateStatus fallback)
    {
        if (ex is RateLimited limit)
        {
            retryAt = limit.RetryAt;
            return UpdateStatus.RateLimited;
        }
        return ex switch
        {
            CryptographicException => UpdateStatus.IntegrityFailure,
            HttpRequestException { StatusCode: HttpStatusCode.NotFound } => UpdateStatus.NoRelease,
            HttpRequestException or OperationCanceledException or HttpIOException => UpdateStatus.Offline,
            InvalidDataException or FormatException or JsonException or InvalidOperationException or
                System.Collections.Generic.KeyNotFoundException => UpdateStatus.InvalidRelease,
            _ => fallback
        };
    }

    private static bool Expected(Exception ex) => ex is HttpRequestException or RateLimited or
        OperationCanceledException or IOException or UnauthorizedAccessException or SecurityException or
        InvalidDataException or FormatException or JsonException or InvalidOperationException or
        System.Collections.Generic.KeyNotFoundException or ArgumentException or CryptographicException or Win32Exception;

    private void EnsureFolder()
    {
        var directory = Directory.CreateDirectory(folder);
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
    }

    private Cache? ReadCache()
    {
        try
        {
            if (new FileInfo(CacheFile) is not { Exists: true, Length: <= 65536 }) return null;
            var cache = JsonSerializer.Deserialize<Cache>(File.ReadAllText(CacheFile));
            if (cache == null || cache.Checked > DateTimeOffset.UtcNow ||
                cache.RetryAt > cache.Checked.AddDays(1) || cache.Notes is not { Length: <= 8192 }) return null;
            if (cache.Status is UpdateStatus.Available or UpdateStatus.Current)
                return SemanticVersion.Parse(cache.Tag).Stable ? cache : null;
            return cache.Status is UpdateStatus.NoRelease or UpdateStatus.Offline or UpdateStatus.RateLimited
                or UpdateStatus.InvalidRelease ? cache : null;
        }
        catch (Exception ex) when (Expected(ex)) { return null; }
    }

    private void SaveCache(Cache cache)
    {
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            EnsureFolder();
            using (var file = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(file, cache);
            File.Move(temp, CacheFile, true);
        }
        catch (Exception ex) when (Expected(ex)) { /* Non-writable portable storage must not block checks. */ }
        finally { TryDelete(temp); }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (Expected(ex)) { }
    }
}
