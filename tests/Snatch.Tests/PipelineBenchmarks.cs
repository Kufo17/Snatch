using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;
using Snatch.Downloads;

namespace Snatch.Tests;

// Explicit integration test only. Never include the user's browser or download directory in a benchmark.
internal static class PipelineBenchmarks
{
    internal static async Task<int> Run(string engines)
    {
        if (!File.Exists(Path.Combine(engines, "active.json")))
            throw new ArgumentException("Use a test cache containing verified Snatch media tools.");
        var manager = new DependencyManager(engines);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var token = cancel.Token;
        var timer = Stopwatch.StartNew();
        await manager.EnsureAsync(null, token);
        Console.WriteLine($"Verified media tools in {timer.Elapsed.TotalMilliseconds:0.0} ms");
        var phases = Enum.GetValues<PipelinePhase>();
        Console.WriteLine($"Source\tTotal ms\t{string.Join('\t', phases)}");
        foreach (string fixture in new[] { "demo.mp4", "equal.mpd", "vp9.mpd" })
        {
            var dir = Directory.CreateTempSubdirectory("Snatch-profile-");
            try
            {
                PipelineProfile? result = null;
                var pipeline = new DownloadPipeline(manager, p => result = p);
                var request = new DownloadRequest(Guid.NewGuid(), "http://127.0.0.1:47329/" + fixture,
                    MediaKind.Video, new() { Folder = dir.FullName });
                timer.Restart();
                await pipeline.RunAsync(request, _ => { }, token);
                timer.Stop();
                if (result == null || dir.GetFiles("*.mp4") is not [{ Length: > 0 }]) return 1;
                var times = phases.Select(phase => result[phase].TotalMilliseconds.ToString("0.0"));
                Console.WriteLine($"{fixture}\t{timer.Elapsed.TotalMilliseconds:0.0}\t{string.Join('\t', times)}");
                bool adaptive = fixture.EndsWith(".mpd", StringComparison.Ordinal);
                if ((result[PipelinePhase.Merging] > TimeSpan.Zero) != adaptive ||
                    (result[PipelinePhase.Converting] > TimeSpan.Zero) != (fixture == "vp9.mpd"))
                    throw new Exception("Unexpected trial result. Check the selected codecs and reported phases.");
            }
            finally { dir.Delete(true); }
        }
        return 0;
    }
}
