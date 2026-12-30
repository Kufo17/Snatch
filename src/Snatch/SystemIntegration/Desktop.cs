using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Snatch.SystemIntegration;

internal readonly record struct Bounds(int X, int Y, int Width, int Height);
internal readonly record struct Anchor(int X, int Y, Bounds Area, double Scale)
{
    internal const int CardWidth = 456, CardHeight = 72, OuterMargin = 20;
    public Bounds? Notification(int index)
    {
        int width = Math.Min(Area.Width,(int)Math.Ceiling((CardWidth + OuterMargin*2) * Scale));
        int height = (int)Math.Ceiling((CardHeight + OuterMargin*2) * Scale);
        int y = Area.Y + Area.Height - (index + 1) * height;
        if (y < Area.Y && index > 0) return null;
        return new(Area.X + Area.Width - width, Math.Max(y,Area.Y), width, Math.Min(height,Area.Height));
    }

    public Bounds Place(double width, double height, bool above = false)
    {
        int w = Math.Min(Area.Width, (int)Math.Ceiling(width * Scale));
        int h = Math.Min(Area.Height, (int)Math.Ceiling(height * Scale));
        int gap = (int)Math.Ceiling(13 * Scale);
        int x = X + w + gap <= Area.X + Area.Width ? X + gap : X - gap - w;
        int y = above ? Y - h - gap : Y - (int)(22 * Scale);
        if (!above && y + h > Area.Y + Area.Height) y = Y - h + (int)(22 * Scale);
        return new(Math.Clamp(x, Area.X, Area.X + Area.Width - w),
            Math.Clamp(y, Area.Y, Area.Y + Area.Height - h), w, h);
    }
}

internal static class Desktop
{
    [StructLayout(LayoutKind.Sequential)] private struct PointPx { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo
    {
        public int Size;
        public Rect Screen, Work;
        public uint Flags;
    }

    internal static Anchor Cursor()
    {
        GetCursorPos(out var p);
        return At(p);
    }

    internal static void Fit(Window window, double width, double height)
    {
        var origin = window.PointToScreen(new Point());
        var anchor = At(new PointPx { X = (int)origin.X + (int)(window.ActualWidth/2),
            Y = (int)origin.Y + (int)(window.ActualHeight/2) });
        var work = anchor.Area;
        window.MaxHeight = work.Height / anchor.Scale;
        double x = Math.Clamp(origin.X,work.X,Math.Max(work.X,work.X+work.Width-width*anchor.Scale));
        double y = Math.Clamp(origin.Y,work.Y,Math.Max(work.Y,work.Y+work.Height-height*anchor.Scale));
        window.Left += (x-origin.X)/anchor.Scale;
        window.Top += (y-origin.Y)/anchor.Scale;
    }

    private static Anchor At(PointPx p)
    {
        var monitor = MonitorFromPoint(p, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return new(0,0,new(0,0,(int)SystemParameters.PrimaryScreenWidth,(int)SystemParameters.PrimaryScreenHeight),1);
        double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1.0;
        var a = info.Work;
        return new(p.X, p.Y, new(a.Left, a.Top, a.Right - a.Left, a.Bottom - a.Top), scale);
    }

    internal static void Position(Window window, Bounds b)
    {
        IntPtr h = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(h, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, 0x14);
    }

    internal static void Activate(Window window) => SetForegroundWindow(new WindowInteropHelper(window).Handle);

    internal static void ConfigureWindow(Window window, bool passive, Thickness margin)
    {
        var h = new WindowInteropHelper(window).Handle;
        if (passive) SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80);
        // Layered windows pass fully clear pixels through automatically. Ignore the tinted shadow, too.
        HwndSource.FromHwnd(h)!.AddHook((IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (msg != 0x84) return IntPtr.Zero;
            var p = window.PointFromScreen(new Point((short)lp.ToInt64(), (short)(lp.ToInt64() >> 16)));
            handled = p.X < margin.Left || p.Y < margin.Top ||
                p.X >= window.ActualWidth - margin.Right || p.Y >= window.ActualHeight - margin.Bottom;
            return handled ? new IntPtr(-1) : IntPtr.Zero;
        });
    }

    [DllImport("user32")] private static extern bool GetCursorPos(out PointPx point);
    [DllImport("user32")] private static extern IntPtr MonitorFromPoint(PointPx point, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(IntPtr monitor, int mode, out uint x, out uint y);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr h, IntPtr insert, int x, int y, int w, int height, int flags);
    [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32")] private static extern int SetWindowLong(IntPtr h, int index, int value);
}
