using System;
using Snatch.Browser;

namespace Snatch.Tests;

public static class BrowserTests
{
    public static void Run()
    {
        foreach (string process in new[] { "chrome", "MsEdge.exe", "brave", "Opera", "opera_gx", "vivaldi", "chromium" })
            Require(BrowserCapture.IsSupported(process) && BrowserAdapter.ForProcess(process) is ChromiumAdapter, process);
        Require(BrowserAdapter.ForProcess("firefox") is FirefoxAdapter, "Firefox adapter");
        Require(BrowserAdapter.ForProcess("Zen.exe") is FirefoxAdapter, "Zen adapter");
        Require(!BrowserCapture.IsSupported("explorer"), "non-browser");
        Require(BrowserAdapter.ForWindow("chrome", "Notepad") == null, "unexpected native window");
        Require(BrowserAdapter.ForWindow("firefox", "MozillaWindowClass") is FirefoxAdapter, "Firefox window");
        Require(BrowserAdapter.ForWindow("custom", "Chrome_WidgetWin_1") is ChromiumAdapter, "native omnibox probe");
        Require(!BrowserCapture.IsSupported("custom"), "unknown process cannot use shortcut fallback");
        Require(!new BrowserSnapshot(1, 1, "custom", "Chrome_WidgetWin_1").IsSupported, "unknown Electron shell");
        foreach (var pair in new (string Input, string Output)[]
        {
            (" https://EXAMPLE.test/path?q=ok#2 ", "https://example.test/path?q=ok#2"),
            ("www.example.test/clip?q=1&v=2", "https://www.example.test/clip?q=1&v=2"),
            ("http://example.test:8080/a%20b", "http://example.test:8080/a%20b"),
            ("127.0.0.1:8100/post?id=1", "http://127.0.0.1:8100/post?id=1"),
            ("localhost:8000/demo", "http://localhost:8000/demo"),
            ("[::1]:8500/demo", "http://[::1]:8500/demo"),
            ("https://127.0.0.1:4443/", "https://127.0.0.1:4443/")
        })
            Require(BrowserCapture.TryNormalize(pair.Input, out var result) && pair.Output == result, pair.Input);
        Require(BrowserCapture.TryNormalize("приклад.укр/відео", out _), "Unicode URL");
        foreach (var invalid in new string?[] { null, "", " ", "new tab", "example", "https://", "https://bad..test",
            "https://example.test:0", "https://-bad.test/", "https://example.test:", "about:blank", "chrome://newtab/",
            "edge://settings", "file:///C:/Windows", "javascript:alert(1)", "data:text/plain,A", "ftp://example.test/file",
            "//example.test", "--exec something", "127.1", "www.example.test/%xz", "https://user:pass@example.test/path",
            "https://@example.test/", "https://example.test\\@evil.test/", "https://example.test/\ncommand",
            "https://example.test/\u202eexe", "https://example.test/" + new string('x', 8192) })
            Require(!BrowserCapture.TryNormalize(invalid, out _), $"rejected invalid input {invalid?[..Math.Min(32, invalid.Length)]}");

        Require(AddressResult.FromValue("example.test/a", false, true).Url == "https://example.test/a", "active URL");
        Require(AddressResult.FromValue("example.test/unfinished", true, true) == default, "editing URL");
        Require(AddressResult.FromValue(null, true, false) == default, "editing never invokes fallback");
        Require(AddressResult.FromValue("about:blank", false, true) == default, "empty tabs");
        Require(AddressResult.FromValue(null, false, false).UseFallback, "inaccessible value");
        Require(ClipboardBackup.MayRestore(11, 12, 12, 44, 44), "unchanged browser copy");
        Require(!ClipboardBackup.MayRestore(11, 12, 13, 44, 44), "new clipboard entry");
        Require(!ClipboardBackup.MayRestore(11, 12, 12, 44, 45), "different owner");
        Require(!ClipboardBackup.MayRestore(11, 11, 11, 44, 44), "copy did not occur");
    }

    private static void Require(bool success, string name)
    {
        if (!success) throw new InvalidOperationException("Browser check failed: " + name);
    }
}
