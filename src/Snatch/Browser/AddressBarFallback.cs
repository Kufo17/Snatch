using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace Snatch.Browser;

internal static class AddressBarFallback
{
    private static int _inUse;
    private const ushort Ctrl = 0x11, Escape = 0x1b, L = 0x4c, C = 0x43;

    internal static string? TryRead(BrowserSnapshot snapshot, BrowserAdapter adapter, CancellationToken stop)
    {
        if (Interlocked.Exchange(ref _inUse, 1) != 0) return null;
        try
        {
            var timer = Stopwatch.StartNew();
            bool Safe() => !stop.IsCancellationRequested && timer.ElapsedMilliseconds < 850 && snapshot.StillActive();
            if (!Safe()) return null;
            var root = AutomationElement.FromHandle(snapshot.Window);
            var before = AutomationElement.FocusedElement;
            if (before == null || before.Current.IsPassword ||
                adapter.IsBrowserField(before, root, snapshot.ProcessId)) return null;
            while (Held() && Safe() && timer.ElapsedMilliseconds < 350) Thread.Sleep(12);
            if (Held() || !Safe() || !Chord(L)) return null;
            Thread.Sleep(35);
            uint lastInput = InputTime();

            var selected = AutomationElement.FocusedElement;
            if (selected == null || !selected.Current.HasKeyboardFocus ||
                !adapter.IsBrowserField(selected, root, snapshot.ProcessId)) return null;
            bool Untouched() => lastInput != 0 && lastInput == InputTime() && !Held() && Safe();
            try
            {
                if (!Untouched()) return null;
                // Some custom browser controls only expose a ValuePattern after Ctrl+L.
                if (selected.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern))
                {
                    string text = ((ValuePattern)pattern).Current.Value;
                    if (text.Length != 0)
                        return Untouched() && BrowserCapture.TryNormalize(text, out var url) ? url : null;
                }

                using var clipboard = ClipboardBackup.Take();
                if (clipboard == null || !selected.Current.HasKeyboardFocus || !Untouched() ||
                    !clipboard.Unchanged || !Chord(C)) return null;
                Thread.Sleep(15);
                lastInput = InputTime();
                // Once a copy was requested, finish the short restore attempt even
                // when the caller cancels. Never restore over a different owner.
                string? copied = clipboard.ReadAndRestore(snapshot.ProcessId, () => lastInput != 0 && lastInput == InputTime());
                return Untouched() && BrowserCapture.TryNormalize(copied, out var normalized) ? normalized : null;
            }
            finally
            {
                // Escape returns focus to the page in supported browsers. Do not
                // force a window to the foreground or try to navigate.
                if (Untouched() && selected.Current.HasKeyboardFocus && Untouched())
                    Send(Key(Escape), Key(Escape, true));
            }
        }
        finally { Interlocked.Exchange(ref _inUse, 0); }
    }

    private static bool Held()
    {
        // No other key or mouse button may be down, including a held hotkey.
        for (int key = 1; key < 255; key++)
            if (GetAsyncKeyState(key) < 0) return true;
        return false;
    }

    private static uint InputTime()
    {
        var state = new LastInput { Size = 8 };
        return GetLastInputInfo(ref state) ? state.Time : 0;
    }

    private static bool Chord(ushort key) => Send(Key(Ctrl), Key(key), Key(key, true), Key(Ctrl, true));
    private static bool Send(params Input[] keys) => SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) == keys.Length;
    private static Input Key(ushort key, bool up = false) => new() { Type = 1, Vk = key, Flags = up ? 2u : 0 };

    // 64-bit INPUT with the KEYBDINPUT union member.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(12)] public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput state);
}
