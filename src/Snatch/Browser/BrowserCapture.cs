using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Snatch.Browser;

public static class BrowserCapture
{
    // Take the identity before any popup can become the foreground window.
    public static BrowserSnapshot CaptureForeground()
    {
        var window = GetForegroundWindow();
        if (window != 0 && GetWindowThreadProcessId(window, out int pid) != 0)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                var className = new StringBuilder(128);
                GetClassNameW(window, className, className.Capacity);
                return new BrowserSnapshot(window, pid, process.ProcessName, className.ToString());
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
            {
                // The window closed or belongs to an inaccessible process.
            }
        }
        return new BrowserSnapshot(0, 0, "", "");
    }

    public static bool IsSupported(string processName) => BrowserAdapter.ForProcess(processName) != null;

    public static bool TryNormalize(string? input, out string url)
    {
        url = "";
        if (string.IsNullOrWhiteSpace(input) || input.Length > 8192) return false;
        string value = input.Trim(' ');
        if (value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '\\' or '<' or '>' or '"'
            or '\u200b' or '\u200e' or '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069'))
            return false;
        for (int i = 0; i < value.Length; i++)
            if (value[i] == '%' && (i + 2 >= value.Length || !Uri.IsHexDigit(value[i + 1]) || !Uri.IsHexDigit(value[i + 2])))
                return false;

        bool explicitScheme = value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                              value.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        // Browsers often hide the scheme, even in the accessibility tree.
        string candidate = explicitScheme ? value : "https://" + value;
        var authority = candidate.AsSpan(candidate.IndexOf("://", StringComparison.Ordinal) + 3);
        int end = authority.IndexOfAny('/', '?', '#');
        if (end >= 0) authority = authority[..end];
        if (authority.IsEmpty || authority.Contains('@') || authority[^1] == ':' || authority.Contains('%'))
            return false;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || uri.Port == 0 ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return false;
        try
        {
            string host = uri.IdnHost;
            if (uri.HostNameType == UriHostNameType.Dns)
            {
                string domain = host.TrimEnd('.');
                if (!uri.IsLoopback && !domain.Contains('.')) return false;
                if (domain.Length > 253 || domain.Split('.').Any(part => part.Length is 0 or > 63 ||
                    part[0] == '-' || part[^1] == '-' || part.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
                    return false;
            }
            // Reject ambiguous numeric shorthands and octal/hex IP spellings.
            if (uri.HostNameType == UriHostNameType.IPv4 && !authority.StartsWith(host, StringComparison.Ordinal))
                return false;
            if (!explicitScheme && (uri.IsLoopback || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip))))
                uri = new Uri("http://" + value);
            url = uri.AbsoluteUri;
            return true;
        }
        catch (UriFormatException) { return false; }
    }

    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, StringBuilder className, int length);
}

public sealed class BrowserSnapshot
{
    private static readonly SemaphoreSlim Workers = new(2);
    private readonly BrowserAdapter? _adapter;
    internal nint Window { get; }
    internal int ProcessId { get; }
    public string ProcessName { get; }
    public bool IsSupported => _adapter != null && BrowserCapture.IsSupported(ProcessName);

    internal BrowserSnapshot(nint window, int pid, string process, string className)
    {
        Window = window;
        ProcessId = pid;
        ProcessName = process;
        _adapter = BrowserAdapter.ForWindow(process, className);
    }

    internal bool StillActive() => Window != 0 && BrowserCapture.GetForegroundWindow() == Window &&
        BrowserCapture.GetWindowThreadProcessId(Window, out int pid) != 0 && pid == ProcessId;

    public async Task<string?> ReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_adapter == null || !StillActive() || !Workers.Wait(0)) return null;

        // A foreign UIA provider can stop responding. Bound both the caller's wait
        // and the number of in-flight workers. Never send keys from a late worker.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(1450));
        var stop = deadline.Token;
        var work = Task.Run(() =>
        {
            try
            {
                if (stop.IsCancellationRequested || !StillActive()) return null;
                var result = _adapter.Read(Window, ProcessId);
                if (stop.IsCancellationRequested || !StillActive()) return null;
                if (result.UseFallback && IsSupported)
                    return AddressBarFallback.TryRead(this, _adapter, stop);
                return result.Url;
            }
            catch (Exception ex) when (ex is COMException or Win32Exception or InvalidOperationException or
                ElementNotAvailableException or ElementNotEnabledException or ArgumentException or TimeoutException)
            {
                return null;
            }
            finally { Workers.Release(); }
        }, CancellationToken.None);
        try { return await work.WaitAsync(stop).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }
}
