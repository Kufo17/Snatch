using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using Snatch.SystemIntegration;

namespace Snatch.UI;

internal class GlassWindow : Window
{
    protected readonly Border Shell;
    protected static bool Animate => GlassMotion.Allowed;
    protected static Brush Ink(string key) => SystemParameters.HighContrast ? key switch
    {
        "Sidebar" or "Panel" or "Track" or "Input" => SystemColors.WindowBrush,
        "Highlight" or "Action" => SystemColors.HighlightBrush,
        _ => SystemColors.WindowTextBrush
    } : (Brush)Application.Current.FindResource(key);
    protected static SolidColorBrush ColorBrush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    protected static TextBlock Label(string text, double size = 14, string color = "Text", bool strong = false) =>
        new() { Text = text, FontSize = size, Foreground = Ink(color), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    protected static Image Mark(int size) => new() { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Snatch.png")),
        Width = size, Height = size, Margin = new(0,0,10,0), SnapsToDevicePixels = true };
    protected static Button ButtonFor(object content, Action onClick, string? accessible = null, bool flat = false)
    {
        Button b = new() { Content = content, VerticalAlignment = VerticalAlignment.Center };
        if (flat) ClearButton(b);
        if (accessible != null) AutomationProperties.SetName(b, accessible);
        b.Click += (_,_) => onClick();
        return b;
    }
    protected static void ClearButton(Button b) { b.Background = Brushes.Transparent; b.BorderBrush = Brushes.Transparent; }
    protected static Button IconButton(string glyph, string title, Action click)
    {
        Button b = ButtonFor(Glyph(glyph, 16, "Muted"), click, title, true);
        b.ToolTip = title;
        b.Width = 32; b.Height = 32; b.Padding = new(0);
        return b;
    }

    // All paths are drawn in the same 24-unit grid.
    protected static Viewbox Glyph(string name, int size = 20, string color = "Text")
    {
        string data = name switch
        {
            "Video" => "M4 5 H15 Q17 5 17 7 V17 Q17 19 15 19 H4 Q2 19 2 17 V7 Q2 5 4 5 Z M17 10 L22 6 V18 L17 14",
            "Audio" => "M8 17 V5 L21 2 V15 M8 9 L21 6 M8 17 A3 2.6 0 1 1 2 17 A3 2.6 0 1 1 8 17 M21 15 A3 2.6 0 1 1 15 15 A3 2.6 0 1 1 21 15",
            "Image" => "M4 4 H20 Q22 4 22 6 V18 Q22 20 20 20 H4 Q2 20 2 18 V6 Q2 4 4 4 Z M2 17 L8 11 13 16 17 12 22 17 M16 8 A1.3 1.3 0 1 1 13.4 8 A1.3 1.3 0 1 1 16 8",
            "Carousel" => "M4 17 Q2 17 2 15 V4 Q2 2 4 2 H15 Q17 2 17 4 M8 7 H20 Q22 7 22 9 V20 Q22 22 20 22 H8 Q6 22 6 20 V9 Q6 7 8 7 Z M6 19 L11 14 15 18 18 15 22 19 M15 11 H15.3",
            "Downloads" => "M12 2 V16 M6 10 L12 16 18 10 M3 16 V21 H21 V16",
            "General" => "M10 1 H14 L15 4 17 5 20 4 22 8 20 10 V14 L22 16 20 20 17 19 15 20 14 23 H10 L9 20 7 19 4 20 2 16 4 14 V10 L2 8 4 4 7 5 9 4 Z M16 12 A4 4 0 1 1 8 12 A4 4 0 1 1 16 12",
            "OpenFolder" => "M2 19 V5 Q2 3 4 3 H9 L12 6 H20 Q22 6 22 8 V18 Q22 20 20 20 H4 Q2 20 2 19 Z M2 13 L5 10 H22",
            "About" => "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M12 11 V17 M12 7 V7.5",
            "Exit" => "M12 1 V12 M6 5 A9 9 0 1 0 18 5",
            "Naming" => "M1 20 L7 4 13 20 M3.5 14 H10.5 M15 10 Q22 7 22 13 V20 M22 14 Q14 13 15 18 Q16 22 22 18",
            "Min" => "M3 12 H21",
            "Next" => "M8 4 L16 12 8 20",
            "Retry" => "M3 11 A9 9 0 1 1 5 18 M3 4 V11 H10",
            "Cancel" => "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M9 9 H15 V15 H9 Z",
            "Check" => "M4 12 L10 18 21 6",
            "Error" => "M12 5 V14 M12 18 V19",
            _ => "M4 4 L20 20 M4 20 L20 4"
        };
        var line = new Path { Data = Geometry.Parse(data), Stroke = Ink(color), StrokeThickness = size < 18 ? 2 : 1.65,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { line } } };
    }

    protected GlassWindow(double width, double height, bool settings = false, bool passive = false)
    {
        Width = width; Height = height;
        Title = "Snatch"; ShowInTaskbar = settings; Topmost = !settings; ShowActivated = !passive;
        WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, CornerRadius = new(0),
            GlassFrameThickness = new(-1), ResizeBorderThickness = new(0), UseAeroCaptionButtons = false });
        ResizeMode = settings ? ResizeMode.CanMinimize : ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 14;
        Foreground = Ink("Text"); Background = ColorBrush("#1C192D");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Shell = new Border { Margin = new(1), Background = Brushes.Transparent };
        if (SystemParameters.HighContrast)
        {
            Background = SystemColors.WindowBrush;
            foreach (var key in new[] { "Rim", "AccentRim", "Bead" }) Resources[key] = SystemColors.WindowTextBrush;
            Resources["Track"] = SystemColors.WindowBrush;
        }
        Content = new Grid { ClipToBounds = true, Children = { new GlassSurface(this), Shell } };
        SourceInitialized += (_,_) => Desktop.Backdrop(this, passive);
        if (settings) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        else if (!passive)
        {
            Deactivated += (_,_) => { if (IsVisible) Close(); };
            PreviewKeyDown += (_,e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        }
        Loaded += (_,_) =>
        {
            if (!Animate) return;
            // Keep the native clip and true hit target fixed while the contents settle.
            var rise = new TranslateTransform();
            Shell.RenderTransform = rise;
            rise.BeginAnimation(TranslateTransform.YProperty, GlassMotion.Spring(settings ? 5 : 3, 0, 210));
            Shell.BeginAnimation(OpacityProperty, new DoubleAnimation(.58, 1, TimeSpan.FromMilliseconds(120))
            {
                FillBehavior = FillBehavior.Stop
            });
        };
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
