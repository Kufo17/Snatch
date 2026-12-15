using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Snatch.Downloads;

public static partial class FileNaming
{
    [GeneratedRegex(@"\{(title|author|id|source|date|index)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Slots();

    [GeneratedRegex(@"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Device();

    public static string Preview(string template) =>
        Render(template, new("City lights", "Alex", "1a2b3c"), "example.com", 1, false) + ".mp4";

    internal static string Sanitize(string name, int maxLength = 160)
    {
        var result = new StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            if (result.Length + rune.Utf16SequenceLength > maxLength) break;
            // Strip directional overrides that can visually reverse the real extension.
            if (rune.Value is >= 0x202a and <= 0x202e or >= 0x2066 and <= 0x2069) continue;
            if (Rune.IsControl(rune) || rune.Value is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*')
                result.Append('_');
            else
                result.Append(rune.ToString());
        }
        string clean = result.ToString().Trim().Trim('.', ' ');
        if (clean.Length == 0) return "Snatch";
        return Device().IsMatch(clean) ? "_" + clean : clean;
    }

    internal static string Render(string template, MediaInfo info, string source, int index, bool numbered)
    {
        if (string.IsNullOrWhiteSpace(template)) template = "{title}";
        if (template.Length > 512) template = template[..512];
        var number = index.ToString("D3", CultureInfo.InvariantCulture);
        string text = Slots().Replace(template, match => match.Groups[1].Value switch
        {
            "title" => string.IsNullOrWhiteSpace(info.Title) ? source : info.Title,
            "author" => string.IsNullOrWhiteSpace(info.Author) ? source : info.Author,
            "source" => source,
            "date" => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "id" => string.IsNullOrWhiteSpace(info.Id) ? "media" : info.Id,
            "index" => number,
            _ => ""
        });

        // Keep a visible sequence even when truncating a very long title.
        var stem = Sanitize(text);
        if (numbered && (!template.Contains("{index}", StringComparison.Ordinal) || text.Length > 160))
            stem = number + " - " + stem;
        return stem;
    }

    internal static string Source(Uri uri) =>
        uri.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.IdnHost[4..] : uri.IdnHost;

    public static bool ValidFolder(string? folder)
    {
        // Local or mapped drives only. Exclude UNC/device names, streams and path traversal.
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) ||
            folder.Length < 3 || !char.IsAsciiLetter(folder[0]) || folder[1] != ':') return false;
        return folder[3..].Split('\\', '/').All(part => !part.EndsWith('.') && !part.EndsWith(' ') &&
            !Device().IsMatch(part) && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    internal static string Destination(DownloadOptions options)
    {
        var folder = options.Folder;
        if (!ValidFolder(folder))
            throw new DownloadFailure(DownloadError.Destination);

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    }

    internal static string Publish(string input, string destination, string stem)
    {
        string extension = Path.GetExtension(input).ToLowerInvariant();
        for (int n = 1; n <= 10000; n++)
        {
            var name = (n == 1 ? stem : $"{stem} ({n})") + extension;
            var path = Path.GetFullPath(Path.Combine(destination, name));
            if (!string.Equals(Path.GetDirectoryName(path), destination, StringComparison.OrdinalIgnoreCase))
                throw new DownloadFailure(DownloadError.Destination);
            try
            {
                // The workspace is inside the destination. Rename on that volume without replacement.
                File.Move(input, path, false);
                return path;
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 80 or 183) { }
        }
        throw new DownloadFailure(DownloadError.Destination);
    }
}
