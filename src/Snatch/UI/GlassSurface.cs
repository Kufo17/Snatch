using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Snatch.UI;

/// <summary>
/// A thin optical edge over the OS backdrop. Two inset caustics model light
/// catching the bevel. Only the specular pen responds to local pointer movement.
/// The desktop is never read or captured to draw the glass.
/// </summary>
internal sealed class GlassSurface : FrameworkElement
{
    private static readonly Brush Tint = Linear(new(.22, 0), new(.48, 1),
        (0, 0xA3221C38), (.56, 0xAC111025), (1, 0xA71A162F));
    private static readonly Brush Reflection = Spot(new(.11, -.16), .55, .55, 0x30EFDBFF);
    private static readonly Brush Bounce = Spot(new(.91, 1.13), .57, .77, 0x41624FD1);
    private static readonly Pen Edge = new(Linear(new(.06, 0), new(.72, 1),
        (0, 0xB1FFF4FF), (.22, 0x5BB0AAD6), (.54, 0x26B4A0E9),
        (.8, 0x46A484FD), (1, 0x94D8DAFF)), 1);
    private static readonly Pen Inner = new(Linear(new(.47, 0), new(.49, 1),
        (0, 0x28FFF8FF), (.07, 0x0CF7F2FF), (.4, 0x04D0CAF9), (.89, 0x05B7B3F7), (1, 0x177C66F1)), 3);
    private readonly RadialGradientBrush _reflection = Spot(new(.12, 0), .25, .52, 0xB5FFFFFF);
    private readonly Pen _glint;

    static GlassSurface()
    {
        Tint.Freeze(); Reflection.Freeze(); Bounce.Freeze(); Edge.Freeze(); Inner.Freeze();
    }

    internal GlassSurface(Window window)
    {
        _glint = new Pen(_reflection, 1.45);
        IsHitTestVisible = false;
        if (SystemParameters.HighContrast) return;
        window.PreviewMouseMove += Reflect;
        window.MouseLeave += (_, _) => _reflection.Center = _reflection.GradientOrigin = new(.12, 0);
    }

    private void Reflect(object sender, MouseEventArgs e)
    {
        if (!GlassMotion.Allowed || ActualWidth < 1 || ActualHeight < 1) return;
        var point = e.GetPosition(this);
        // Move the highlight along the closest edge instead of lighting up the text.
        double x = Math.Clamp(point.X / ActualWidth, 0, 1);
        double y = Math.Clamp(point.Y / ActualHeight, 0, 1);
        _reflection.Center = _reflection.GradientOrigin = new(x, y);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;
        if (SystemParameters.HighContrast)
        {
            dc.DrawRoundedRectangle(SystemColors.WindowBrush, new Pen(SystemColors.WindowTextBrush, 1),
                new Rect(.5, .5, w - 1, h - 1), 8, 8);
            return;
        }

        var face = new Rect(0, 0, w, h);
        var rim = new Rect(.5, .5, w - 1, h - 1);
        dc.DrawRoundedRectangle(Tint, null, face, 8, 8);
        dc.DrawRoundedRectangle(Reflection, null, face, 8, 8);
        dc.DrawRoundedRectangle(Bounce, null, face, 8, 8);
        dc.DrawRoundedRectangle(null, Inner, new Rect(2.5, 2.5, w - 5, h - 5), 6, 6);
        dc.DrawRoundedRectangle(null, Edge, rim, 7.5, 7.5);
        dc.DrawRoundedRectangle(null, _glint, rim, 7.5, 7.5);
    }

    private static Color Argb(uint value) =>
        Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    private static LinearGradientBrush Linear(Point start, Point end, params (double Offset, uint Tint)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var stop in stops) brush.GradientStops.Add(new(Argb(stop.Tint), stop.Offset));
        return brush;
    }

    private static RadialGradientBrush Spot(Point center, double rx, double ry, uint tint) =>
        new(Argb(tint), Argb(tint & 0x00FFFFFF))
        {
            Center = center, GradientOrigin = center, RadiusX = rx, RadiusY = ry
        };
}
