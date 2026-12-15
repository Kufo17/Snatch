using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Snatch.Browser;
using Snatch.Configuration;
using Snatch.Dependencies;
using Snatch.Downloads;
using Snatch.SystemIntegration;
using Snatch.UI;
using Forms = System.Windows.Forms;
using static Snatch.Localization.Strings;

namespace Snatch;

public partial class App : Application
{
    private const string InstanceName = @"Local\Snatch.Desktop.v1";
    private Mutex? _instance;
    private EventWaitHandle? _signal;
    private RegisteredWaitHandle? _signalListener;
    private bool _primary, _closing, _capturing;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly PreferenceStore _store = new(Storage.Root);
    private Hotkey _hotkey = null!;
    private Forms.NotifyIcon _tray = null!;
    private Icon? _icon;
    private SoundPlayer? _chime;
    private DownloadQueue _queue = null!;
    private Window? _popup;
    private SettingsWindow? _settings;
    private ProgressWindow? _hud;
    private Anchor _origin;
    private Guid _shown;
    private bool _hidden;
    private readonly Dictionary<Guid, Entry> _jobs = [];
    private sealed record Entry(string Url, JobUpdate State);
    internal Preferences Prefs { get; private set; } = new();
    internal DependencyManager Engines { get; } = new(Path.Combine(Storage.Root, "engines"));
    internal bool Updating { get; private set; }
    internal string EngineStatus { get; private set; } = "";
    private Task? _update;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = new Mutex(true, InstanceName, out _primary);
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Show");
        bool background = e.Args.Contains("--background");
        if (!_primary)
        {
            if (!background) _signal.Set();
            Shutdown();
            return;
        }
        Prefs = _store.Load();
        Localization.Strings.Use(Prefs.Language);
        if (SystemParameters.HighContrast)
        {
            foreach (string key in new[] { "Text", "Muted", "Warning", "Accent", "Line" })
                Resources[key] = System.Windows.SystemColors.WindowTextBrush;
            Resources["Input"] = Resources["Dropdown"] = System.Windows.SystemColors.WindowBrush;
            Resources["Highlight"] = Resources["Action"] = System.Windows.SystemColors.HighlightBrush;
        }
        _signalListener = ThreadPool.RegisterWaitForSingleObject(_signal, (_,_) =>
            Dispatcher.BeginInvoke(() => ShowSettings("General")), null, Timeout.Infinite, false);

        _queue = new DownloadQueue(Engines);
        _queue.Changed += state => Dispatcher.BeginInvoke(() => OnUpdate(state), DispatcherPriority.Background);
        _hotkey = new Hotkey();
        _hotkey.Pressed += Capture;
        bool registered = _hotkey.Register(Prefs.Hotkey);

