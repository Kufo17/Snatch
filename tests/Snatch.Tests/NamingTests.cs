using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
using Snatch.Configuration;
using Snatch.Downloads;
using Snatch.UI;

namespace Snatch.Tests;

internal static class NamingTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static Task Run() => Task.Run(() =>
    {
        foreach (var input in new[] { null, " ", "plain text", "{Title}", "{title} {other}", "{{title}}",
            "{id}{", "{date}}", @"..\{title}", "{title}/x", "{title}" + new string('x',174) })
        {
            Check(FileNaming.NormalizeTemplate(input) == null, "Reject incomplete or unsafe patterns");
            Check(FileNaming.Render(input!, new("Photo", "", ""), "example.org", 1, false) == "Photo",
                "An invalid pattern must still produce a safe download name");
        }
        const string all = "{title} {author} {source} {date} {id} {index}";
        Check(FileNaming.NormalizeTemplate(all) == all, "Keep all existing fields");
        string limit = "CON." + new string('x', 169) + "{title}";
        Check(FileNaming.NormalizeTemplate(limit) == limit &&
            FileNaming.Render(limit, new("A", "", ""), "", 1, false).StartsWith("_CON.", StringComparison.Ordinal),
            "Preserve a full-length pattern and handle reserved names at render time");
        Check(FileNaming.NormalizeTemplate("  Подорож 🌊: {date} \u202e{title}  ") == "Подорож 🌊_ {date} {title}",
            "Clean Windows punctuation and directional overrides while preserving Unicode");

        var dir = Directory.CreateTempSubdirectory("snatch-naming-");
        try
        {
            var file = Path.Combine(dir.FullName, "settings.json");
            File.WriteAllText(file, """
                {"Version":3,"Sound":false,"Language":"uk","Downloads":{"Folder":"D:\\Фото","Template":"{id}-{title}"}}
                """);
            var store = new PreferenceStore(dir.FullName);
            var original = store.Load();
            Check(original.Downloads.Template == "{id}-{title}", "Read existing v3 templates");
            int writes = 0, rejected = 0;
            var frame = new DispatcherFrame();
            var edit = new TemplateAutosave(text =>
            {
                frame.Continue = false;
                if (text == null) { rejected++; return; }
                writes++;
                Check(store.Save(original with { Downloads = original.Downloads with { Template = text } }), "Autosave");
            });
            edit.Edit("{source}");
            edit.Edit("{source} {ti");
            edit.Edit(" {source} {title} ");
            Check(writes == 0, "Debounce while typing");
            Dispatcher.PushFrame(frame);
            Check(writes == 1 && rejected == 0 && store.Load().Downloads.Template == "{source} {title}",
                "Commit only the last edit after the delay");
            edit.Edit("{author} {index}");
            edit.Flush();
            edit.Flush();
            edit.Edit("{author} {ind");
            edit.Flush();
            Check(writes == 2 && rejected == 1 && new PreferenceStore(dir.FullName).Load() ==
                (original with { Downloads = original.Downloads with { Template = "{author} {index}" } }),
                "Flush once on close, ignore incomplete fields and preserve all other settings");
            File.WriteAllText(file, """{"Version":3,"Sound":false,"Downloads":{"Template":"{title} {bad}"}}""");
            Check(store.Load() is { Sound:false, Downloads.Template:"{title}" }, "Recover only the invalid preference");
        }
        finally { dir.Delete(true); }
    });
}
