using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Collections.Generic;
using System.Windows.Media.Effects;
using Snatch.SystemIntegration;

namespace Snatch.UI;

internal class BirchWindow : Window
{
    protected readonly Border Shell;
    private static readonly Dictionary<string, BitmapImage> Images = [];
    private readonly Grid _frame = new() { RenderTransformOrigin = new(.5,.5) };
    protected const double MarginSize = Anchor.OuterMargin;
    protected static bool Animate => Motion.Allowed;
    protected bool Leaving { get; private set; }
    protected static Brush Ink(string key) => (Brush)Application.Current.FindResource(key);
    protected static BitmapImage Asset(string name)
    {
        if (Images.TryGetValue(name, out var image)) return image;
        image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri($"pack://application:,,,/Snatch;component/Assets/{name}.png");
        image.EndInit();
        image.Freeze();
        return Images[name] = image;
    }

    protected static ImageBrush Texture(string name, double width, double height)
    {
        var brush = new ImageBrush(Asset(name)) {
            ViewportUnits = BrushMappingMode.Absolute, Viewport = new(0,0,width,height),
            TileMode = TileMode.FlipXY, Stretch = Stretch.Fill
        };
        brush.Freeze();
        return brush;
    }

    protected static Grid Raised(UIElement child) => new() { Children = {
        new Border { Style = (Style)Application.Current.FindResource("Raised") },
        new Border { Margin = new(1), Child = child, CornerRadius = new(5),
            BorderThickness = new(0,1,0,0), BorderBrush = Ink("Light") }
    }};

    protected static Grid Cap(string label, double width = 30)
    {
        var text = Label(label, 16);
        text.TextAlignment = TextAlignment.Center;
        var cap = Raised(text);
        cap.Width = width;
        cap.Height = 29;
        return cap;
    }

    protected static Border Separator(Thickness margin) => new() {
        Height = 1, Background = Ink("Line"), Margin = margin, IsHitTestVisible = false
    };

    protected static TextBlock Label(string text, double size = 14, string color = "Text", bool strong = false) =>
        new() { Text = text, FontSize = size, Foreground = Ink(color), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    protected static Image Mark(int size) => new() { Source = Asset("Snatch"),
        Width = size, Height = size, Margin = new(0,0,10,0), SnapsToDevicePixels = true };
    protected static Button ButtonFor(object content, Action? onClick, string? accessible = null, bool flat = false)
    {
        Button b = new() { Content = content, VerticalAlignment = VerticalAlignment.Center };
        if (flat) ClearButton(b);
        if (accessible != null) AutomationProperties.SetName(b, accessible);
        if (onClick != null) b.Click += (_,_) => onClick();
        return b;
    }
    protected static void ClearButton(Button b) { b.Tag = "Flat"; b.Background = Brushes.Transparent; b.BorderBrush = Brushes.Transparent; }
    protected static Button IconButton(string glyph, string title, Action? click)
    {
        Button b = ButtonFor(Glyph(glyph, 16), click, title, true);
        b.ToolTip = title;
        b.Width = 32; b.Height = 32; b.Padding = new(0);
        return b;
    }

    // All paths are drawn in the same 24-unit grid.
    protected static Viewbox Glyph(string name, int size = 20, string color = "Text")
    {
        string data = name switch
        {
            "Video" => "M3 4 H21 Q23 4 23 6 V18 Q23 20 21 20 H3 Q1 20 1 18 V6 Q1 4 3 4 Z M9 8 L16 12 9 16 Z",
            "Audio" => "M8 18 V6 L20 3 V16 M8 18 A3 2.5 0 1 1 2 18 A3 2.5 0 1 1 8 18 M20 16 A3 2.5 0 1 1 14 16 A3 2.5 0 1 1 20 16",
            "Image" => "M3 4 H21 Q23 4 23 6 V18 Q23 20 21 20 H3 Q1 20 1 18 V6 Q1 4 3 4 Z M1 18 L8 12 16 20 M19 10 A2 2 0 1 1 15 10 A2 2 0 1 1 19 10 M19 11 L23 14",
            "Carousel" => "M2 8 L12 3 22 8 12 13 Z M2 12 L12 17 22 12 M2 16 L12 21 22 16",
            "Downloads" => "M12 2 V16 M5 10 L12 16 19 10 M3 21 H21",
            "More" => "M3 12 H4 M11.5 12 H12.5 M20 12 H21",
            "Back" => "M11 5 L4 12 11 19 M5 12 H21",
            "Edit" => "M3 21 L4 16 17 3 Q18 2 19 3 L21 5 Q22 6 21 7 L8 20 Z M15 5 L19 9",
            "General" => "M10 1 H14 L15 4 17 5 20 4 22 8 20 10 V14 L22 16 20 20 17 19 15 20 14 23 H10 L9 20 7 19 4 20 2 16 4 14 V10 L2 8 4 4 7 5 9 4 Z M16 12 A4 4 0 1 1 8 12 A4 4 0 1 1 16 12",
            "OpenFolder" => "M2 19 V5 Q2 3 4 3 H9 L12 6 H20 Q22 6 22 8 V18 Q22 20 20 20 H4 Q2 20 2 19 Z",
            "About" => "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M12 11 V17 M12 7 V7.5",
            "Exit" => "M12 1 V12 M6 5 A9 9 0 1 0 18 5",
            "Retry" => "M3 11 A9 9 0 1 1 5 18 M3 4 V11 H10",
            "Cancel" => "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M9 9 H15 V15 H9 Z",
            "Check" => "M4 12 L10 18 21 6",
            "Error" => "M12 5 V14 M12 18 V19",
            _ => "M4 4 L20 20 M4 20 L20 4"
        };
        var line = new Path { Data = Geometry.Parse(data), Stroke = Ink(color), StrokeThickness = name == "More" ? 3 : name is "Downloads" or "Check" ? 2.3 : 39.0 / size,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { line } } };
    }

