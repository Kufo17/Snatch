using System;
using System.Diagnostics;
using System.Linq;
using Snatch.Updates;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Snatch.Configuration;
using Snatch.Downloads;
using Snatch.SystemIntegration;
using static Snatch.Localization.Strings;

namespace Snatch.UI;

internal sealed class SettingsWindow : GlassWindow
{
    private readonly App _app;
    private Preferences P => _app.Prefs;
    private DownloadOptions D => P.Downloads;
    private readonly StackPanel _page = new();
    private readonly TextBlock _status = Label("",12.5,"Muted");
    private readonly TextBlock _message = Label("",12.5,"Warning");
    private string _section = "General";
    private bool _recording;
    internal bool RecordingShortcut => _recording;
    private Button? _update;
    private TextBlock? _releaseLabel, _badge;
    private static readonly string[] Sections = ["General","Downloads","Naming","About"];

    public SettingsWindow(App app) : base(818,404,settings:true)
    {
        _app = app;
        PreviewKeyDown += (_,e) =>
        {
            if (!_recording && e.Key == Key.Escape) { e.Handled = true; Close(); }
        };
    }

    private static Border Separator(Thickness margin) => new() { Height=1, Background=Ink("Line"), Margin=margin };

    private static void AddRight(DockPanel panel, UIElement element)
    {
        DockPanel.SetDock(element, Dock.Right);
        panel.Children.Add(element);
    }

    public void Navigate(string section, string? problem = null)
    {
        Title = "Snatch — " + T("Settings");
        _section = section; _recording = false; _update = null;
        _page.Children.Clear();
        if (_page.Parent is ScrollViewer previous) previous.Content = null;
        if (_status.Parent is Panel panel) { panel.Children.Remove(_status); panel.Children.Remove(_message); }
        _message.Text = problem == null ? "" : T(problem);
        _message.Foreground = Ink("Warning");
        var root = new DockPanel();
        Shell.Child = root;
        var header = new DockPanel { Height = 46, Background=Brushes.Transparent, Margin = new(19,0,7,0) };
        header.MouseLeftButtonDown += (_,e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        var close = IconButton("Close",T("Close"), Close); close.Width = 43; AddRight(header, close);
        var minimize = IconButton("Min",T("Min"), () => WindowState = WindowState.Minimized);
        minimize.Width = 43; AddRight(header, minimize);
        header.Children.Add(Mark(21)); header.Children.Add(Label(Title,14,"Text",true));
        var titleBar = new Border { Child = header, BorderBrush = Ink("Line"), BorderThickness = new(0,0,0,1) };
        DockPanel.SetDock(titleBar,Dock.Top);
        root.Children.Add(titleBar);

        var nav = new StackPanel { Margin = new(13,19,13,0) };
        foreach (string key in Sections)
        {
            var elem = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Glyph(key,20); icon.Margin = new(0,0,14,0);
            elem.Children.Add(icon); elem.Children.Add(Label(T(key),14.5,"Text",key == section));
            if (key == "About")
            {
                _badge = Label("●",12,"Accent");
                _badge.Margin = new(9,0,0,0);
                _badge.Visibility = HasNewRelease ? Visibility.Visible : Visibility.Collapsed;
                elem.Children.Add(_badge);
            }
            var b = ButtonFor(elem, () => Navigate(key), T(key), true);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Height = 45; b.Margin = new(0,0,0,5);
            if (key == section)
            {
                b.Background = Ink("Highlight");
                b.BorderBrush = Ink("AccentRim");
            }
            nav.Children.Add(b);
        }
        root.Children.Add(new Border { Child=nav, Width=214, Background=Ink("Sidebar"),
            BorderBrush=Ink("Line"), BorderThickness = new(0,0,1,0) });

        var main = new DockPanel { Margin = new(24,21,24,10) };
        var heading = Label(T(section),20,"Text",true);
        heading.Margin = new(0,0,0,15);
        DockPanel.SetDock(heading,Dock.Top); main.Children.Add(heading);
        var feedback = new Grid { Height=26, Children = { _status, _message } };
        DockPanel.SetDock(feedback,Dock.Bottom); main.Children.Add(feedback);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, Content=_page };
        main.Children.Add(scroll); root.Children.Add(main);
        switch (section)
        {
            case "General": General(); break;
            case "Downloads": Downloads(); break;
            case "Naming": Naming(); break;
            case "About": About(); break;
        }
        RefreshStatus();
    }

