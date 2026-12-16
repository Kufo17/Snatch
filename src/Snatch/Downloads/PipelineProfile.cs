using System;
using System.Diagnostics;

namespace Snatch.Downloads;

internal enum PipelinePhase
{
    Preparing, Extracting, Downloading, Merging, Probing, SelectingEncoder, Converting, Finalizing
}

// Only a benchmark observer enables timing. A profile contains no links, paths, titles or process output.
// Each transfer has a single writer. Repeated stages (e.g. verification probes) accumulate.
internal sealed class PipelineProfile(Action<PipelineProfile> completed) : IDisposable
{
    private readonly TimeSpan[] _elapsed = new TimeSpan[Enum.GetValues<PipelinePhase>().Length];
    private long _start = Stopwatch.GetTimestamp();
    private PipelinePhase _phase = PipelinePhase.Preparing;
    public TimeSpan this[PipelinePhase phase] => _elapsed[(int)phase];

    public void Switch(PipelinePhase phase)
    {
        if (_phase == phase) return;
        Record();
        _phase = phase;
    }

    private void Record()
    {
        long now = Stopwatch.GetTimestamp();
        _elapsed[(int)_phase] += Stopwatch.GetElapsedTime(_start, now);
        _start = now;
    }

    public void Dispose()
    {
        Record();
        completed(this);
    }
}