    protected BirchWindow(double width, double height, bool settings = false, bool passive = false,
        bool dialog = false)
    {
        Width = width + MarginSize * 2;
        Height = height + MarginSize * 2;
        Title = "Snatch";
        Icon = Asset("Snatch");
        ShowInTaskbar = settings;
        Topmost = !settings;
        ShowActivated = !passive;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = settings ? ResizeMode.CanMinimize : ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 15.5;
        Foreground = Ink("Text");
        Background = Brushes.Transparent;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        var margin = new Thickness(MarginSize);
        bool contrast = SystemParameters.HighContrast;
        // Keep effects off the text layer. Only the rounded backing casts a window shadow.
        var panel = new Border {
            Margin = margin, CornerRadius = new(13),
            Background = contrast ? SystemColors.WindowBrush : Texture("Birch",576,384),
            BorderBrush = Ink("Rim"), BorderThickness = new(1),
            Effect = contrast ? null : new DropShadowEffect {
                Color = Color.FromRgb(53,35,15), BlurRadius = 16, ShadowDepth = 5, Direction = 270, Opacity = .33
            }
        };
        _frame.Children.Add(panel);
        Shell = new Border {
            Margin = margin, CornerRadius = new(13), BorderThickness = new(1,1.3,1,0), BorderBrush = Ink("Light"),
            Background = Brushes.Transparent
        };
        _frame.Children.Add(Shell);
        Content = _frame;
        SourceInitialized += (_,_) => Desktop.ConfigureWindow(this, passive, margin);
        if (settings) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        else if (!passive && !dialog)
        {
            Deactivated += (_,_) => { if (IsVisible) Dismiss(); };
            PreviewKeyDown += (_,e) => { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } };
        }
        Loaded += (_,_) =>
        {
            if (!Animate) return;
            bool pick = this is MediaMenu;
            int duration = pick ? Motion.Pick : Motion.Open;
            var zoom = new ScaleTransform();
            var rise = new TranslateTransform();
            _frame.RenderTransform = new TransformGroup { Children = { zoom, rise } };
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.Ease(.97, 1, duration));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.Ease(.97, 1, duration));
            rise.BeginAnimation(TranslateTransform.YProperty, Motion.Ease(passive ? 7 : pick ? 3 : 0, 0, duration));
            _frame.BeginAnimation(OpacityProperty, Motion.Ease(0, 1, duration));
        };
    }

    protected Image Plant(string asset, double width, double height, double x, double y,
        bool right = false, bool bottom = false)
    {
        var image = new Image {
            Source = Asset(asset), Width = width, Height = height, Stretch = Stretch.Fill,
            IsHitTestVisible = false, Visibility = SystemParameters.HighContrast ? Visibility.Hidden : Visibility.Visible,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top,
            Margin = new(right ? 0 : x, bottom ? 0 : y, right ? x : 0, bottom ? y : 0),
            Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 2,
                Direction = 270, Color = Color.FromRgb(46,38,6), Opacity = .42 }
        };
        _frame.Children.Add(image);
        return image;
    }

    public void Dismiss()
    {
        if (Leaving) return;
        Leaving = true;
        if (!Animate || !IsVisible) { Close(); return; }
        IsHitTestVisible = false;
        var fade = Motion.Ease(_frame.Opacity, 0, Motion.Close);
        fade.FillBehavior = FillBehavior.HoldEnd;
        fade.Completed += (_,_) => { if (IsVisible) Close(); };
        _frame.BeginAnimation(OpacityProperty, fade);
    }

    public void At(Anchor anchor, bool above = false)
    {
        var placement = anchor.Place(Width, Height, above);
        Desktop.Position(this, placement);
        Show();
        Desktop.Position(this, placement);
        if (ShowActivated) { Desktop.Activate(this); Activate(); }
    }
}
