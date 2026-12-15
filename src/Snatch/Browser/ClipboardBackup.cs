using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Snatch.Browser;

// Only handle an empty clipboard or ordinary Unicode text. Skip files, images,
// rich text and private formats instead of serializing foreign clipboard objects.
internal sealed class ClipboardBackup : IDisposable
{
    private const uint UnicodeText = 13;
    private readonly nint _window;
    private readonly uint _sequence;
    private nint _saved;

    private ClipboardBackup(nint window, uint sequence, nint saved)
    {
        _window = window;
        _sequence = sequence;
        _saved = saved;
    }

    public bool Unchanged => _sequence == GetClipboardSequenceNumber();

    public static ClipboardBackup? Take()
    {
        // An owning HWND is required for EmptyClipboard + SetClipboardData.
        nint window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, -3, 0, 0, 0);
        if (window == 0) return null;
        bool keep = false;
        try
        {
            if (!OpenClipboard(window)) return null;
            try
            {
                uint seq = GetClipboardSequenceNumber();
                int count = CountClipboardFormats();
                if (count is < 0 or > 4 || seq == 0) return null;
                bool hasText = false;
                uint format = 0;
                for (int index = 0; index < count; index++)
                {
                    format = EnumClipboardFormats(format);
                    if (format is not (1 or 7 or UnicodeText or 16)) return null;
                    hasText |= format == UnicodeText;
                }
                if (!hasText && count != 0) return null;
                nint saved = hasText ? DuplicateText() : 0;
                if (hasText && saved == 0) return null;
                keep = true;
                return new ClipboardBackup(window, seq, saved);
            }
            finally { CloseClipboard(); }
        }
        finally { if (!keep) DestroyWindow(window); }
    }

    public string? ReadAndRestore(int browserPid, Func<bool> noNewInput)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 300)
        {
            uint seq = GetClipboardSequenceNumber();
            if (seq == _sequence || !OpenClipboard(_window)) { Thread.Sleep(8); continue; }
            try
            {
                var owner = GetClipboardOwner();
                if (!noNewInput() || owner == 0 || BrowserCapture.GetWindowThreadProcessId(owner, out int pid) == 0 ||
                    !MayRestore(_sequence, seq, GetClipboardSequenceNumber(), browserPid, pid))
                    return null;
                string? text = ReadText();
                // Keep the clipboard locked from the sequence check through the
                // restore so a newer copy cannot slip between check and write.
                if (GetClipboardSequenceNumber() == seq && EmptyClipboard() && _saved != 0 &&
                    SetClipboardData(UnicodeText, _saved) != 0)
                    _saved = 0; // Win32 now owns the memory.
                return text;
            }
            finally { CloseClipboard(); }
        }
        return null;
    }

    internal static bool MayRestore(uint original, uint expected, uint observed, int browser, int owner) =>
        expected != 0 && expected != original && expected == observed && browser == owner && browser > 0;

    private static nint DuplicateText()
    {
        nint data = GetClipboardData(UnicodeText);
        nuint bytes = GlobalSize(data);
        if (bytes is < 2 or > 1048576) return 0;
        nint src = GlobalLock(data);
        if (src == 0) return 0;
        try
        {
            nint copy = GlobalAlloc(2, bytes);
            if (copy == 0) return 0;
            nint dest = GlobalLock(copy);
            if (dest == 0) { GlobalFree(copy); return 0; }
            RtlMoveMemory(dest, src, bytes);
            GlobalUnlock(copy);
            return copy;
        }
        finally { GlobalUnlock(data); }
    }

    private static string? ReadText()
    {
        nint data = GetClipboardData(UnicodeText);
        nuint bytes = GlobalSize(data);
        if (bytes is < 2 or > 32768) return null;
        nint ptr = GlobalLock(data);
        if (ptr == 0) return null;
        try
        {
            string text = Marshal.PtrToStringUni(ptr, (int)bytes / 2);
            int end = text.IndexOf('\0');
            return end >= 0 ? text[..end] : null;
        }
        finally { GlobalUnlock(data); }
    }

    public void Dispose()
    {
        if (_saved != 0) GlobalFree(_saved);
        DestroyWindow(_window);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern int CountClipboardFormats();
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint data);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint data);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint data);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint data);
    [DllImport("kernel32.dll")] private static extern void RtlMoveMemory(nint dest, nint source, nuint size);
}
