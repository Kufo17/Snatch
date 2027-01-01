using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Snatch.Browser;
using Snatch.Downloads;
using static Snatch.Localization.Strings;

namespace Snatch.UI;

internal abstract class ChoiceMenu : BirchWindow
{
    private readonly Button[] _buttons;
    private readonly Border _highlight;
    private readonly Border[] _lines;
    private readonly TranslateTransform _slide = new();
    private readonly int _row;
    private int _current = -1;

    protected ChoiceMenu(int width, int row, int padding, string[] keys, string[] icons,
        bool numbers = false) : base(width, row * keys.Length + padding * 2)
    {
        _row = row;
        _buttons = new Button[keys.Length];
        _lines = new Border[keys.Length - 1];
        var list = new Grid { Margin = new(8,padding-1,8,0), VerticalAlignment = VerticalAlignment.Top };
        _highlight = new Border { CornerRadius = new(10), Background = Ink("Highlight"),
            Height = row - 2, VerticalAlignment = VerticalAlignment.Top, Margin = new(0,1,0,0),
            RenderTransform = _slide, Opacity = 0, IsHitTestVisible = false };
        list.Children.Add(_highlight);
        var items = new StackPanel();
        for (int i = 0; i < keys.Length; i++)
        {
            int slot = i;
            var line = new DockPanel();
            string label = T(keys[i]);
            if (numbers)
            {
                var cap = Cap((i + 1).ToString(), 29);
                DockPanel.SetDock(cap, Dock.Right);
                line.Children.Add(cap);
            }
            var glyph = Glyph(icons[i], numbers ? 27 : 23);
            glyph.Margin = new(0,0,numbers ? 18 : 16,0);
            line.Children.Add(glyph);
            line.Children.Add(Label(label, numbers ? 18 : 16));
            var button = ButtonFor(line, () => Pick(slot), label, true);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new(numbers ? 19 : 16,0,numbers ? 12 : 9,0);
            button.Height = row;
            button.MouseEnter += (_,_) => Highlight(slot);
            button.GotKeyboardFocus += (_,_) => Highlight(slot);
            if (numbers) AutomationProperties.SetAcceleratorKey(button, (i + 1).ToString());
            _buttons[i] = button;
            items.Children.Add(button);
            if (i == 0) continue;
            var divider = Separator(new(9,row*i-.5,9,0));
            divider.VerticalAlignment = VerticalAlignment.Top;
            _lines[i - 1] = divider;
            list.Children.Add(divider);
        }
        list.Children.Add(items);
        Shell.Child = list;
        if (numbers) Highlight(0);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        PreviewKeyDown += (_,e) =>
        {
            int index = e.Key switch
            {
                >= Key.D1 and <= Key.D4 when numbers => e.Key - Key.D1,
                >= Key.NumPad1 and <= Key.NumPad4 when numbers => e.Key - Key.NumPad1,
                Key.Enter or Key.Space => Math.Max(_current,0),
                _ => -1
            };
            if (index >= 0) { e.Handled = true; if (!e.IsRepeat) Pick(index); }
            else if (e.Key is Key.Up or Key.Down or Key.Home or Key.End)
            {
                e.Handled = true;
                int next = e.Key switch
                {
                    Key.Home => 0, Key.End => keys.Length - 1,
                    Key.Up => (Math.Max(_current,0) + keys.Length - 1) % keys.Length,
                    _ => (_current + 1) % keys.Length
                };
                _buttons[next].Focus();
                Highlight(next);
            }
        };

        void Pick(int index)
        {
            if (Leaving) return;
            Dismiss();
            Choose(index);
        }
    }

    protected abstract void Choose(int index);

    private void Highlight(int index)
    {
        if (index == _current) return;
        double y = _slide.Y;
        _slide.Y = index * _row;
        _slide.BeginAnimation(TranslateTransform.YProperty,
            Animate && _current >= 0 ? Motion.Ease(y, index * _row, Motion.Hover) : null);
        _highlight.Opacity = 1;
        for (int i=0; i<_lines.Length; i++)
            _lines[i].Opacity = i == index || i == index-1 ? 0 : 1;
        _current = index;
    }
}

internal sealed class MediaMenu : ChoiceMenu
{
    private static readonly string[] Kinds = Enum.GetNames<MediaKind>();
    public event Action<MediaKind>? Selected;
    protected override void Choose(int index) => Selected?.Invoke((MediaKind)index);

    public MediaMenu() : base(280,51,20,Kinds,Kinds,true)
    {
        Plant("NorthEast", 100, 81, 8, 9, right:true);
        Plant("SouthWest", 66, 60, 10, 12, bottom:true);
    }
}

internal sealed class TrayMenu : ChoiceMenu
{
    private readonly Action<string> _select;
    private readonly string[] _actions;
    protected override void Choose(int index) => _select(_actions[index]);

    public TrayMenu(Action<string> select, bool hasHiddenJobs = false) : this(select, hasHiddenJobs
        ? ["OpenFolder","Show","Settings","Exit"] : ["OpenFolder","Settings","Exit"]) { }

    private TrayMenu(Action<string> select, string[] actions) : base(T("OpenFolder").Length > 16 ? 286 : 240,42,5,
        actions, Array.ConvertAll(actions, action => action switch
        {
            "Show" => "Downloads", "Settings" => "General", _ => action
        }))
    {
        _select = select;
        _actions = actions;
        Plant("Tray", 56, 52, 10, 10);
    }
}

internal sealed class LinkPrompt : BirchWindow
{
    public LinkPrompt(string message, Action<string> accept) : base(442, 160)
    {
        var stack = new StackPanel { Margin = new(24,20,24,12) };
        var title = Label(T(message),16,"Text",true);
        title.TextWrapping = TextWrapping.Wrap;
        var input = new TextBox { MaxLength = 8192, Margin = new(0,12,0,12) };
        AutomationProperties.SetName(input,T("Link"));
        void Submit()
        {
            if (!BrowserCapture.TryNormalize(input.Text, out var url))
            {
                title.Text = T("InvalidUrl"); title.Foreground = Ink("Warning");
                AutomationProperties.SetHelpText(input, title.Text);
                input.Focus(); return;
            }
            if (Leaving) return;
            Dismiss();
            accept(url);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ButtonFor(T("Cancel"), Dismiss, flat:true));
        var next = ButtonFor(T("Continue"),Submit);
        next.Background = Ink("Action"); next.BorderBrush = Ink("AccentRim");
        next.Margin = new(8,0,0,0); next.IsDefault = true;
        buttons.Children.Add(next);
        stack.Children.Add(title); stack.Children.Add(input); stack.Children.Add(buttons);
        Shell.Child = stack;
        Plant("Tray", 53, 46, 12, 12);
        Loaded += (_,_) => input.Focus();
    }
}


internal sealed class ExitPrompt : BirchWindow
{
    public ExitPrompt() : base(414, 136, dialog:true)
    {
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var text = Label(T("ExitPrompt"), 16, strong:true);
        text.TextWrapping = TextWrapping.Wrap;
        var cancel = ButtonFor(T("Cancel"), () => DialogResult = false);
        cancel.IsCancel = true;
        var quit = ButtonFor(T("Exit"), () => DialogResult = true);
        quit.Margin = new(10,0,0,0);
        Shell.Child = new StackPanel { Margin = new(28,25,22,12), Children = {
            text, new StackPanel { Margin = new(0,16,0,0), Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel,quit } }
        }};
        Plant("Tray", 54, 46, 11, 11);
        Loaded += (_,_) => cancel.Focus();
    }
}
