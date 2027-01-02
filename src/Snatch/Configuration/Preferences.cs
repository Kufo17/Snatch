using System;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;
using Snatch.Downloads;
using Snatch.Localization;
using Snatch.SystemIntegration;

namespace Snatch.Configuration;

public sealed record Preferences
{
    public const int Schema = 3;
    public int Version { get; init; } = Schema;
    public string Language { get; init; } = Strings.NormalizeLanguage(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    public bool Sound { get; init; } = true;
    public Shortcut Hotkey { get; init; } = Shortcut.Default;
    public bool HotkeyCustomized { get; init; }
    public DownloadOptions Downloads { get; init; } = new();
}

internal static class Storage
{
    public static readonly string Root = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"))
        ? Path.Combine(AppContext.BaseDirectory, "Data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Snatch");

    // Only fixed event names and integer error codes. Never log external text, URLs or local paths.
    private static readonly object Gate = new();
    public static void Record(string category, int code = 0)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Root);
                var file = new FileInfo(Path.Combine(Root, "events.log"));
                if (file.Exists && file.Length > 32768) file.MoveTo(Path.Combine(Root,"events.previous.log"), true);
                File.AppendAllText(Path.Combine(Root, "events.log"), $"{DateTime.UtcNow:u} {category} {code}\r\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
        }
    }
}

internal sealed class PreferenceStore(string root)
{
    private readonly string _path = Path.Combine(root, "settings.json");
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private bool _newerVersion;
    public bool ReadFailed { get; private set; }

    public Preferences Load()
    {
        try
        {
            if (!File.Exists(_path)) return new();
            if (new FileInfo(_path).Length > 524288) throw new InvalidDataException();
            string contents = File.ReadAllText(_path);
            using var json = JsonDocument.Parse(contents);
            var p = JsonSerializer.Deserialize<Preferences>(contents, Format) ?? throw new InvalidDataException();
            if (p.Version > Preferences.Schema) { _newerVersion = true; throw new InvalidDataException(); }
            DownloadOptions d = p.Downloads ?? new();
            // v1 kept the default folder at the top level.
            if (p.Version == 1 && json.RootElement.TryGetProperty("DownloadFolder", out var folder))
                d = d with { Folder = folder.GetString() ?? d.Folder };
            // The first two schemas had no explicit marker for customized keys.
            bool migrate = p.Version < Preferences.Schema;
            bool hasSavedKey = json.RootElement.TryGetProperty("Hotkey", out _) ||
                json.RootElement.TryGetProperty("hotkey", out _);
            bool customized = p.Hotkey.Valid && (migrate
                ? hasSavedKey && p.Hotkey != new Shortcut(System.Windows.Input.ModifierKeys.Control |
                    System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.D)
                : p.HotkeyCustomized || p.Hotkey != Shortcut.Default);
            var clean = p with
            {
                Version = Preferences.Schema, Language = Strings.NormalizeLanguage(p.Language),
                Hotkey = customized ? p.Hotkey : Shortcut.Default, HotkeyCustomized = customized,
                Downloads = d with
                {
                    Folder = ValidFolder(d.Folder) ? d.Folder : new DownloadOptions().Folder,
                    Template = FileNaming.NormalizeTemplate(d.Template) ?? "{title}"
                }
            };
            if (migrate && !Save(clean) && root == Storage.Root) Storage.Record("MigrationDeferred");
            return clean;
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReadFailed = true;
            if (root == Storage.Root) Storage.Record("ConfigRead", e.HResult);
            return new();
        }
    }

    public static bool ValidFolder(string? path) => FileNaming.ValidFolder(path);

    public bool Save(Preferences settings)
    {
        if (_newerVersion) return false;
        var tmp = _path + ".new";
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Format));
            if (ReadFailed && File.Exists(_path)) File.Copy(_path, _path + ".bak", true);
            File.Move(tmp, _path, true);
            ReadFailed = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            if (root == Storage.Root) Storage.Record("ConfigWrite", e.HResult);
            return false;
        }
    }
}

internal static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string Command => $"\"{Environment.ProcessPath}\" --background";
    public static bool Enabled
    {
        get
        {
            try { return string.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\" + Key, "Snatch", null) as string,
                    Command, StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) when (e is SecurityException or IOException or UnauthorizedAccessException) { return false; }
        }
    }
    public static bool Set(bool enabled)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(Key);
            if (enabled) run.SetValue("Snatch", Command);
            else if (Enabled) run.DeleteValue("Snatch", false);
            return enabled == Enabled;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        { Storage.Record("Startup", e.HResult); return false; }
    }
}