        using var iconSource = GetResourceStream(new Uri("pack://application:,,,/Assets/Snatch.ico")).Stream;
        _icon = new Icon(iconSource, SystemInformationSize());
        _tray = new Forms.NotifyIcon { Icon = _icon, Text = "Snatch", Visible = true };
        _tray.MouseClick += (_,args) => Dispatcher.BeginInvoke(() =>
        {
            if (_closing) return;
            if (args.Button == Forms.MouseButtons.Left) ShowSettings("General");
            else if (args.Button == Forms.MouseButtons.Right) ShowPopup(new TrayMenu(SelectTray, _jobs.Count), Desktop.Cursor(), true);
        });
        _chime = new SoundPlayer(typeof(App).Assembly.GetManifestResourceStream("Snatch.Assets.Complete.wav")!);
        _chime.LoadAsync();
        bool fresh = Engines.InstalledVersions.Count < 5;
        if (!registered || _store.ReadFailed || e.Args.Contains("--settings") || (fresh && !background))
            ShowSettings("General", !registered ? "Conflict" : _store.ReadFailed ? "LoadFailed" : null);
        if (fresh) StartEngineUpdate(false);
        CheckForUpdates(manual: false);
    }

    private static System.Drawing.Size SystemInformationSize() => Forms.SystemInformation.SmallIconSize;

    internal void StartEngineUpdate(bool manual)
    {
        if (!Updating && !_closing) _update = UpdateEnginesAsync(manual);
    }

    private async Task UpdateEnginesAsync(bool manual)
    {
        Updating = true;
        string message = manual ? "Checking" : "Setup";
        EngineStatus = T(message) + "…";
        _settings?.RefreshStatus();
        var progress = new Progress<string>(name =>
        {
            if (!Updating) return;
            EngineStatus = $"{T(message)} · {name}";
            _settings?.RefreshStatus();
        });
        try
        {
            if (manual) await Engines.UpdateAsync(progress, _shutdown.Token);
            else await Engines.EnsureAsync(progress, _shutdown.Token);
            EngineStatus = manual ? T("Ready") : "";
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Storage.Record("EngineSetup", ex.HResult);
            EngineStatus = T(manual ? "UpdateFailed" : "Dependency");
        }
        finally { Updating = false; _settings?.RefreshStatus(true); }
    }

    internal string? Apply(Preferences value)
    {
        bool newKey = value.Hotkey != Prefs.Hotkey;
        if (newKey && !_hotkey.Register(value.Hotkey)) return "Conflict";
        if (!_store.Save(value))
        {
            if (newKey) _hotkey.Register(Prefs.Hotkey);
            return "SaveFailed";
        }
        if (Prefs.Language != value.Language)
        {
            Localization.Strings.Use(value.Language);
            if (!Updating) EngineStatus = "";
        }
        Prefs = value;
        return null;
    }

    private async void Capture()
    {
        if (_closing || _installing || _capturing || _popup?.IsActive == true || _settings?.RecordingShortcut == true) return;
        // Windows may have refused activation. An inactive popup must not block the next shortcut.
        _popup?.Close();
        _capturing = true;
        try
        {
            var tab = BrowserCapture.CaptureForeground();
            var anchor = Desktop.Cursor();
            string? url = null;
            try { url = await tab.ReadAsync(_shutdown.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Storage.Record("Browser", ex.HResult); }
            if (_closing || _installing || _popup != null || (tab.Window != 0 && !tab.StillActive())) return;
            void Menu(string link) => ShowPopup(new MediaMenu(kind => Start(link, kind, anchor)), anchor);
            if (url != null) Menu(url);
            else ShowPopup(new LinkPrompt(tab.IsSupported ? "NoUrl" : "NoBrowser", Menu), anchor);
        }
        finally { _capturing = false; }
    }

    private void ShowPopup(GlassWindow popup, Anchor anchor, bool above = false)
    {
        _popup?.Close();
        _popup = popup;
        popup.Closed += (_,_) => { if (_popup == popup) _popup = null; };
        popup.At(anchor,above);
    }

    private void SelectTray(string action)
    {
        switch (action)
        {
            case "Exit": Quit(); break;
            case "OpenFolder": OpenFolder(); break;
            case "Active": _hidden = false; RefreshJobs(); break;
            default: ShowSettings(action); break;
        }
    }

    private async void OpenFolder()
    {
        string folder = Prefs.Downloads.Folder;
        try
        {
            if (!FileNaming.ValidFolder(folder)) throw new IOException();
            await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "..", "explorer.exe"))
                    { UseShellExecute = false, ArgumentList = { Path.GetFullPath(folder) } })?.Dispose();
            });
        }
        catch (Exception ex) { Storage.Record("OpenFolder", ex.HResult); ShowSettings("Downloads","Destination"); }
    }

    private void ShowSettings(string section, string? problem = null)
    {
        if (_closing) return;
        if (_settings == null)
        {
            _settings = new SettingsWindow(this);
            _settings.Closed += (_,_) => _settings = null;
        }
        _settings.Navigate(section, problem);
        _settings.WindowState = WindowState.Normal;
        _settings.Show();
        _settings.Activate();
        Desktop.Activate(_settings);
    }

    private void Start(string url, MediaKind kind, Anchor anchor)
    {
        if (_closing || _installing) return;
        if (_jobs.Count == 0 && _hud != null) HideHud();
        if (_jobs.Count == 0 || _hidden) _origin = anchor;
        _shown = _queue.Enqueue(url, kind, Prefs.Downloads);
        _jobs[_shown] = new Entry(url, new(_shown, kind, JobStage.Queued));
        _hidden = false;
        RefreshJobs();
    }

    private void OnUpdate(JobUpdate state)
    {
        if (_closing || !_jobs.TryGetValue(state.Id, out var entry)) return;
        _jobs[state.Id] = entry with { State = state };
        switch (state.Stage)
        {
            case JobStage.Cancelled: _jobs.Remove(state.Id); break;
            case JobStage.Completed:
                _jobs.Remove(state.Id);
                if (Prefs.Sound)
                {
                    try { _chime?.Play(); }
                    catch (Exception ex) { Storage.Record("Chime",ex.HResult); }
                }
                if (_jobs.Count == 0 && _hud != null)
                {
                    _hud.Render(state,0,1);
                    _ = HideAfterSuccess(_hud);
                    _tray.Text = "Snatch";
                    return;
                }
                break;
            case JobStage.Failed:
                Storage.Record("Download", (int)(state.Error ?? DownloadError.Unknown));
                _shown = state.Id; _hidden = false;
                break;
        }
        RefreshJobs();
    }

    private async Task HideAfterSuccess(ProgressWindow window)
    {
        await Task.Delay(760);
        if (_hud == window && _jobs.Count == 0) HideHud();
    }

    private void HideHud()
    {
        _hidden = true;
        _hud?.Close(); _hud = null;
    }

    private void Dismiss()
    {
        if (_jobs.TryGetValue(_shown, out var current) && current.State.Stage == JobStage.Failed)
        {
            _jobs.Remove(_shown); RefreshJobs();
        }
        else HideHud();
    }

    private void RefreshJobs()
    {
        string caption = _jobs.Count == 0 ? "Snatch" : $"Snatch · {_jobs.Count}";
        if (_tray.Text != caption) _tray.Text = caption;
        if (_jobs.Count == 0 || _hidden) { HideHud(); return; }
        var ids = _jobs.Keys.ToArray();
        if (!_jobs.ContainsKey(_shown)) _shown = ids[0];
        bool create = _hud == null;
        _hud ??= new ProgressWindow(Dismiss, () => _queue.Cancel(_shown), () =>
        {
            if (_jobs.Remove(_shown, out var failed)) Start(failed.Url,failed.State.Kind,_origin);
        }, () =>
        {
            var keys = _jobs.Keys.ToArray();
            if (keys.Length == 0) return;
            _shown = keys[(Array.IndexOf(keys, _shown) + 1) % keys.Length];
            RefreshJobs();
        });
        _hud.Render(_jobs[_shown].State, Array.IndexOf(ids,_shown), ids.Length);
        if (create) _hud.At(_origin);
    }

    private async void Quit()
    {
        if (_closing) return;
        if (_jobs.Values.Any(e => e.State.Stage != JobStage.Failed) &&
            MessageBox.Show(T("ExitPrompt"),"Snatch",MessageBoxButton.YesNo,MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _closing = true;
        _tray.Visible = false;
        _shutdown.Cancel();
        await _queue.DisposeAsync();
        if (_update != null) await _update;
        if (_releaseTask != null) await _releaseTask;
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _closing = true;
        _shutdown.Cancel();
        _queue?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shutdown.Cancel();
        _signalListener?.Unregister(null);
        _signal?.Dispose();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _icon?.Dispose();
        _chime?.Dispose();
        _shutdown.Dispose();
        if (_primary) _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
