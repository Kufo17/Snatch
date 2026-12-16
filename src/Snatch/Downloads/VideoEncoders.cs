using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Snatch.Downloads;

internal enum VideoEncoder { Software, Nvenc, Amf, QuickSync }

internal static class VideoEncoders
{
    // Engine updates install the verified binary in a new directory.
    private static readonly ConcurrentDictionary<string, Availability> Engines = new(StringComparer.OrdinalIgnoreCase);

    internal static Task<VideoEncoder> SelectAsync(Transfer transfer, VideoTrack video, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (video.Compatible || video.Width % 2 != 0 || video.Height % 2 != 0)
            return Task.FromResult(VideoEncoder.Software);
        var cache = Engines.GetOrAdd(transfer.Tools.Ffmpeg, _ => new());
        return cache.SelectAsync((encoder, ct) => ProbeAsync(transfer, encoder, ct), token);
    }

    internal static void Failed(Transfer transfer, VideoEncoder encoder)
    {
        if (encoder != VideoEncoder.Software && Engines.TryGetValue(transfer.Tools.Ffmpeg, out var cache))
            cache.Failed(encoder);
    }

    internal sealed class Availability
    {
        private static readonly VideoEncoder[] Candidates = [VideoEncoder.Nvenc, VideoEncoder.Amf, VideoEncoder.QuickSync];
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly Dictionary<VideoEncoder, long> _retryAfter = [];
        private readonly Func<long> _now;
        private VideoEncoder? _working;

        internal Availability(Func<long>? now = null) => _now = now ?? (() => Environment.TickCount64);

        internal void Failed(VideoEncoder encoder)
        {
            lock (_retryAfter)
            {
                if (_working == encoder) _working = null;
                _retryAfter[encoder] = _now() + 300_000;
            }
        }

        internal async Task<VideoEncoder> SelectAsync(Func<VideoEncoder, CancellationToken, Task<bool>> probe,
            CancellationToken token)
        {
            // Only one probe at a time. Cancelling a job must never cancel another job's probe.
            await _gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                lock (_retryAfter)
                    if (_working is { } verified) return verified;
                foreach (var encoder in Candidates)
                {
                    token.ThrowIfCancellationRequested();
                    lock (_retryAfter)
                        if (_retryAfter.TryGetValue(encoder, out var retry) && _now() < retry) continue;

                    bool usable = await probe(encoder, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (!usable) { Failed(encoder); continue; }
                    lock (_retryAfter)
                    {
                        // Another job may have reported a driver failure while this probe ran.
                        if (_retryAfter.TryGetValue(encoder, out var retry) && _now() < retry) continue;
                        _working = encoder;
                        return encoder;
                    }
                }
                return VideoEncoder.Software;
            }
            finally { _gate.Release(); }
        }
    }

    internal static async Task<bool> ProbeAsync(Transfer transfer, VideoEncoder encoder, CancellationToken token)
    {
        // Exercise the driver and encoder with a fixed local signal. No user media, files or network.
        bool encoded = false;
        try
        {
            await ProcessRunner.RunAsync(transfer.Tools.Ffmpeg, [
                "-nostdin", "-hide_banner", "-loglevel", "error", "-nostats", "-xerror", "-abort_on", "empty_output",
                "-protocol_whitelist", "file", "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=30:duration=0.2",
                "-frames:v", "4", .. Arguments(encoder, new(0, "rawvideo", 320, 240, "yuv420p"), 1),
                "-progress", "pipe:1", "-f", "null", "-"
            ], transfer.Directory, line => encoded |= line == "frame=4", TimeSpan.FromSeconds(6),
                token, DownloadError.Processing).ConfigureAwait(false);
            return encoded;
        }
        catch (Exception ex) when (ex is DownloadFailure or IOException or TimeoutException)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
    }

    internal static int SoftwareThreads(int processors, int activeEncodes)
    {
        // Leave headroom for decoding, audio and the desktop. Split the remaining budget across jobs.
        int budget = processors - Math.Max(1, processors / 5);
        return Math.Clamp(budget / Math.Max(1, activeEncodes), 1, 24);
    }

    internal static string[] Arguments(VideoEncoder encoder, VideoTrack video, int activeEncodes)
    {
        bool odd = video.Width % 2 != 0 || video.Height % 2 != 0;
        if (odd) encoder = VideoEncoder.Software;
        string[] codec = encoder switch
        {
            VideoEncoder.Nvenc => ["-c:v", "h264_nvenc", "-preset", "p4", "-tune", "hq",
                "-rc", "vbr", "-cq", "20", "-b:v", "0"],
            VideoEncoder.Amf => ["-c:v", "h264_amf", "-usage", "transcoding", "-quality", "quality",
                "-rc", "cqp", "-qp_i", "17", "-qp_p", "18", "-qp_b", "20"],
            VideoEncoder.QuickSync => ["-init_hw_device", "qsv:hw_any", "-c:v", "h264_qsv",
                "-preset", "medium", "-global_quality", "18"],
            _ => ["-c:v", "libx264", "-preset", "veryfast", "-crf", "17", "-threads:v",
                SoftwareThreads(Environment.ProcessorCount, activeEncodes).ToString(CultureInfo.InvariantCulture)]
        };
        string pixels = odd ? "yuv444p" : encoder == VideoEncoder.QuickSync ? "nv12" : "yuv420p";
        return [.. codec, "-pix_fmt", pixels, "-fps_mode", "passthrough"];
    }
}
