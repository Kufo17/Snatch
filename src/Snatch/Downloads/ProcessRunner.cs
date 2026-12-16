using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Downloads;

/// <summary>Runs only absolute paths supplied by the verified dependency manager.</summary>
internal static partial class ProcessRunner
{
    internal static async Task RunAsync(string executable, IEnumerable<string> arguments, string cwd,
        Action<string> stdout, TimeSpan timeout, CancellationToken token, DownloadError fallback = DownloadError.Extractor,
        Func<Stream, CancellationToken, Task>? binaryOutput = null, Action<string>? standardError = null)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
            throw new DownloadFailure(DownloadError.Dependency);
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        start.Environment["DENO_NO_UPDATE_CHECK"] = "1";
        start.Environment["DENO_NO_PROMPT"] = "1";
        start.Environment["DENO_DIR"] = Path.Combine(cwd, ".deno");
        start.Environment["PATH"] = Environment.SystemDirectory;

        using var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start()) throw new DownloadFailure(DownloadError.Dependency);
        }
        catch (Win32Exception) { throw new DownloadFailure(DownloadError.Dependency); }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or AggregateException) { }
        }

        using var stopRegistration = deadline.Token.Register(Stop);
        process.StandardInput.Close();
        DownloadError error = fallback;
        async Task Consume(StreamReader stream, Action<string> accept)
        {
            try
            {
                // Bound individual lines even if a remote title or extractor payload is malformed.
                var buffer = new char[8192];
                var line = new StringBuilder();
                while (await stream.ReadAsync(buffer.AsMemory(), deadline.Token) is int n && n != 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (buffer[i] is '\r' or '\n')
                        {
                            if (line.Length != 0) accept(line.ToString());
                            line.Clear();
                        }
                        else if (line.Length < 2_000_000) line.Append(buffer[i]);
                        else throw new DownloadFailure(DownloadError.Extractor);
                    }
                }
                if (line.Length != 0) accept(line.ToString());
            }
            catch { Stop(); throw; }
        }
        async Task ConsumeOutput()
        {
            if (binaryOutput == null) await Consume(process.StandardOutput, stdout);
            else
            {
                try { await binaryOutput(process.StandardOutput.BaseStream, deadline.Token); }
                catch { Stop(); throw; }
            }
        }
        try
        {
            await Task.WhenAll(ConsumeOutput(),
                Consume(process.StandardError, line =>
                {
                    standardError?.Invoke(line);
                    var reason = Classify(line, error);
                    if (fallback != DownloadError.Processing || reason is DownloadError.DiskFull or DownloadError.Permission)
                        error = reason;
                }),
                process.WaitForExitAsync(deadline.Token));
            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested) throw new TimeoutException();
            if (process.ExitCode != 0) throw new DownloadFailure(error);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException &&
            !token.IsCancellationRequested && fallback == DownloadError.Processing)
        {
            throw new DownloadFailure(DownloadError.Processing);
        }
        finally
        {
            Stop();
            if (!process.HasExited)
            {
                try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (TimeoutException) { }
            }
        }
    }

    [GeneratedRegex(@"\b(?:HTTP(?:/\d(?:\.\d)?)?(?:\s?error)?|status(?: code)?)[:= ]{1,5}([45]\d{2})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HttpStatus();

    internal static DownloadError Classify(string line, DownloadError fallback = DownloadError.Extractor)
    {
        bool Has(string text) => line.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("no space left") || Has("disk full") || Has("not enough space") || Has("errno 28"))
            return DownloadError.DiskFull;
        if (Has("permission denied") || Has("access is denied")) return DownloadError.Permission;
        if (int.TryParse(HttpStatus().Match(line).Groups[1].Value, out int status))
            return DownloadQueue.HttpFailure(status);
        if (Has("too many requests") || Has("rate limit")) return DownloadError.RateLimit;
        if (Has("certificate verify failed") || Has("private") || Has("login") || Has("log in") || Has("sign in")
            || Has("age-restricted") || Has("authentication") || Has("DRM") || Has("not available in your country"))
            return DownloadError.Restricted;
        if (Has("unsupported url") || Has("no suitable extractor") || Has("unsupportederror"))
            return DownloadError.Unsupported;
        if (Has("410 Gone") || Has("notfounderror") || Has("unavailable") || Has("removed")
            || Has("no video formats") || Has("not available") || Has("no downloadable"))
            return DownloadError.Unavailable;
        if (Has("timed out") || Has("timeout") || Has("network") || Has("connection") || Has("getaddrinfo")
            || Has("unable to download webpage") || Has("temporary failure") || Has("name resolution")
            || Has("incomplete read") || Has("HTTP error 5") || Has("readerror") || Has("HTTPError: 5"))
            return DownloadError.Network;
        if (Has("ffmpeg") || Has("ffprobe") || Has("postprocessing")) return DownloadError.Processing;
        return fallback;
    }
}
