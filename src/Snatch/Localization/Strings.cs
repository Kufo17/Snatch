using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Snatch.Localization;

internal static class Strings
{
    private static readonly Dictionary<string,string> English = Read("en");
    private static Dictionary<string,string> _values = English;
    internal static Dictionary<string,string> Read(string language)
    {
        using var stream = typeof(Strings).Assembly.GetManifestResourceStream($"Snatch.Localization.{language}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!;
    }
    public static void Use(string language)
    {
        _values = language == "uk" ? Read("uk") : English;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language == "uk" ? "uk-UA" : "en-US");
    }
    public static string T(string id) => _values.GetValueOrDefault(id) ?? English.GetValueOrDefault(id) ?? id;
}
