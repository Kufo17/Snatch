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

internal sealed class MediaMenu : GlassWindow
{
    public MediaMenu(Action<MediaKind> select) : base(292, 228)
    {
        Title = "Snatch";
        StackPanel list = new() { Margin = new(10,9,10,9) };
        Shell.Child = list;
        void Choose(MediaKind kind) { Close(); select(kind); }
        foreach (var kind in Enum.GetValues<MediaKind>())
        {
            string id = kind.ToString();
            string number = ((int)kind + 1).ToString();
            var row = new DockPanel();
            var picture = new Border { Width = 38, Height = 38, CornerRadius = new(13), Background = Ink("Panel"),
                BorderBrush = Ink("Rim"), BorderThickness = new(1), Child = Glyph(id, 22), Margin = new(0,0,15,0) };
            var hint = new Border { Width = 31, Height = 27, CornerRadius = new(9), Background = Ink("Track"),
                BorderBrush = Ink("Rim"), BorderThickness = new(1), Child = Label(number, 14, "Muted",true) };
            ((TextBlock)hint.Child).TextAlignment = TextAlignment.Center;
            DockPanel.SetDock(hint,Dock.Right);
            row.Children.Add(hint); row.Children.Add(picture); row.Children.Add(Label(T(id),16.5,"Text",true));
            var b = ButtonFor(row, () => Choose(kind), T(id), true);
            b.Height = 51; b.Padding = new(7,0,11,0); b.Margin = new(0,0,0,1);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetAcceleratorKey(b, number);
            list.Children.Add(b);
        }
        PreviewKeyDown += (_,e) =>
        {
            int slot = e.Key switch
            {
                >= Key.D1 and <= Key.D4 => e.Key - Key.D1,
                >= Key.NumPad1 and <= Key.NumPad4 => e.Key - Key.NumPad1,
                _ => -1
            };
            if (slot >= 0) { e.Handled = true; Choose((MediaKind)slot); }
        };
    }
}

internal sealed class LinkPrompt : GlassWindow
{
    public LinkPrompt(string message, Action<string> accept) : base(422, 156)
    {
        var stack = new StackPanel { Margin = new(16,14,16,10) };
        var title = Label(T(message),14,"Text",true);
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
            Close();
            accept(url);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ButtonFor(T("Cancel"), Close, flat:true));
        var next = ButtonFor(T("Continue"),Submit);
        next.Background = Ink("Action"); next.BorderBrush = Ink("AccentRim");
        next.Margin = new(8,0,0,0); next.IsDefault = true;
        buttons.Children.Add(next);
        stack.Children.Add(title); stack.Children.Add(input); stack.Children.Add(buttons);
        Shell.Child = stack;
        Loaded += (_,_) => input.Focus();
    }
}

internal sealed class TrayMenu : GlassWindow
{
    public TrayMenu(Action<string> select, int active) : base(319, active > 0 ? 299 : 255)
    {
        var stack = new StackPanel { Margin = new(9,6,9,5) };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Height = 39, Margin = new(10,0,0,0) };
        header.Children.Add(Mark(25)); header.Children.Add(Label("Snatch",16,"Text",true));
        stack.Children.Add(header);
        void Line() => stack.Children.Add(new Border { Height = 1, Background = Ink("Line"), Margin = new(7,4,7,4) });
        void Item(string key, string icon, string title)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var glyph = Glyph(icon,20,"Muted"); glyph.Margin = new(0,0,15,0);
            row.Children.Add(glyph); row.Children.Add(Label(title,14.5));
            var b = ButtonFor(row, () => { Close(); select(key); }, title, true);
            b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Height = 44;
            stack.Children.Add(b);
        }
        Line();
        if (active > 0) Item("Active","Downloads",$"{T("Show")}  ({active})");
        Item("General","General",T("Settings") + "…");
        Item("OpenFolder","OpenFolder",T("OpenFolder"));
        Line();
        Item("About","About",T("About"));
        Line();
        Item("Exit","Exit",T("Exit"));
        Shell.Child = stack;
    }
}
