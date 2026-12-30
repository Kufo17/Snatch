using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using Snatch.Updates;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Snatch.Configuration;
using Snatch.Downloads;
using Snatch.SystemIntegration;
using static Snatch.Localization.Strings;

namespace Snatch.UI;

internal sealed class SettingsWindow : BirchWindow
{
    private readonly App _app;
    private readonly TemplateAutosave _template;
    private Preferences P => _app.Prefs;
    private DownloadOptions D => P.Downloads;
    private StackPanel _page = null!;
    private TextBlock _status = null!, _message = null!;
    private string _section = "General";
    private bool _recording;
    internal bool RecordingShortcut => _recording;
    private Button? _update;
    private TextBlock? _releaseLabel, _badge;
    private Border? _editor;
    private ComboBox? _preset;
    private TextBox? _templateBox;
    private bool _editing;
    private const double NormalHeight = 400 + MarginSize*2, EditorHeight = 144;
    internal static readonly string[] Templates = ["{title}", "{author} – {title}", "{date} – {title}"];

    public SettingsWindow(App app) : base(540,400,settings:true)
    {
        _app = app;
        _template = new(text =>
        {
            if (text == null) Notify("BadTemplate");
            else if (text != D.Template) Save(P with { Downloads = D with { Template = text } });
        });
        Plant("NorthWest",148,119,1,3);
        Plant("SouthEast",107,73,13,12,true,true);
        var work = Desktop.Cursor();
        MaxHeight = work.Area.Height / work.Scale;
        DpiChanged += (_,_) => Dispatcher.BeginInvoke(() => Desktop.Fit(this,Width,Height));
        Deactivated += (_,_) => _template.Flush();
        Closing += (_,_) => _template.Flush();
        PreviewKeyDown += (_,e) =>
        {
            if (_recording || e.Key != Key.Escape || _preset?.IsDropDownOpen == true ||
                e.OriginalSource is ComboBox { IsDropDownOpen:true }) return;
            e.Handled = true;
            if (_editing) Expand(false);
            else if (_section == "About") Navigate("General");
            else Dismiss();
        };
    }

    private static void AddRight(DockPanel panel, UIElement element)
    {
        DockPanel.SetDock(element, Dock.Right);
        panel.Children.Add(element);
    }

