using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Snatch.UI;

/// <summary>Short-lived transitions for the controls in Theme.xaml. No render-loop subscription.</summary>
public static class GlassMotion
{
    internal static bool Allowed => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(GlassMotion),
            new PropertyMetadata(false, Attach));
    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static void Attach(DependencyObject sender, DependencyPropertyChangedEventArgs change)
    {
        if (sender is not ButtonBase button) return;
        if ((bool)change.NewValue)
        {
            button.MouseEnter += Enter;
            button.MouseLeave += Leave;
            button.PreviewMouseLeftButtonDown += Press;
            button.LostMouseCapture += Release;
            button.PreviewMouseLeftButtonUp += Release;
            if (button is CheckBox box)
            {
                box.Checked += Slide;
                box.Unchecked += Slide;
            }
        }
        else
        {
            button.MouseEnter -= Enter;
            button.MouseLeave -= Leave;
            button.PreviewMouseLeftButtonDown -= Press;
            button.LostMouseCapture -= Release;
            button.PreviewMouseLeftButtonUp -= Release;
            if (button is CheckBox box)
            {
                box.Checked -= Slide;
                box.Unchecked -= Slide;
            }
        }
    }

    internal static DoubleAnimation Spring(double from, double to, int ms) => new(from, to,
        TimeSpan.FromMilliseconds(ms))
    {
        EasingFunction = new BackEase { Amplitude = 0.32, EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    private static void Enter(object sender, MouseEventArgs e) => Reveal((ButtonBase)sender, true);
    private static void Leave(object sender, MouseEventArgs e) => Reveal((ButtonBase)sender, false);
    private static void Press(object sender, MouseButtonEventArgs e) => Compress((ButtonBase)sender, true);
    private static void Release(object sender, MouseEventArgs e) => Compress((ButtonBase)sender, false);

    private static void Reveal(ButtonBase button, bool active)
    {
        if (button.Template?.FindName("shine", button) is not Border shine) return;
        double previous = shine.Opacity;
        shine.Opacity = active ? 1 : 0;
        if (Allowed)
            shine.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(previous, active ? 1 : 0,
                TimeSpan.FromMilliseconds(active ? 115 : 175)) { FillBehavior = FillBehavior.Stop });
    }

    private static void Compress(ButtonBase button, bool pressed)
    {
        if (!Allowed || button.Template?.FindName("surface", button) is not FrameworkElement surface) return;
        if (surface.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
            surface.RenderTransform = scale = new ScaleTransform();
        double x = scale.ScaleX, y = scale.ScaleY;
        double nextX = pressed ? Math.Max(.94, 1 - 4 / Math.Max(1, surface.ActualWidth)) : 1;
        double nextY = pressed ? .94 : 1;
        if (!pressed && (double)scale.GetAnimationBaseValue(ScaleTransform.ScaleYProperty) == 1) return;
        scale.ScaleX = nextX;
        scale.ScaleY = nextY;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Spring(x, nextX, pressed ? 85 : 245));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Spring(y, nextY, pressed ? 85 : 245));
    }

    private static void Slide(object sender, RoutedEventArgs e)
    {
        // The template owns each endpoint. Only animate the distance from the previous endpoint.
        if (!Allowed || sender is not CheckBox { IsLoaded: true } box ||
            box.Template?.FindName("thumb", box) is not Border knob) return;
        var slide = new TranslateTransform();
        knob.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, Spring(box.IsChecked == true ? -22 : 22, 0, 255));
    }
}
