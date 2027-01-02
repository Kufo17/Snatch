using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using Snatch.Configuration;
using Snatch.Downloads;
using Snatch.Localization;
using Snatch.SystemIntegration;
using Snatch.UI;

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
            ("Birch naming presets and notification stacks", () => Sync(Birch)),
            ("Accessible switch persistence and rollback", SwitchAutomation),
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
            Assert(store.Save(loaded with { Language="es" }) &&
                new PreferenceStore(dir.FullName).Load() == (loaded with { Language="es" }),
                "Spanish persists without changing other preferences");
            Assert(store.Save(loaded with { Language="unknown" }) && store.Load().Language == "en",
                "Unsupported language falls back to English");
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
        foreach (var (w,h,tray) in new[] { (320,284,false),(496,112,false),(326,176,true),(482,200,false) })
        {
            var anchor = new Anchor(area.X+x,area.Y+y,area,scale);
            var box = anchor.Place(w,h,tray);
            Assert(box.X >= area.X && box.Y >= area.Y && box.X + box.Width <= area.X + area.Width
                && box.Y + box.Height <= area.Y + area.Height, "Off-screen placement");
            Assert(box.Width == Math.Min(area.Width, Math.Ceiling(w * scale)), "DPI-scaled width");
        }
    }

    private static void Birch()
    {
        var names = SettingsWindow.Templates.Select(t =>
            FileNaming.Render(t,new("Spring","Alex","42"),"example.org",1,false)).ToArray();
        Assert(names.SequenceEqual(new[] {"Spring","Alex – Spring",$"{DateTime.Today:yyyy-MM-dd} – Spring"}),
            "Preset filenames");
        foreach (var area in new[] { new Bounds(-1920,-30,1920,1040), new(50,0,1270,720), new(0,0,320,210) })
        foreach (double scale in new[] { 1,1.25,1.5,2 })
        {
            var anchor = new Anchor(0,0,area,scale);
            int bottom = area.Y + area.Height;
            int slots = 0;
            while (anchor.Notification(slots) is { } box)
            {
                Assert(box.Y >= area.Y && box.Y + box.Height <= bottom && box.X >= area.X &&
                    box.X + box.Width == area.X + area.Width, "Work area and stack overlap");
                bottom = box.Y;
                slots++;
            }
            Assert(slots >= 1 && bottom - area.Y < Math.Ceiling(112 * scale), "Defer overflow");
        }
    }

    private static Task SwitchAutomation()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                bool saved = true;
                int calls = 0;
                var box = SettingsWindow.Switch(true, value =>
                {
                    calls++;
                    if (value) return false;
                    saved = value;
                    return true;
                });
                var toggle = (IToggleProvider)new CheckBoxAutomationPeer(box);
                toggle.Toggle();
                Assert(!saved && box.IsChecked == false && calls == 1, "Automation must save once");
                toggle.Toggle();
                Assert(box.IsChecked == false && calls == 2, "Rollback must not save again");
                result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static void Resources()
    {
        var en = Strings.Read("en");
        foreach (var language in Strings.Languages)
        {
            var translated = Strings.Read(language.Code);
            Assert(en.Keys.Order().SequenceEqual(translated.Keys.Order()) &&
                translated.Values.All(s => !string.IsNullOrWhiteSpace(s)), "Missing translations for " + language.Code);
            foreach (var key in new[] { "Remaining","ToolsUpdated","ToolsUnavailable" })
                Assert(string.Format(translated[key],"sample").Contains("sample"), language.Code + " " + key);
        }
        var previous = CultureInfo.CurrentUICulture;
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es-MX");
            Assert(new Preferences().Language == "es", "Spanish Windows locale");
            Strings.Use("es");
            Assert(Strings.T("About") == "Acerca de Snatch" && Strings.T("Language") == "Idioma" &&
                CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "es", "Spanish interface");
            Strings.Use("uk");
            Assert(Strings.T("Language") == "Мова", "Switch from Spanish to Ukrainian");
            Strings.Use("unknown");
            Assert(Strings.T("Language") == "Language", "Fallback to English");
        }
        finally
        {
            Strings.Use("en");
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = culture;
        }
        foreach (var key in Enum.GetNames<JobStage>().Concat(Enum.GetNames<MediaKind>()).Concat(Enum.GetNames<DownloadError>()))
            Assert(en.ContainsKey(key),key);
        foreach (var cue in new[] { "Complete","Select","Error","Chime" })
        {
            using var sound = typeof(App).Assembly.GetManifestResourceStream($"Snatch.Assets.{cue}.wav");
            Assert(sound is { Length: >1000 and <90000 }, "Missing sound " + cue);
        }
        using var resources = typeof(App).Assembly.GetManifestResourceStream("Snatch.g.resources");
        using var reader = new System.Resources.ResourceReader(resources!);
        var names = reader.Cast<System.Collections.DictionaryEntry>().Select(pair => (string)pair.Key).ToHashSet();
        foreach (var asset in new[] { "birch","northwest","northeast","southwest","southeast",
            "bank","budstem","budleft","budright","tray","trail","snatch" })
            Assert(names.Contains($"assets/{asset}.png"),"Missing " + asset);
    }
}
