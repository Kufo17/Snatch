using System;
using System.Windows.Threading;
using Snatch.Downloads;

namespace Snatch.UI;

internal sealed class TemplateAutosave
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly Action<string?> _commit;
    private string? _pending;

    internal TemplateAutosave(Action<string?> commit)
    {
        _commit = commit;
        _timer.Tick += (_, _) => Flush();
    }

    internal void Edit(string text)
    {
        _timer.Stop();
        _pending = text;
        _timer.Start();
    }

    internal void Flush()
    {
        _timer.Stop();
        if (_pending is not { } text) return;
        _pending = null;
        _commit(FileNaming.NormalizeTemplate(text));
    }
}
