using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Snatch.Configuration;
using Snatch.Downloads;
using Snatch.Localization;
using Snatch.SystemIntegration;

namespace Snatch.Tests;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["--profile", var engines]) return await PipelineBenchmarks.Run(engines);
        (string Label, Func<Task> Run)[] cases = [
            ("Browser adapters, URL validation and UIA selection", () => Sync(BrowserTests.Run)),
            ("Version and integrity checks, failed updates", () => Sync(DependencyTests.Run)),
            ("Providers, output, queue, retries, cancellation and file naming", DownloadTests.Run),
            ("Video metadata and thumbnail selection", () => Sync(CoverMetadataTests.Run)),
            ("Image routing, cover downloads and fallback", CoverDownloadTests.Run),
            ("Filename validation, autosave and compatibility", NamingTests.Run),
            ("Automatic format selection and media verification", FormatTests.Run),
            ("Encoder capabilities, caching and CPU budgets", EncoderTests.Run),
            ("Stream copying, hardware fallback, conversion progress and timing", ProcessingTests.Run),
            ("Stable application releases and installer integrity", UpdateTests.Run),
            ("Versioned configuration, recovery and shortcuts", () => Sync(Settings)),
            ("Work areas at mixed DPI and negative screen origins", () => Sync(Placement)),
            ("Localization and sound resources", () => Sync(Resources))
        ];
        int failed = 0;
        foreach (var test in cases)
        {
            try
            {
                var watch = Stopwatch.StartNew();
                await test.Run().WaitAsync(TimeSpan.FromSeconds(60));
                Console.WriteLine($"PASS  {test.Label}  ({watch.ElapsedMilliseconds} ms)");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"FAIL  {test.Label}\n{ex}");
                failed++;
            }
        }
        Console.WriteLine($"{cases.Length - failed}/{cases.Length} suites passed");
        return failed == 0 ? 0 : 1;
    }

    private static Task Sync(Action action) { action(); return Task.CompletedTask; }
    private static void Assert(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    private static void Settings()
    {
        var dir = Directory.CreateTempSubdirectory("snatch-tests-");
        try
        {
            string path = Path.Combine(dir.FullName,"settings.json");
            var store = new PreferenceStore(dir.FullName);
            Assert(store.Load().Hotkey == Shortcut.Default, "Default hotkey");
            Assert(!new Shortcut(ModifierKeys.Shift,Key.D).Valid, "Plain typing conflict");
            Assert(!new Shortcut(ModifierKeys.Control,Key.F12).Valid, "Debugger shortcut");
            File.WriteAllText(path, """{"Version":1,"DownloadFolder":"D:\\Відео","Downloads":{"Concurrency":99,"Retries":-3}}""");
            var p = store.Load();
            Assert(p.Version == 3 && p.Downloads.Folder == @"D:\Відео" && !p.HotkeyCustomized, "Old folder migrates");
            Assert(p.Hotkey.ToString() == "Ctrl + Alt + Shift + D", "New default");
            File.WriteAllText(path, """{"Version":2,"Hotkey":{"Modifiers":6,"Key":47},"Downloads":{"Folder":"D:\\Photos","Concurrency":5,"Retries":3,"Rules":[{"Folder":"D:\\Other"}]}}""");
            var legacy = store.Load();
            Assert(legacy.Hotkey == Shortcut.Default && legacy.Downloads.Folder == @"D:\Photos", "Replace old default, keep folder");
            string migrated = File.ReadAllText(path);
            Assert(!migrated.Contains("Rules") && !migrated.Contains("Concurrency") && !migrated.Contains("Retries"), "Discard retired settings");
            File.WriteAllText(path, """{"Version":2,"Hotkey":{"Modifiers":1,"Key":47},"Downloads":{"Folder":"D:\\Clips","Template":"{author} {title}"}}""");
            var custom = store.Load();
            Assert(custom.Hotkey == new Shortcut(ModifierKeys.Alt,Key.D) && custom.HotkeyCustomized &&
                custom.Downloads.Template == "{author} {title}" && custom.Downloads.Folder == @"D:\Clips", "Customized key survives migration");
            var key = new Shortcut(ModifierKeys.Control | ModifierKeys.Alt,Key.F6);
            Assert(store.Save(p with { Sound=false, Language="uk", Hotkey=key, HotkeyCustomized=true }), "Save");
            var loaded = new PreferenceStore(dir.FullName).Load();
            Assert(loaded is { Sound:false, Language:"uk", HotkeyCustomized:true } && loaded.Hotkey == key,
                "Round trip");
            var oldKey = new Shortcut(ModifierKeys.Control | ModifierKeys.Shift,Key.D);
            Assert(store.Save(loaded with {Hotkey=oldKey}) && store.Load().Hotkey == oldKey, "Choosing old chord explicitly works");
            File.WriteAllText(path, "{");
            Assert(store.Load().Hotkey == Shortcut.Default && store.ReadFailed, "Corruption");
            Assert(store.Save(p) && File.ReadAllText(path + ".bak") == "{", "Keep unreadable file");
            const string newer = """{"Version":99}""";
            File.WriteAllText(path, newer);
            store.Load();
            Assert(!store.Save(p) && File.ReadAllText(path) == newer, "Never overwrite newer preferences");
        }
        finally { dir.Delete(true); }
    }

    private static void Placement()
    {
        foreach (var area in new[] { new Bounds(-1920,-420,1920,1040), new(40,0,2520,1440),
            new(0,-1080,1280,1024), new(0,0,360,238) })
        foreach (double scale in new[] { 1,1.25,1.5,1.75,2,2.5 })
        foreach (int x in new[] { 0,area.Width/2,area.Width-1 })
        foreach (int y in new[] { 0,area.Height/2,area.Height-1,area.Height+35 })
        foreach (var (w,h,tray) in new[] { (292,228,false),(384,82,false),(319,299,true),(422,156,false) })
        {
            var anchor = new Anchor(area.X+x,area.Y+y,area,scale);
            var box = anchor.Place(w,h,tray);
            Assert(box.X >= area.X && box.Y >= area.Y && box.X + box.Width <= area.X + area.Width
                && box.Y + box.Height <= area.Y + area.Height, "Off-screen placement");
            Assert(box.Width == Math.Min(area.Width, Math.Ceiling(w * scale)), "DPI-scaled width");
        }
    }

    private static void Resources()
    {
        var en = Strings.Read("en");
        var uk = Strings.Read("uk");
        Assert(en.Keys.Order().SequenceEqual(uk.Keys.Order()) && uk.Values.All(s => s.Length > 0), "Missing translations");
        foreach (var key in Enum.GetNames<JobStage>().Concat(Enum.GetNames<MediaKind>()).Concat(Enum.GetNames<DownloadError>()))
            Assert(en.ContainsKey(key),key);
        using var sound = typeof(App).Assembly.GetManifestResourceStream("Snatch.Assets.Complete.wav");
        Assert(sound is {Length: >1000 and <90000}, "Missing completion sound");
    }
}
