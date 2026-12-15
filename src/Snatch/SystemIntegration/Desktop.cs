using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Snatch.SystemIntegration;

internal readonly record struct Bounds(int X, int Y, int Width, int Height);
internal readonly record struct Anchor(int X, int Y, Bounds Area, double Scale)
{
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

    internal static void Backdrop(Window window, bool passive)
    {
        var h = new WindowInteropHelper(window).Handle;
        if (passive)
        {
            // WS_EX_NOACTIVATE keeps mouse interactions in the HUD from taking the foreground.
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80);
        }
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)) return;
        // Keep an ordinary, non-layered HWND. DWM owns the blur, outer shadow and
        // system corner clip. WPF draws the inner optical edge instead of a flat OS line.
        const int ImmersiveDarkMode = 20, CornerPreference = 33, BorderColor = 34, SystemBackdropType = 38;
        int dark = 1, round = 2, edge = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(h, ImmersiveDarkMode, ref dark, 4);
        DwmSetWindowAttribute(h, CornerPreference, ref round, 4);
        DwmSetWindowAttribute(h, BorderColor, ref edge, 4);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621) || SystemParameters.HighContrast) return;
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", 1) is 0) return;
            int acrylic = 3; // DWMSBT_TRANSIENTWINDOW (Desktop Acrylic on Windows 11)
            var margins = new Margins { Left = -1, Right = -1, Bottom = -1, Top = -1 };
            if (DwmExtendFrameIntoClientArea(h, ref margins) != 0 ||
                DwmSetWindowAttribute(h, SystemBackdropType, ref acrylic, 4) != 0) return;
            HwndSource.FromHwnd(h)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
            window.Background = Brushes.Transparent;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
    [DllImport("user32")] private static extern bool GetCursorPos(out PointPx point);
    [DllImport("user32")] private static extern IntPtr MonitorFromPoint(PointPx point, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(IntPtr monitor, int mode, out uint x, out uint y);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr h, IntPtr insert, int x, int y, int w, int height, int flags);
    [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    [DllImport("dwmapi")] private static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins margins);
}
