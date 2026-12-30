using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Dependencies;

public sealed record ToolPaths(string YtDlp, string GalleryDl, string Ffmpeg, string Ffprobe, string Deno);
public sealed record ToolUpdateResult(ToolPaths Paths, IReadOnlyList<string> Updated, IReadOnlyList<string> Unavailable);

/// <summary>Owns one per-user engine directory. A job keeps its original paths across updates.</summary>
public sealed class DependencyManager
{
    private sealed record Installation(string Version, string Folder, Dictionary<string, string> Hashes);
    private readonly record struct Stamp(long Size, DateTime Modified, string Hash);
    private static readonly HttpClient Http = EngineFeed.CreateClient();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, Stamp> verified = [];
    private readonly string root;
    private readonly EngineFeed feed;
    private string Active => Path.Combine(root, "active.json");
    private string Previous => Path.Combine(root, "previous.json");
    private bool pruned;

    public DependencyManager(string root) : this(root, Http) { }

    internal DependencyManager(string root, HttpClient http)
    {
        this.root = Path.GetFullPath(root);
        feed = new EngineFeed(http);
    }

    public IReadOnlyDictionary<string, string> InstalledVersions
    {
        get
        {
            Dictionary<string, string> result = [];
            var installed = Read(Active);
            foreach (var tool in Engine.All)
            {
                if (!installed.TryGetValue(tool.Name, out var item) ||
                    !tool.Files.All(f => File.Exists(Path.Combine(root, item.Folder, f)))) continue;
                result[tool.Name] = item.Version;
                if (tool.Name == "FFmpeg") result["FFprobe"] = item.Version;
            }
            return result;
        }
    }

    public Task<ToolPaths> EnsureAsync(IProgress<string>? progress, CancellationToken token) =>
        Task.Run(async () => (await PrepareAsync(false, progress, token)).Paths, token);

    public Task<ToolUpdateResult> UpdateAsync(IProgress<string>? progress, CancellationToken token) =>
        Task.Run(() => PrepareAsync(true, progress, token), token);

