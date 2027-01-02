using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Snatch.Localization;

internal static class Strings
{
    internal static readonly (string Code, string Name, string Culture)[] Languages =
        [("en","English","en-US"), ("uk","Українська","uk-UA"), ("es","Español","es-ES")];

    internal static int LanguageIndex(string? code) => Math.Max(0, Array.FindIndex(Languages, l => l.Code == code));
    internal static string NormalizeLanguage(string? code) => Languages[LanguageIndex(code)].Code;

    private static readonly Dictionary<string,string> English = Read("en");
    private static Dictionary<string,string> _values = English;
    internal static Dictionary<string,string> Read(string language)
    {
        using var stream = typeof(Strings).Assembly.GetManifestResourceStream($"Snatch.Localization.{language}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!;
    }
    public static void Use(string language)
    {
        var selected = Languages[LanguageIndex(language)];
        _values = selected.Code == "en" ? English : Read(selected.Code);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(selected.Culture);
    }
    public static string T(string id) => _values.GetValueOrDefault(id) ?? English.GetValueOrDefault(id) ?? id;
}
