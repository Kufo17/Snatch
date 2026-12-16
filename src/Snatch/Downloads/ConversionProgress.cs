using System;
using System.Globalization;

namespace Snatch.Downloads;

// FFmpeg writes groups of key=value lines. Pair each timestamp with the speed in the same group.
internal sealed class ConversionProgress(double duration)
{
    private double _position, _speed, _last;
    private static bool Number(ReadOnlySpan<char> text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value) && value > 0;

    internal (double Percent, TimeSpan? Remaining)? Read(string line)
    {
        if (!double.IsFinite(duration) || duration <= 0) return null;
        if (line.StartsWith("out_time_us=", StringComparison.Ordinal))
            _position = Number(line.AsSpan(12), out double micros) ? micros / 1_000_000 : 0;
        else if (line.StartsWith("speed=", StringComparison.Ordinal))
            _speed = Number(line.AsSpan(6).Trim().TrimEnd('x'), out double speed) ? speed : 0;
        else if (line is "progress=continue" or "progress=end")
        {
            double position = _position, rate = _speed;
            _position = _speed = 0;
            if (position <= _last) return null;
            _last = position;
            // Reserve completion for output verification and the final file move.
            double percent = Math.Min(99, position / duration * 100);
            double seconds = (duration - position) / rate;
            TimeSpan? remaining = rate > 0 && seconds is > 0 and <= 864000 && line != "progress=end"
                ? TimeSpan.FromSeconds(Math.Ceiling(seconds)) : null;
            return (percent, remaining);
        }
        return null;
    }
}