    public void RefreshStatus(bool reload = false)
    {
        if (reload && _section == "About") { Navigate("About"); return; }
        if (_update != null) _update.IsEnabled = !_app.Updating;
        _status.Text = _message.Text.Length == 0 ? _app.EngineStatus : "";
        _status.ToolTip = _status.Text;
        _message.ToolTip = _message.Text;
    }

    internal void Notify(string? key, bool problem = true)
    {
        _message.Text = key == null ? "" : T(key);
        _message.Foreground = Ink(problem ? "Warning" : "Accent");
        RefreshStatus();
    }

    private bool Save(Preferences value)
    {
        string? error = _app.Apply(value);
        Notify(error);
        return error == null;
    }

    private static StackPanel Column() => new() { Margin=new(16,0,16,0) };

    private void Group(StackPanel rows) => _page.Children.Add(new Border
    {
        CornerRadius = new(16), Background = Ink("Panel"), BorderBrush=Ink("Rim"),
        BorderThickness = new(1), Child=rows
    });

    private static void Row(StackPanel rows, string name, FrameworkElement control, double height = 58)
    {
        if (rows.Children.Count > 0) rows.Children.Add(Separator(new(0)));
        var row = new DockPanel { Height = height };
        AutomationProperties.SetName(control,T(name));
        control.VerticalAlignment = VerticalAlignment.Center;
        AddRight(row, control);
        row.Children.Add(Label(T(name),14.5));
        rows.Children.Add(row);
    }

    private static CheckBox Switch(bool initial, Func<bool,bool> apply)
    {
        var check = new CheckBox { IsChecked = initial };
        check.Click += (_,_) =>
        {
            bool value = check.IsChecked == true;
            if (!apply(value)) check.IsChecked = !value;
        };
        return check;
    }

    private static ComboBox Choice(string[] labels, int index, int width, Action<int>? changed = null)
    {
        var combo = new ComboBox { ItemsSource = labels, SelectedIndex = index, Width = width };
        if (changed != null) combo.SelectionChanged += (_,_) => changed(combo.SelectedIndex);
        return combo;
    }

    private void General()
    {
        var rows = Column();
        Row(rows,"Auto",Switch(Startup.Enabled, on =>
        {
            bool applied = Startup.Set(on);
            Notify(applied ? null : "AutoFailed");
            return applied;
        }));
        var key = new Button { Content = P.Hotkey.ToString(), FontWeight=FontWeights.SemiBold, MinWidth=138 };
        void Stop()
        {
            _recording = false; key.Content = P.Hotkey.ToString();
        }
        key.Click += (_,_) =>
        {
            if (_recording) { Stop(); Notify(null); return; }
            key.Focus(); _recording = true; key.Content = T("Listen"); Notify("KeyHelp",false);
        };
        key.LostKeyboardFocus += (_,_) => { if (_recording) { Stop(); Notify(null); } };
        key.PreviewKeyDown += (_,e) =>
        {
            if (!_recording) return;
            e.Handled = true;
            var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            if (pressed == Key.Escape) { Stop(); Notify(null); return; }
            var shortcut = new Shortcut(Keyboard.Modifiers,pressed);
            if (!shortcut.Valid) return;
            Save(P with { Hotkey = shortcut, HotkeyCustomized = shortcut != Shortcut.Default });
            Stop();
        };
        Row(rows,"Shortcut",key);
        Row(rows,"Sound",Switch(P.Sound, on => Save(P with { Sound=on })));
        Row(rows,"Language", Choice(["English","Українська"], P.Language == "uk" ? 1 : 0,155,i =>
        {
            if (Save(P with { Language = i == 1 ? "uk" : "en" })) Navigate("General");
            else Navigate("General","SaveFailed");
        }));
        Group(rows);
    }