    public void Navigate(string section, string? problem = null)
    {
        _template.Flush();
        _section = section == "About" ? section : "General";
        bool about = _section == "About";
        Title = "Snatch — " + T(about ? "About" : "Settings");
        _editing = _recording = false;
        _update = null;
        _editor = null;
        _preset = null;
        _templateBox = null;
        BeginAnimation(HeightProperty,null);
        Height = NormalHeight;
        Width = (P.Language == "uk" ? 584 : 540) + MarginSize*2;
        if (IsVisible) Desktop.Fit(this,Width,Height);
        var root = new DockPanel { Margin = new(19,0,19,0) };
        Shell.Child = root;
        var header = new DockPanel { Height = 59, Background = Brushes.Transparent, Margin = new(9,0,-7,0) };
        header.MouseLeftButtonDown += (_,e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        var close = IconButton("Close",T("Close"), Dismiss);
        AddRight(header, close);
        var more = IconButton("More",T("More"), null);
        more.Click += (_,_) => ShowMore(more);
        var end = new Grid { Children = { more } };
        _badge = Label("●",10,"Accent");
        _badge.HorizontalAlignment = HorizontalAlignment.Right;
        _badge.VerticalAlignment = VerticalAlignment.Top;
        _badge.Margin = new(0,10,0,0);
        _badge.IsHitTestVisible = false;
        _badge.Visibility = HasNewRelease ? Visibility.Visible : Visibility.Collapsed;
        end.Children.Add(_badge);
        AddRight(header, end);
        if (about)
            header.Children.Add(IconButton("Back",T("Settings"),() => Navigate("General")));
        else
        {
            var mark = Glyph("Downloads",26);
            mark.Margin = new(6,1,0,0);
            header.Children.Add(mark);
        }
        var title = Label(about ? T("About") : "Snatch",22,strong:true);
        title.Margin = new(8,0,0,0);
        header.Children.Add(title);
        var top = new Border { Child = header, BorderBrush=Ink("Line"), BorderThickness = new(0,0,0,1) };
        DockPanel.SetDock(top,Dock.Top);
        root.Children.Add(top);
        _status = Label("",12.5,"Muted");
        _status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(_status, System.Windows.Automation.AutomationLiveSetting.Polite);
        _message = Label("",12.5,"Warning");
        _message.TextWrapping = TextWrapping.Wrap;
        var feedback = new Grid { MinHeight=21, Margin=new(14,0,47,4), Children={ _status,_message } };
        DockPanel.SetDock(feedback,Dock.Bottom);
        root.Children.Add(feedback);
        _page = new StackPanel { Margin = about ? new(15,16,15,0) : new(7,7,7,0) };
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Focusable=false,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, Content=_page });
        if (about) About();
        else General();
        Notify(problem);
    }

    private void OpenGitHub()
    {
        try { Process.Start(new ProcessStartInfo(AppUpdater.RepositoryUrl) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Storage.Record("Link",ex.HResult); Notify("Network"); }
    }

    private void ShowMore(Button button)
    {
        var menu = new ContextMenu { PlacementTarget=button, Placement=PlacementMode.Bottom };
        void Item(string name, Action action)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_,_) => action();
            menu.Items.Add(item);
        }
        Item(T("About"),() => Navigate("About"));
        Item(T("CheckApp"),() => { Navigate("About"); _app.CheckForUpdates(true); });
        Item(T("Update"),() => { Navigate("About"); _app.StartEngineUpdate(true); });
        Item("GitHub",OpenGitHub);
        if (_app.HasJobs) Item(T("Show"),_app.ShowJobs);
        menu.IsOpen = true;
    }

    public void RefreshStatus(bool reload = false)
    {
        if (reload && _section == "About") { Navigate("About"); return; }
        if (_update != null)
        {
            _update.IsEnabled = !_app.Updating;
            _update.Content = T(_app.Updating ? "ToolsUpdating" : "Update");
        }
        _status.Text = _message.Text.Length == 0 ? _app.EngineStatus : "";
        _status.Foreground = Ink(_app.EngineWarning ? "Warning" : _app.Updating ? "Muted" : "Accent");
        _status.ToolTip = _status.Text;
        _message.ToolTip = _message.Text;
    }

    internal void Notify(string? key, bool problem = true)
    {
        _message.Text = key == null ? "" : T(key);
        _message.Foreground = Ink(problem ? "Warning" : "Accent");
        RefreshStatus();
    }

    private bool Save(Preferences value, bool checkShortcut = false)
    {
        string? error = _app.Apply(value,checkShortcut);
        Notify(error);
        return error == null;
    }

    private void Row(string name, FrameworkElement control, double height = 50)
    {
        if (_page.Children.Count > 0) _page.Children.Add(Separator(new(0)));
        var row = new DockPanel { Height = height, Margin = new(10,0,6,0) };
        AutomationProperties.SetName(control,T(name));
        control.VerticalAlignment = VerticalAlignment.Center;
        AddRight(row,control);
        row.Children.Add(Label(T(name),18));
        _page.Children.Add(row);
    }

    internal static CheckBox Switch(bool initial, Func<bool,bool> apply)
    {
        var check = new CheckBox { IsChecked = initial };
        // UI Automation's Toggle pattern can change IsChecked without raising Click.
        bool restoring = false;
        void Changed(object sender, RoutedEventArgs e)
        {
            if (restoring) return;
            bool value = check.IsChecked == true;
            if (apply(value)) return;
            restoring = true;
            try { check.IsChecked = !value; }
            finally { restoring = false; }
        }
        check.Checked += Changed;
        check.Unchecked += Changed;
        return check;
    }

    private static ComboBox Choice(string[] labels, int index, int width, Action<int>? changed = null)
    {
        var combo = new ComboBox { ItemsSource = labels, SelectedIndex = index, Width = width };
        if (changed != null) combo.SelectionChanged += (_,_) => changed(combo.SelectedIndex);
        return combo;
    }

    private static StackPanel Keycaps(Shortcut shortcut)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var key in shortcut.ToString().Split(" + "))
        {
            if (stack.Children.Count != 0)
            {
                var plus = Label("+",18);
                plus.TextAlignment = TextAlignment.Center;
                plus.Width = 25;
                stack.Children.Add(plus);
            }
            stack.Children.Add(Cap(key,key switch { "Shift" => 58, "Ctrl" => 54, "Alt" => 49, _ => key.Length>1 ? 43 : 37 }));
        }
        return stack;
    }

    private void General()
    {
        var key = new Button { Content=Keycaps(P.Hotkey), Padding=new(0), MinWidth=276,
            Height=34, HorizontalContentAlignment=HorizontalAlignment.Right };
        ClearButton(key);
        AutomationProperties.SetHelpText(key,P.Hotkey.ToString());
        void Stop()
        {
            _recording = false; key.Content = Keycaps(P.Hotkey);
            AutomationProperties.SetHelpText(key,P.Hotkey.ToString());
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
            Save(P with { Hotkey = shortcut, HotkeyCustomized = shortcut != Shortcut.Default },checkShortcut:true);
            Stop();
        };

        Row("Shortcut",key,52);
        var folder = new DockPanel { Width = 277 };
        var browse = ButtonFor(Glyph("More",18), () =>
        {
            if (PickFolder(D.Folder) is { } path && Save(P with { Downloads = D with { Folder = path } }))
                Navigate("General");
        }, T("Browse"));
        browse.Padding = new(0);
        browse.Width = 36;
        browse.Height = 31;
        browse.Margin = new(9,0,0,0);
        browse.ToolTip = T("Browse");
        AddRight(folder,browse);
        var icon = Glyph("OpenFolder",23);
        icon.Margin = new(12,0,11,0);
        var dir = Label(new DirectoryInfo(D.Folder).Name,16);
        dir.Margin = new(0,0,8,0);
        var field = Raised(new DockPanel { Children = { icon, dir } });
        field.Height = 31;
        field.ToolTip = D.Folder;
        folder.Children.Add(field);
        Row("Folder",folder);
        Naming();
        Row("Auto",Switch(Startup.Enabled, on =>
        {
            bool applied = Startup.Set(on);
            Notify(applied ? null : "AutoFailed");
            return applied;
        }),47);
        Row("Sound",Switch(P.Sound, on => Save(P with { Sound=on })),47);
        Row("Language", Choice(["English","Українська"], P.Language == "uk" ? 1 : 0,277,i =>
        {
            _template.Flush();
            if (Save(P with { Language = i == 1 ? "uk" : "en" })) Navigate("General");
            else Navigate("General","SaveFailed");
        }));
    }

    private string? PickFolder(string location)
    {
        var chooser = new OpenFolderDialog { Title=T("Folder"), Multiselect=false, InitialDirectory=location };
        if (chooser.ShowDialog(this) != true) return null;
        if (FileNaming.ValidFolder(chooser.FolderName)) return chooser.FolderName;
        Notify("Destination");
        return null;
    }

    private int PresetIndex
    {
        get
        {
            int index = Array.IndexOf(Templates,D.Template);
            return index < 0 ? Templates.Length : index;
        }
    }

    private void Naming()
    {
        string[] fields = ["{title}","{author}","{source}","{date}","{id}","{index}"];
        _preset = Choice([T("Original"),T("AuthorTitle"),T("DateTitle"),T("Custom")],PresetIndex,277);
        var edit = IconButton("Edit",T("Template"),() => Expand(!_editing));
        edit.HorizontalAlignment = HorizontalAlignment.Right;
        edit.Margin = new(0,0,31,0);
        edit.Visibility = PresetIndex == Templates.Length ? Visibility.Visible : Visibility.Collapsed;
        var control = new Grid { Children = { _preset,edit } };
        Row("Naming",control);
        AutomationProperties.SetName(_preset,T("Naming"));
        var editor = _templateBox = new TextBox { MaxLength=FileNaming.TemplateLimit };
        AutomationProperties.SetName(editor,T("Template"));
        var rows = new StackPanel { Margin=new(10,0,6,0) };
        var input = new DockPanel();
        var done = ButtonFor(T("Done"), () => Expand(false));
        done.Margin = new(8,0,0,0);
        done.Padding = new(12,4,12,4);
        done.Height = 32;
        AddRight(input,done);
        input.Children.Add(editor);
        var caption = Label(T("Template"),14);
        caption.Margin = new(0,0,0,5);
        rows.Children.Add(caption);
        rows.Children.Add(input);
        var buttons = new UniformGrid { Columns=fields.Length, Margin=new(-3,8,-3,6) };
        foreach (var field in fields)
        {
            var insert = ButtonFor(field, () =>
            {
                if (editor.Text.Length + field.Length - editor.SelectionLength > editor.MaxLength) return;
                int pos = editor.SelectionStart; editor.SelectedText = field;
                editor.Select(pos + field.Length,0); editor.Focus();
            });
            insert.Padding = new(0,4,0,4); insert.Margin = new(3,0,3,0); insert.FontSize = 13;
            buttons.Children.Add(insert);
        }
        rows.Children.Add(buttons);

        var preview = Label("",13.5,"Muted");
        rows.Children.Add(preview);
        _editor = new Border { Height=0, Child=rows, ClipToBounds=true, Visibility=Visibility.Collapsed };
        _page.Children.Add(_editor);
        editor.TextChanged += (_,_) =>
        {
            Notify(null);
            var pattern = FileNaming.NormalizeTemplate(editor.Text);
            preview.Text = pattern == null ? "" : FileNaming.Render(pattern,
                new(T("Spring"),"Alex","827"),"example.org",1,false) + ".mp4";
            preview.ToolTip = preview.Text;
            if (_editing) _template.Edit(editor.Text);
        };
        editor.PreviewKeyDown += (_,e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Expand(false); }
        };
        _preset.SelectionChanged += (_,_) =>
        {
            int i = _preset.SelectedIndex;
            if (i == Templates.Length) { Expand(true); return; }
            if (i < 0) return;
            _template.Flush();
            if (Save(P with { Downloads = D with { Template = Templates[i] } }))
            {
                edit.Visibility = Visibility.Collapsed;
                Expand(false);
            }
            else Navigate("General","SaveFailed");
        };
        _preset.DropDownClosed += (_,_) => {
            if (_preset.SelectedIndex == Templates.Length && _editing) editor.Focus();
        };
    }

    private void Expand(bool open)
    {
        if (_editing == open || _editor == null || _templateBox == null || _preset == null) return;
        if (open)
        {
            _templateBox.Text = D.Template;
            _editor.Visibility = Visibility.Visible;
            _templateBox.Focus();
            _templateBox.Select(_templateBox.Text.Length,0);
        }
        else
        {
            _template.Flush();
            _preset.Focus();
        }
        _editing = open;
        double from = _editor.Height, target = open ? EditorHeight : 0;
        double oldHeight = Height;
        Height = NormalHeight + target;
        _editor.Height = target;
        if (open && IsVisible) Desktop.Fit(this,Width,Height);
        var editor = _editor;
        void Finish()
        {
            if (_editing || editor != _editor) return;
            editor.Visibility = Visibility.Collapsed;
            if (_preset.SelectedIndex != PresetIndex || PresetIndex == Templates.Length)
                Navigate("General");
        }
        if (!Animate) { Finish(); return; }
        var resize = Motion.Ease(from,target,Motion.Expand);
        if (!open) resize.Completed += (_,_) => Finish();
        editor.BeginAnimation(HeightProperty,resize);
        BeginAnimation(HeightProperty,Motion.Ease(oldHeight,Height,Motion.Expand));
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
        top.Children.Add(Mark(49));
        var git = ButtonFor("GitHub ↗", OpenGitHub);
        git.ToolTip = AppUpdater.RepositoryUrl;
        AddRight(top,git);
        top.Children.Add(new StackPanel { VerticalAlignment=VerticalAlignment.Center, Children =
            { Label("Snatch  " + AppUpdater.CurrentVersion + "  ·  Birch",17,"Text",true), Label(T("OpenSource"),13,"Muted") } });
        _page.Children.Add(top);
        var rows = new StackPanel();
        var release = _app.Release;
        rows.Children.Add(Separator(new(0)));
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
        _page.Children.Add(rows);
        rows.Children.Add(Separator(new(0)));
        var formats = Label("MP4  ·  H.264 + AAC     /     " + T("FormatAudio") + "     /     " + T("FormatImage"),12.5,"Muted");
        formats.TextWrapping = TextWrapping.Wrap;
        formats.Margin = new(0,11,0,4);
        rows.Children.Add(formats);
    }
}