    private Dictionary<string, Installation> Read(string path)
    {
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: <= 32768 }) return [];
            var items = JsonSerializer.Deserialize<Dictionary<string, Installation>>(File.ReadAllText(path));
            if (items == null || items.Count != Engine.All.Length) return [];
            foreach (var tool in Engine.All)
            {
                if (!items.TryGetValue(tool.Name, out var item) || item?.Folder?.Length != 32 ||
                    !Guid.TryParseExact(item.Folder, "N", out _) || item.Hashes == null ||
                    !tool.Files.All(f => EngineFeed.ValidHash(item.Hashes.GetValueOrDefault(f)))) return [];
                EngineFeed.ParseVersion(item.Version);
            }
            return items;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { return []; }
    }

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, token));
    }

    private async Task<bool> IsVerifiedAsync(Engine engine, Installation item, CancellationToken token)
    {
        var directory = new DirectoryInfo(Path.Combine(root, item.Folder));
        if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        foreach (var name in engine.Files)
        {
            var file = new FileInfo(Path.Combine(directory.FullName, name));
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var stamp = new Stamp(file.Length, file.LastWriteTimeUtc, item.Hashes[name]);
            if (verified.TryGetValue(file.FullName, out var cached) && cached == stamp) continue;
            if (!StringComparer.OrdinalIgnoreCase.Equals(stamp.Hash, await HashAsync(file.FullName, token)))
                return false;
            verified[file.FullName] = stamp;
        }
        return true;
    }

    private async Task<ToolUpdateResult> PrepareAsync(bool update, IProgress<string>? progress, CancellationToken token)
    {
        await gate.WaitAsync(token);
        var staged = new List<string>();
        try
        {
            Directory.CreateDirectory(root);
            var current = Read(Active);
            var backup = Read(Previous);
            // Prune only on first use. A running job may still hold paths from an earlier update.
            if (!pruned)
            {
                Prune(current.Values.Concat(backup.Values).Select(i => i.Folder));
                pruned = true;
            }
            Dictionary<string, Installation> next = [];
            List<string> updated = [], unavailable = [];
            bool repaired = false;
            foreach (var engine in Engine.All)
            {
                token.ThrowIfCancellationRequested();
                var item = current.GetValueOrDefault(engine.Name);
                if (item == null || !await IsVerifiedAsync(engine, item, token))
                {
                    repaired = true;
                    item = backup.GetValueOrDefault(engine.Name);
                    if (item != null && !await IsVerifiedAsync(engine, item, token)) item = null;
                }

                if (item == null || update)
                {
                    progress?.Report(engine.Name);
                    try
                    {
                        var replacement = await StageAsync(engine, item, update, token);
                        if (replacement != null)
                        {
                            item = replacement;
                            staged.Add(item.Folder);
                            updated.Add(engine.Name);
                        }
                    }
                    catch (Exception ex) when (update && item != null && ex is HttpRequestException or HttpIOException)
                    {
                        // Only a verified installed copy may stand in for an unreachable publisher.
                        // Integrity failures and caller cancellation still abort the transaction.
                        token.ThrowIfCancellationRequested();
                        unavailable.Add(engine.Name);
                    }
                }
                next[engine.Name] = item ?? throw new InvalidDataException("Missing engine.");
            }

            token.ThrowIfCancellationRequested();
            if (repaired || staged.Count != 0)
            {
                var temp = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(next), token);
                    if (File.Exists(Active)) File.Replace(temp, Active, repaired ? null : Previous);
                    else File.Move(temp, Active);
                    staged.Clear();
                }
                finally { TryDeleteFile(temp); }
            }

            string PathFor(string key, string file) => Path.Combine(root, next[key].Folder, file);
            var paths = new ToolPaths(PathFor("yt-dlp", "yt-dlp.exe"), PathFor("gallery-dl", "gallery-dl.exe"),
                PathFor("FFmpeg", "ffmpeg.exe"), PathFor("FFmpeg", "ffprobe.exe"), PathFor("Deno", "deno.exe"));
            return new(paths, updated, unavailable);
        }
        finally
        {
            try { foreach (string id in staged) RemoveStaging(id); }
            finally { gate.Release(); }
        }
    }

    private async Task<Installation?> StageAsync(Engine engine, Installation? current, bool update, CancellationToken token)
    {
        var release = update ? await feed.LatestAsync(engine, current?.Version, token)
            : new Release(engine, engine.InitialTag, engine.InitialHash);
        if (release == null) return null;
        var version = EngineFeed.ParseVersion(release.Version);
        var minimum = EngineFeed.ParseVersion(current?.Version ?? engine.InitialTag.TrimStart('v'));
        if (version < minimum) throw new InvalidDataException("Release would downgrade the engine.");
        if (current != null && version == minimum) return null;

        var id = Guid.NewGuid().ToString("N");
        try { return await InstallAsync(release, id, token); }
        catch { RemoveStaging(id); throw; }
    }

    private async Task<Installation> InstallAsync(Release release, string id, CancellationToken token)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
        File.WriteAllText(Path.Combine(folder, ".snatch"), "");
        string package = Path.Combine(folder, "download.tmp");
        await feed.DownloadAsync(release, package, token);
        if (release.Asset.EndsWith(".zip", StringComparison.Ordinal))
        {
            await ExtractAsync(release, package, folder, token);
            File.Delete(package);
        }
        else File.Move(package, Path.Combine(folder, release.Engine.Files.Single()));

        Dictionary<string, string> hashes = [];
        foreach (var name in release.Engine.Files)
        {
            var path = Path.Combine(folder, name);
            hashes[name] = await HashAsync(path, token);
            await TestExecutableAsync(path, release.Version, token);
        }
        return new(release.Version, id, hashes);
    }

    internal static async Task ExtractAsync(Release release, string archive, string folder, CancellationToken token)
    {
        // Never materialize an archive-supplied path. Only copy the known entries to fixed filenames.
        using var zip = ZipFile.OpenRead(archive);
        foreach (var name in release.Engine.Files)
        {
            var path = release.Engine.Name == "FFmpeg" ? $"ffmpeg-{release.Tag}-essentials_build/bin/{name}" : name;
            var entry = zip.GetEntry(path);
            if (entry is null || entry.Length <= 0 || entry.Length > 384 * 1024 * 1024)
                throw new InvalidDataException("Missing or oversized engine.");
            await using var from = entry.Open();
            await using var to = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, FileOptions.Asynchronous);
            await from.CopyToAsync(to, token);
            if (to.Length != entry.Length) throw new InvalidDataException("Incomplete engine.");
        }
    }

    private static async Task TestExecutableAsync(string path, string expected, CancellationToken token)
    {
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(path)!
        };
        string[] args = Path.GetFileName(path) switch
        {
            "ffmpeg.exe" or "ffprobe.exe" => ["-version"],
            "gallery-dl.exe" => ["--config-ignore", "--version"],
            "yt-dlp.exe" => ["--ignore-config", "--no-plugin-dirs", "--no-remote-components", "--version"],
            "deno.exe" => ["--version"],
            _ => throw new InvalidDataException("Unknown engine.")
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        info.Environment["PATH"] = Environment.SystemDirectory;
        info.Environment["DENO_NO_UPDATE_CHECK"] = "1";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var process = Process.Start(info) ?? throw new InvalidDataException("Could not launch engine.");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(stdout, stderr);
            if (process.ExitCode != 0 || !(await stdout).Contains(expected, StringComparison.Ordinal))
                throw new InvalidDataException("Engine failed version check.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidDataException("Engine check timed out.");
        }
        finally
        {
            if (!process.HasExited)
                try { process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private void Prune(IEnumerable<string> keep)
    {
        var referenced = keep.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            var id = Path.GetFileName(directory);
            if (!referenced.Contains(id) && Guid.TryParseExact(id, "N", out _)) RemoveStaging(id);
        }
    }

    private void RemoveStaging(string id)
    {
        string directory = Path.Combine(root, id);
        string marker = Path.Combine(directory, ".snatch");
        if (!File.Exists(marker)) return;
        try
        {
            if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var name in Engine.All.SelectMany(t => t.Files).Append("download.tmp"))
                File.Delete(Path.Combine(directory, name));
            File.Delete(marker);
            Directory.Delete(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