    private string? PickFolder(string location)
    {
        var chooser = new OpenFolderDialog { Title=T("Folder"), Multiselect=false, InitialDirectory=location };
        if (chooser.ShowDialog(this) != true) return null;
        if (FileNaming.ValidFolder(chooser.FolderName)) return chooser.FolderName;
        Notify("Destination");
        return null;
    }

    private void Downloads()
    {
        var rows = Column();
        var folder = new DockPanel { Height=76 };
        AddRight(folder,ButtonFor(T("Browse"), () =>
        {
            if (PickFolder(D.Folder) is { } path && Save(P with { Downloads = D with { Folder = path } }))
                Navigate("Downloads");
        }));
        var path = Label(D.Folder,13,"Muted"); path.Margin = new(0,4,10,0); path.ToolTip=D.Folder;
        folder.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center,
            Children = { Label(T("Folder"),14.5), path } });
        rows.Children.Add(folder);
        Group(rows);
        var formats = Label(T("AutomaticFormats"),14.5,"Text",true);
        formats.Margin = new(2,19,0,8);
        _page.Children.Add(formats);
        foreach (var (kind,format) in new[] { ("Video","MP4  ·  H.264 + AAC"), ("Audio",T("FormatAudio")), ("Image",T("FormatImage")) })
        {
            var row = new DockPanel { Height=36, Margin=new(3,0,3,0) };
            var icon = Glyph(kind,18);
            icon.Margin = new(0,0,12,0);
            row.Children.Add(icon);
            AddRight(row,Label(format,13.5,"Muted"));
            row.Children.Add(Label(T(kind),14));
            _page.Children.Add(row);
        }
    }

    private void Naming()
    {
        string[] fields = ["{title}","{author}","{source}","{date}","{id}","{index}"];
        var editor = new TextBox { Text = D.Template, MaxLength = 180, Margin = new(0,7,0,10) };
        editor.CaretIndex = editor.Text.Length;
        AutomationProperties.SetName(editor,T("Template"));
        _page.Children.Add(Label(T("Template")));
        _page.Children.Add(editor);
        var buttons = new WrapPanel();
        foreach (var field in fields)
        {
            var insert = ButtonFor(field, () =>
            {
                if (editor.Text.Length + field.Length - editor.SelectionLength > editor.MaxLength) return;
                int pos = editor.SelectionStart; editor.SelectedText = field;
                editor.Select(pos + field.Length,0); editor.Focus();
            });
            insert.Padding = new(9,5,9,5); insert.Margin = new(0,0,6,0); insert.FontSize = 13;
            buttons.Children.Add(insert);
        }
        _page.Children.Add(buttons);
        _page.Children.Add(Separator(new(0,19,0,15)));
        var result = Label(FileNaming.Preview(editor.Text),14);
        result.Margin = new(0,4,12,0);
        editor.TextChanged += (_,_) => { result.Text = FileNaming.Preview(editor.Text); Notify(null); };
        var preview = new DockPanel();
        var apply = ButtonFor(T("Apply"), () =>
        {
            string text = editor.Text.Trim();
            string rest = fields.Aggregate(text, (s,k) => s.Replace(k,""));
            if (rest == text || rest.IndexOfAny(['{','}','/','\\']) >= 0) { Notify("BadTemplate"); return; }
            if (Save(P with { Downloads = D with { Template = text } })) Notify("Saved",false);
        });
        apply.Background = Ink("Action"); apply.BorderBrush = Ink("AccentRim"); apply.MinWidth=101;
        AddRight(preview,apply);
        preview.Children.Add(new StackPanel { Children = { Label(T("Preview"),13,"Muted"), result } });
        _page.Children.Add(preview);
    }

    private bool HasNewRelease => _app.Release.Version != "" && _app.Release.Status != UpdateStatus.Current;

    internal void RefreshRelease()
    {
        if (_section == "About") Navigate("About");
        else if (_badge != null) _badge.Visibility = HasNewRelease ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void RefreshReleaseProgress()
    {
        if (_section == "About" && _releaseLabel != null && _app.ReleaseProgress is int percent)
            _releaseLabel.Text = $"{T("Downloading")}  {percent}%";
    }

    private void About()
    {
        var top = new DockPanel { Height = 51, Margin = new(1,0,0,14) };
        top.Children.Add(Mark(45));
        var git = ButtonFor("GitHub ↗", () =>
        {
            try { Process.Start(new ProcessStartInfo(AppUpdater.RepositoryUrl) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { Storage.Record("Link",ex.HResult); Notify("Network"); }
        });
        git.ToolTip = AppUpdater.RepositoryUrl;
        AddRight(top,git);
        top.Children.Add(new StackPanel { VerticalAlignment=VerticalAlignment.Center, Children =
            { Label("Snatch  " + AppUpdater.CurrentVersion,16,"Text",true), Label(T("OpenSource"),13,"Muted") } });
        _page.Children.Add(top);
        var rows = Column();
        var release = _app.Release;
        var software = new DockPanel { MinHeight=68, Margin=new(0,7,0,7) };
        var buttonStack = new StackPanel { VerticalAlignment=VerticalAlignment.Center, Margin=new(12,0,0,0) };
        var check = ButtonFor(T("CheckApp"), () => { Notify(null); _app.CheckForUpdates(manual:true); });
        check.IsEnabled = _app.ReleaseAction == null;
        if (HasNewRelease)
        {
            bool ready = release.Status == UpdateStatus.Ready;
            var next = ButtonFor(T(ready ? "InstallApp" : "DownloadApp"), ready ? _app.InstallUpdate : _app.DownloadUpdate);
            next.Background = Ink("Action"); next.BorderBrush = Ink("AccentRim");
            next.IsEnabled = _app.ReleaseAction == null;
            buttonStack.Children.Add(next);
            check.Margin = new(0,5,0,0);
        }
        else { check.Background = Ink("Action"); check.BorderBrush = Ink("AccentRim"); }
        buttonStack.Children.Add(check);
        AddRight(software,buttonStack);
        bool failure = _app.ReleaseAction == null && release.Status is not
            (UpdateStatus.Ready or UpdateStatus.Available or UpdateStatus.Current or UpdateStatus.Idle);
        _releaseLabel = Label(T(_app.ReleaseAction ?? ("App" + release.Status)),13,failure ? "Warning" : "Muted");
        _releaseLabel.TextWrapping = TextWrapping.Wrap; _releaseLabel.Margin = new(0,3,0,0);
        RefreshReleaseProgress();
        software.Children.Add(new StackPanel { VerticalAlignment=VerticalAlignment.Center, Children = {
            Label(T("Software") + (HasNewRelease ? "  ·  v" + release.Version : ""),14.5,"Text",true), _releaseLabel
        }});
        rows.Children.Add(software);
        if (HasNewRelease && release.Notes.Length > 0)
        {
            rows.Children.Add(Label(T("ReleaseNotes"),13,"Accent",true));
            var notes = Label(release.Notes,13);
            notes.TextWrapping = TextWrapping.Wrap;
            notes.Margin = new(0,7,0,16);
            rows.Children.Add(notes);
        }
        rows.Children.Add(Separator(new(0)));
        var tools = new DockPanel { MinHeight=79, Margin=new(0,6,0,6) };
        _update = ButtonFor(T("Update"), () => { Notify(null); _app.StartEngineUpdate(true); });
        _update.Margin = new(12,0,0,0);
        AddRight(tools,_update);
        var versions = _app.Engines.InstalledVersions;
        var info = Label(versions.Count == 0 ? T("NotInstalled") :
            string.Join("   ·   ",versions.Select(kv => kv.Key + "\u00a0" + kv.Value)),12.5,"Muted");
        info.TextWrapping = TextWrapping.Wrap; info.LineHeight=19; info.Margin=new(0,3,0,0);
        tools.Children.Add(new StackPanel { VerticalAlignment=VerticalAlignment.Center, Children = {
            Label(T("Engines"),14.5,"Text",true), info
        }});
        rows.Children.Add(tools);
        Group(rows);
    }
}
