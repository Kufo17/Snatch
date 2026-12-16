using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Downloads;

namespace Snatch.Tests;

public static class EncoderTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static string Option(string[] arguments, string flag)
    {
        int i = Array.IndexOf(arguments, flag);
        return i >= 0 ? arguments[i + 1] : "";
    }

    public static async Task Run()
    {
        var video = new VideoTrack(0, "vp9", 1920, 1080, "yuv420p");
        foreach (var (encoder, name) in new[]
        {
            (VideoEncoder.Software, "libx264"), (VideoEncoder.Nvenc, "h264_nvenc"),
            (VideoEncoder.Amf, "h264_amf"), (VideoEncoder.QuickSync, "h264_qsv")
        })
        {
            var args = VideoEncoders.Arguments(encoder, video, 1);
            Check(Option(args, "-c:v") == name, "Expected H.264 encoder.");
            Check(Option(args, "-fps_mode") == "passthrough" && !args.Contains("-s") && !args.Contains("-r"),
                "Preserve source dimensions and timestamps.");
            Check(Option(args, "-pix_fmt") == (encoder == VideoEncoder.QuickSync ? "nv12" : "yuv420p"),
                "8-bit 4:2:0 compatibility.");
            Check(encoder switch
            {
                VideoEncoder.Nvenc => Option(args, "-rc") == "vbr" && Option(args, "-cq") != "" && Option(args, "-b:v") == "0",
                VideoEncoder.Amf => Option(args, "-rc") == "cqp" && Option(args, "-qp_p") != "",
                VideoEncoder.QuickSync => Option(args, "-init_hw_device") == "qsv:hw_any" && Option(args, "-global_quality") != "",
                _ => Option(args, "-crf") == "17" && Option(args, "-threads:v") != ""
            }, "Quality-targeted encoding without an unintended bitrate cap.");
            var odd = VideoEncoders.Arguments(encoder, video with { Width = 1279 }, 1);
            Check(Option(odd, "-c:v") == "libx264" && Option(odd, "-pix_fmt") == "yuv444p",
                "Odd dimensions must not be resized.");
        }
        Check(VideoEncoders.SoftwareThreads(1, 3) == 1 && VideoEncoders.SoftwareThreads(16, 1) > 4
            && VideoEncoders.SoftwareThreads(16, 2) < VideoEncoders.SoftwareThreads(16, 1)
            && VideoEncoders.SoftwareThreads(16, 3) < VideoEncoders.SoftwareThreads(16, 2),
            "Software thread budget accounts for contention.");

        int attempts = 0;
        long now = 123;
        var cache = new VideoEncoders.Availability(() => now);
        Task<bool> Unavailable(VideoEncoder _, CancellationToken token)
        {
            attempts++;
            return Task.FromResult(false);
        }
        Check(await cache.SelectAsync(Unavailable, default) == VideoEncoder.Software && attempts == 3,
            "No working driver uses software.");
        Check(await cache.SelectAsync(Unavailable, default) == VideoEncoder.Software && attempts == 3,
            "Skip repeated failed probes.");
        now += 300_001;
        Check(await cache.SelectAsync((encoder, _) => Task.FromResult(encoder == VideoEncoder.Amf), default)
            == VideoEncoder.Amf, "Retry unavailable devices after cooldown.");
        Check(await cache.SelectAsync(Unavailable, default) == VideoEncoder.Amf && attempts == 3,
            "Cache a working driver.");
        cache.Failed(VideoEncoder.Amf);
        Check(await cache.SelectAsync((_, _) => Task.FromResult(true), default) == VideoEncoder.QuickSync,
            "Do not reuse a driver after real encoding fails.");

        var concurrent = new VideoEncoders.Availability();
        var wait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        Task<bool> Probe(VideoEncoder _, CancellationToken token)
        {
            Interlocked.Increment(ref calls);
            return wait.Task.WaitAsync(token);
        }
        var first = concurrent.SelectAsync(Probe, default);
        var second = concurrent.SelectAsync(Probe, default);
        using var cancel = new CancellationTokenSource();
        var third = concurrent.SelectAsync(Probe, cancel.Token);
        cancel.Cancel();
        try
        {
            await third.WaitAsync(TimeSpan.FromSeconds(2));
            throw new InvalidOperationException("Cancelled probe waiter must stop.");
        }
        catch (OperationCanceledException) { }
        wait.SetResult(true);
        Check(await first == VideoEncoder.Nvenc && await second == VideoEncoder.Nvenc && calls == 1,
            "Concurrent jobs share one successful probe.");

        var interrupted = new VideoEncoders.Availability();
        using var owner = new CancellationTokenSource();
        try
        {
            await interrupted.SelectAsync((_, token) =>
            {
                owner.Cancel();
                return Task.FromCanceled<bool>(token);
            }, owner.Token);
            throw new InvalidOperationException("Cancellation of probe owner must propagate.");
        }
        catch (OperationCanceledException) { }
        Check(await interrupted.SelectAsync((_, _) => Task.FromResult(true), default) == VideoEncoder.Nvenc,
            "An interrupted probe must leave no failed entry.");

        var lateFailure = new VideoEncoders.Availability();
        var next = await lateFailure.SelectAsync((candidate, _) =>
        {
            if (candidate == VideoEncoder.Nvenc) lateFailure.Failed(candidate);
            return Task.FromResult(true);
        }, default);
        Check(next == VideoEncoder.Amf, "A probe cannot override a concurrent driver failure.");
    }
}
