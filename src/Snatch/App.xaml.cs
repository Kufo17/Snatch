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
    private readonly Dictionary<string,SoundPlayer> _sounds = [];
    private DownloadQueue _queue = null!;
    private Window? _popup;
    private MediaMenu? _preparedMenu;
    private SettingsWindow? _settings;
    private readonly Dictionary<Guid, Entry> _jobs = [];
    private sealed class Entry(string url, JobUpdate state, Anchor origin)
    {
        public readonly string Url = url;
        public readonly Anchor Origin = origin;
        public JobUpdate State = state;
        public ProgressWindow? Window;
        public bool Hidden;
        public bool Active => State.Stage is not (JobStage.Completed or JobStage.Failed);
    }
    internal Preferences Prefs { get; private set; } = new();
    internal DependencyManager Engines { get; } = new(Path.Combine(Storage.Root, "engines"));
    internal bool Updating { get; private set; }
    internal string EngineStatus { get; private set; } = "";
    internal bool EngineWarning { get; private set; }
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
            foreach (string key in new[] { "Text", "Muted", "Warning", "Accent", "Line", "Rim", "AccentRim", "Olive", "Track" })
                Resources[key] = System.Windows.SystemColors.WindowTextBrush;
            Resources["Bead"] = Resources["Input"] = Resources["Dropdown"] = System.Windows.SystemColors.WindowBrush;
            Resources["Highlight"] = Resources["Action"] = System.Windows.SystemColors.ControlBrush;
            Resources["Light"] = Resources["Shade"] = System.Windows.Media.Brushes.Transparent;
        }
        _signalListener = ThreadPool.RegisterWaitForSingleObject(_signal, (_,_) =>
            Dispatcher.BeginInvoke(() => ShowSettings("General")), null, Timeout.Infinite, false);

        _queue = new DownloadQueue(Engines);
        _queue.Changed += state => Dispatcher.BeginInvoke(() => OnUpdate(state), DispatcherPriority.Background);
        _hotkey = new Hotkey();
        _hotkey.Pressed += Capture;
        bool registered = _hotkey.Register(Prefs.Hotkey);

        using var iconSource = GetResourceStream(new Uri("pack://application:,,,/Snatch;component/Assets/Snatch.ico")).Stream;
        _icon = new Icon(iconSource, SystemInformationSize());
        _tray = new Forms.NotifyIcon { Icon = _icon, Text = "Snatch", Visible = true };
        _tray.MouseClick += (_,args) => Dispatcher.BeginInvoke(() =>
        {
            if (_closing) return;
            if (args.Button == Forms.MouseButtons.Left) ShowSettings("General");
            else if (args.Button == Forms.MouseButtons.Right)
                ShowPopup(new TrayMenu(SelectTray, _jobs.Values.Any(job => job.Hidden)), Desktop.Cursor(), true);
        });
        foreach (var name in new[] { "Select","Complete","Error","Chime" })
        {
            try
            {
                var player = new SoundPlayer(typeof(App).Assembly.GetManifestResourceStream($"Snatch.Assets.{name}.wav")!);
                player.Load();
                _sounds[name] = player;
            }
            catch (Exception ex) { Storage.Record("Sound",ex.HResult); }
        }
        bool fresh = Engines.InstalledVersions.Count < 5;
        if (!registered || _store.ReadFailed || e.Args.Contains("--settings") || (fresh && !background))
            ShowSettings("General", !registered ? "Conflict" : _store.ReadFailed ? "LoadFailed" : null);
        if (fresh) StartEngineUpdate(false);
        CheckForUpdates(manual: false);
        // Decode textures and measure the first selector after startup. No polling or browser access.
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing || _capturing || _popup != null) return;
            _preparedMenu = new MediaMenu();
            _preparedMenu.Measure(new System.Windows.Size(_preparedMenu.Width,_preparedMenu.Height));
        }, DispatcherPriority.ApplicationIdle);
    }

    private static System.Drawing.Size SystemInformationSize() => Forms.SystemInformation.SmallIconSize;

    internal void StartEngineUpdate(bool manual)
    {
        if (!Updating && !_closing) _update = UpdateEnginesAsync(manual);
    }

    private async Task UpdateEnginesAsync(bool manual)
    {
        Updating = true;
        EngineWarning = false;
        string message = manual ? "Checking" : "Setup";
        EngineStatus = T(message).TrimEnd('…') + "…";
        _settings?.RefreshStatus();
        var progress = new Progress<string>(name =>
        {
            if (!Updating) return;
            EngineStatus = $"{T(message)} · {name}";
            _settings?.RefreshStatus();
        });
        try
        {
            if (manual)
            {
                var result = await Engines.UpdateAsync(progress, _shutdown.Token);
                EngineWarning = result.Unavailable.Count != 0;
                EngineStatus = result.Updated.Count == 0 ? "" :
                    string.Format(T("ToolsUpdated"), string.Join(", ", result.Updated));
                if (EngineWarning)
                    EngineStatus = (EngineStatus + " " + string.Format(T("ToolsUnavailable"),
                        string.Join(", ", result.Unavailable))).TrimStart();
                else if (result.Updated.Count == 0) EngineStatus = T("Ready");
            }
            else
            {
                await Engines.EnsureAsync(progress, _shutdown.Token);
                EngineStatus = "";
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Storage.Record("EngineSetup", ex.HResult);
            EngineWarning = true;
            EngineStatus = T(manual ? "UpdateFailed" : "Dependency");
        }
        finally { Updating = false; _settings?.RefreshStatus(true); }
    }

    internal string? Apply(Preferences value, bool checkShortcut = false)
    {
        bool newKey = value.Hotkey != Prefs.Hotkey;
        if ((newKey || checkShortcut) && !_hotkey.Register(value.Hotkey)) return "Conflict";
        if (!_store.Save(value))
        {
            if (newKey) _hotkey.Register(Prefs.Hotkey);
            return "SaveFailed";
        }
        bool translated = Prefs.Language != value.Language;
        if (translated)
        {
            _preparedMenu?.Close();
            _preparedMenu = null;
            Localization.Strings.Use(value.Language);
            if (!Updating) EngineStatus = "";
        }
        Prefs = value;
        if (translated) foreach (var job in _jobs.Values) job.Window?.Render(job.State);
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
            void Menu(string link)
            {
                var menu = _preparedMenu ?? new MediaMenu();
                _preparedMenu = null;
                menu.Selected += kind => Start(link, kind, anchor);
                ShowPopup(menu,anchor);
            }
            if (url != null) Menu(url);
            else ShowPopup(new LinkPrompt(tab.IsSupported ? "NoUrl" : "NoBrowser", Menu), anchor);
        }
        finally { _capturing = false; }
    }

    private void ShowPopup(BirchWindow popup, Anchor anchor, bool above = false)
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
            case "Show": ShowJobs(); break;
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
        if (_settings is { IsHitTestVisible:false }) _settings.Close();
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

    private void Play(string cue)
    {
        if (!Prefs.Sound) return;
        if (!_sounds.TryGetValue(cue,out var player) && cue == "Complete") _sounds.TryGetValue("Chime",out player);
        try { player?.Play(); }
        catch (Exception ex) { Storage.Record("Sound",ex.HResult); }
    }

    private void Start(string url, MediaKind kind, Anchor anchor)
    {
        if (_closing || _installing) return;
        Guid id = _queue.Enqueue(url, kind, Prefs.Downloads);
        _jobs[id] = new Entry(url, new(id,kind,JobStage.Queued),anchor);
        Play("Select");
        RefreshJobs();
    }

    private void OnUpdate(JobUpdate state)
    {
        if (_closing || !_jobs.TryGetValue(state.Id, out var entry)) return;
        entry.State = state;
        switch (state.Stage)
        {
            case JobStage.Cancelled: RemoveJob(state.Id); return;
            case JobStage.Completed:
                Play("Complete");
                entry.Hidden = false;
                break;
            case JobStage.Failed:
                Storage.Record("Download",(int)(state.Error ?? DownloadError.Unknown));
                Play("Error");
                entry.Hidden = false;
                break;
            default:
                entry.Window?.Render(state);
                return;
        }
        entry.Window?.Render(state);
        RefreshJobs();
    }

    private void RemoveJob(Guid id)
    {
        if (!_jobs.TryGetValue(id,out var job)) return;
        if (job.State.Stage != JobStage.Cancelled && job.Active) job.Hidden = true;
        else _jobs.Remove(id);
        if (_jobs.Count > 1) job.Window?.Close();
        else job.Window?.Dismiss();
        job.Window = null;
        RefreshJobs();
    }

    private void ShowJobs()
    {
        foreach (var entry in _jobs.Values) entry.Hidden = false;
        RefreshJobs();
    }

    private static void Reveal(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "..", "explorer.exe"))
                { UseShellExecute = false, ArgumentList = { "/select,",path } })?.Dispose();
        }
        catch (Exception ex) { Storage.Record("Reveal",ex.HResult); }
    }

    private void RefreshJobs()
    {
        int count = _jobs.Values.Count(j => j.State.Stage != JobStage.Completed);
        _tray.Text = count == 0 ? "Snatch" : $"Snatch · {count}";
        foreach (var group in _jobs.Values.Where(j => !j.Hidden).GroupBy(j => j.Origin.Area))
        {
            int slot = 0;
            // Keep finished cards visible for their full time. Defer overflow until a slot is free.
            foreach (var entry in group.OrderBy(e => !e.Active ? 0 : e.State.Stage == JobStage.Queued ? 2 : 1))
            {
                var id = entry.State.Id;
                if (entry.Origin.Notification(slot++) is not { } bounds)
                {
                    entry.Window?.Hide();
                    continue;
                }
                if (entry.Window == null)
                {
                    entry.Window = new ProgressWindow(() => RemoveJob(id), () => _queue.Cancel(id), () =>
                    {
                        if (!_jobs.ContainsKey(id) || entry.State.Stage != JobStage.Failed) return;
                        RemoveJob(id);
                        Start(entry.Url,entry.State.Kind,entry.Origin);
                    }, Reveal);
                    entry.Window.Render(entry.State);
                }
                Desktop.Position(entry.Window,bounds);
                if (!entry.Window.IsVisible)
                {
                    entry.Window.Show();
                    Desktop.Position(entry.Window,bounds);
                }
            }
        }
    }

    private async void Quit()
    {
        if (_closing) return;
        if (_jobs.Values.Any(e => e.Active) && new ExitPrompt().ShowDialog() != true) return;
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
        foreach (var sound in _sounds.Values)
        {
            sound.Stream?.Dispose();
            sound.Dispose();
        }
        _shutdown.Dispose();
        if (_primary) _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
