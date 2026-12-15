using System;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Snatch.SystemIntegration;

public readonly record struct Shortcut(ModifierKeys Modifiers, Key Key)
{
    public static Shortcut Default => new(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.D);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0
        && (Modifiers & ~(ModifierKeys.Alt | ModifierKeys.Control | ModifierKeys.Shift)) == 0
        && Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F11;
    public override string ToString() =>
        (Modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl + " : "") +
        (Modifiers.HasFlag(ModifierKeys.Alt) ? "Alt + " : "") +
        (Modifiers.HasFlag(ModifierKeys.Shift) ? "Shift + " : "") +
        (Key is >= Key.D0 and <= Key.D9 ? Key.ToString()[1..] : Key.ToString());
}

internal sealed class Hotkey : IDisposable
{
    private readonly HwndSource _source = new(new HwndSourceParameters("Snatch.Hotkey")
    {
        ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0
    });
    private int _id;
    private Shortcut? _current;
    private long _last = -1000;
    public event Action? Pressed;
    public Hotkey() => _source.AddHook(OnMessage);

    public bool Register(Shortcut shortcut)
    {
        if (!shortcut.Valid) return false;
        if (_current == shortcut) return true;
        // Register the replacement first so a conflict never drops a working shortcut.
        int next = _id == 1 ? 2 : 1;
        if (!RegisterHotKey(_source.Handle, next, 0x4000U | (uint)shortcut.Modifiers,
            (uint)KeyInterop.VirtualKeyFromKey(shortcut.Key))) return false;
        if (_id != 0) UnregisterHotKey(_source.Handle, _id);
        _id = next;
        _current = shortcut;
        return true;
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == 0x0312 && (int)wp == _id)
        {
            handled = true;
            var now = Environment.TickCount64;
            if (now - _last > 300) { _last = now; Pressed?.Invoke(); }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_id != 0) UnregisterHotKey(_source.Handle, _id);
        _source.Dispose();
    }

    [DllImport("user32")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
