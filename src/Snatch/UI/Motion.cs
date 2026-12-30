using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Snatch.UI;

public static class Motion
{
    internal const int Open = 160, Pick = 115, Close = 100, Hover = 115, Press = 75,
        Toggle = 180, Expand = 200, Grow = 600;
    internal static bool Allowed => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    internal static DoubleAnimation Ease(double from, double to, int ms, int delay = 0) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    internal static void Fade(UIElement element, double to, int ms)
    {
        double previous = element.Opacity;
        element.Opacity = to;
        element.BeginAnimation(UIElement.OpacityProperty, Allowed ? Ease(previous, to, ms) : null);
    }

    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(Motion),
            new PropertyMetadata(false, Attach));
    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static void Attach(DependencyObject sender, DependencyPropertyChangedEventArgs change)
    {
        if (sender is not ButtonBase button || !(bool)change.NewValue) return;
        button.MouseEnter += Hovered;
        button.MouseLeave += Hovered;
        button.PreviewMouseLeftButtonDown += Pressed;
        button.LostMouseCapture += Released;
        button.PreviewMouseLeftButtonUp += Released;
        if (button is CheckBox box)
        {
            box.Checked += Slide;
            box.Unchecked += Slide;
        }
    }

    private static void Hovered(object sender, MouseEventArgs e)
    {
        var b = (ButtonBase)sender;
        if (b.Template?.FindName("shine", b) is Border shine)
            Fade(shine, b.IsMouseOver ? 1 : 0, Hover);
    }

    private static void Pressed(object sender, MouseButtonEventArgs e) => Move((ButtonBase)sender, 1);
    private static void Released(object sender, MouseEventArgs e) => Move((ButtonBase)sender, 0);

    private static void Move(ButtonBase button, double y)
    {
        if (button.Template?.FindName("surface", button) is not FrameworkElement surface) return;
        if (surface.RenderTransform is not TranslateTransform t || t.IsFrozen)
            surface.RenderTransform = t = new TranslateTransform();
        double previous = t.Y;
        t.Y = y;
        t.BeginAnimation(TranslateTransform.YProperty, Allowed ? Ease(previous, y, Press) : null);
    }

    private static void Slide(object sender, RoutedEventArgs e)
    {
        if (!Allowed || sender is not CheckBox { IsLoaded: true } box ||
            box.Template?.FindName("thumb", box) is not Border knob) return;
        var slide = new TranslateTransform();
        knob.RenderTransform = slide;
        bool on = box.IsChecked == true;
        slide.BeginAnimation(TranslateTransform.XProperty, Ease(on ? -24 : 24, 0, Toggle));
        if (box.Template.FindName("on", box) is Border track)
            track.BeginAnimation(UIElement.OpacityProperty, Ease(on ? 0 : 1, on ? 1 : 0, Toggle));
    }
}
