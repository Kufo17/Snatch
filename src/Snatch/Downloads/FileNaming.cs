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

    internal const int TemplateLimit = 180;

    internal static string? NormalizeTemplate(string? template)
    {
        template = template?.Trim();
        if (template is not { Length: > 0 and <= TemplateLimit }) return null;
        var literals = Slots().Replace(template, "");
        // Require a known field, reject unmatched braces and never interpret a template as a path.
        if (literals == template || literals.IndexOfAny(['{', '}', '/', '\\']) >= 0) return null;
        // Apply device-name rules only after expansion, so a literal prefix cannot grow beyond the limit.
        return CleanCharacters(template, TemplateLimit).Trim();
    }

    private static string CleanCharacters(string name, int maxLength)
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
        return result.ToString();
    }

    internal static string Sanitize(string name, int maxLength = 160)
    {
        string clean = CleanCharacters(name, maxLength).Trim().Trim('.', ' ');
        if (clean.Length == 0) return "Snatch";
        return Device().IsMatch(clean) ? "_" + clean : clean;
    }

    internal static string Render(string template, MediaInfo info, string source, int index, bool numbered)
    {
        template = NormalizeTemplate(template) ?? "{title}";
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
