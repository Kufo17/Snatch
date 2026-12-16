using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Downloads;

namespace Snatch.Tests;

internal static class ProcessingTests
{
    private static void Check(bool value, string description)
    {
        if (!value) throw new InvalidOperationException(description);
    }

    internal static async Task Run()
    {
        var input = new MediaProbe("matroska,webm", "", new(0, "h264", 1920, 1080, "yuv420p"),
            new(1, "aac", 128000, 48000, 2), null, 2, 120);
        var args = MediaNormalizer.Arguments("media.mkv", "ready.mp4", ".mp4", input, VideoEncoder.Nvenc);
        Check(args.Count(a => a == "copy") == 2 && !args.Contains("+faststart") && !args.Contains("h264_nvenc"),
            "Remux both tracks without re-encoding or a second full pass.");
        var mp4 = input with { Format = "mov,mp4,m4a,3gp,3g2,mj2", Brand = "iso4" };
        Check(MediaNormalizer.Matches(mp4, ".mp4", mp4), "Skip compatible MP4.");
        Check(!MediaNormalizer.Matches(mp4 with { Brand = "qt  " }, ".mp4", mp4), "MOV requires remux.");
        Check(!MediaNormalizer.Matches(mp4 with { StreamCount = 3 }, ".mp4", mp4), "Preserve stream validation.");
        var small = input with { Video = new(0, "vp9", 320, 240, "yuv420p"), Duration = 1 };
        Check(!MediaNormalizer.WorthHardwareStartup(small) && MediaNormalizer.WorthHardwareStartup(input),
            "Tiny clips avoid driver initialization.");
        var progress = new ConversionProgress(100);
        Check(progress.Read("out_time_us=20000000") == null, "Wait for a complete FFmpeg update.");
        progress.Read("speed= 2.5x");
        Check(progress.Read("progress=continue") is { Percent: 20, Remaining.TotalSeconds: 32 },
            "ETA derives from measured media throughput.");
        progress.Read("out_time_us=10000000");
        Check(progress.Read("progress=continue") == null, "No backwards progress.");
        progress.Read("out_time_us=50000000");
        progress.Read("speed=N/A");
        Check(progress.Read("progress=continue") is { Percent: 50, Remaining: null }, "Do not use a stale speed.");
        progress.Read("out_time_us=102000000");
        Check(progress.Read("progress=end") is { Percent: 99, Remaining: null }, "Reserve completion for verified output.");
        var unknown = new ConversionProgress(0);
        unknown.Read("out_time_us=50000000");
        Check(unknown.Read("progress=end") == null, "No made-up progress for unknown durations.");

        var runs = new List<VideoEncoder>();
        int failed = 0;
        await MediaNormalizer.RunWithFallbackAsync(VideoEncoder.Nvenc, e =>
        {
            runs.Add(e);
            return e == VideoEncoder.Software ? Task.CompletedTask :
                Task.FromException(new DownloadFailure(DownloadError.Processing));
        }, _ => failed++, CancellationToken.None);
        Check(runs is [VideoEncoder.Nvenc, VideoEncoder.Software] && failed == 1, "Recover once from a driver failure.");
        foreach (var reason in new[] { DownloadError.DiskFull, DownloadError.Permission, DownloadError.Destination })
        {
            try
            {
                await MediaNormalizer.RunWithFallbackAsync(VideoEncoder.Amf,
                    _ => throw new DownloadFailure(reason), _ => failed++, CancellationToken.None);
                throw new Exception("Unexpected success.");
            }
            catch (DownloadFailure e) when (e.Error == reason) { }
        }
        try
        {
            await MediaNormalizer.RunWithFallbackAsync(VideoEncoder.QuickSync,
                _ => throw new OperationCanceledException(), _ => failed++, new CancellationToken(true));
            throw new Exception("Ignored cancellation.");
        }
        catch (OperationCanceledException) { }
        Check(failed == 1, "Cancellation and destination errors never trigger an encoder retry.");

        PipelineProfile? finished = null;
        using (var profile = new PipelineProfile(p => finished = p))
        {
            profile.Switch(PipelinePhase.Probing);
            await Task.Delay(5);
            profile.Switch(PipelinePhase.Converting);
            await Task.Delay(5);
            profile.Switch(PipelinePhase.Probing);
            profile.Switch(PipelinePhase.Finalizing);
        }
        Check(finished != null && finished[PipelinePhase.Probing] > TimeSpan.Zero &&
            finished[PipelinePhase.Converting] > TimeSpan.Zero && finished[PipelinePhase.Merging] == TimeSpan.Zero,
            "Only active stages record elapsed time, repeated phases accumulate.");
    }
}
