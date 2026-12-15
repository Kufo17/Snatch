using System;
using System.Linq;
using System.Threading.Tasks;
using Snatch.Configuration;
using Snatch.Downloads;
using Snatch.Updates;

namespace Snatch;

// Dispatcher-facing release operations. Media engine updates have a separate gate and status.
public partial class App
{
    private readonly AppUpdater _releases = new(Storage.Root);
    private Task? _releaseTask;
    private bool _installing;
    internal UpdateResult Release { get; private set; } = new(UpdateStatus.Idle);
    internal string? ReleaseAction { get; private set; }
    internal int? ReleaseProgress { get; private set; }

    internal void CheckForUpdates(bool manual) => RunReleaseAction("Checking",
        () => _releases.CheckAsync(manual, _shutdown.Token));

    internal void DownloadUpdate()
    {
        var progress = new Progress<double>(value =>
        {
            if (ReleaseAction != "Downloading") return;
            int percent = (int)Math.Clamp(value,0,100);
            if (ReleaseProgress == percent) return;
            ReleaseProgress = percent;
            _settings?.RefreshReleaseProgress();
        });
        RunReleaseAction("Downloading", () => _releases.DownloadAsync(progress, _shutdown.Token));
    }

    internal void InstallUpdate()
    {
        if (Release.Status != UpdateStatus.Ready || _closing || ReleaseAction != null) return;
        if (Updating || _jobs.Values.Any(entry => entry.State.Stage != JobStage.Failed))
        {
            _settings?.Notify("UpdateBusy");
            return;
        }
        _installing = true;
        RunReleaseAction("Verifying", async () =>
        {
            bool started = await _releases.LaunchAsync(_shutdown.Token);
            if (started) _ = Dispatcher.BeginInvoke(Quit);
            else _installing = false;
            return _releases.Current;
        });
    }

    private void RunReleaseAction(string action, Func<Task<UpdateResult>> operation)
    {
        if (_closing || ReleaseAction != null) return;
        ReleaseAction = action;
        ReleaseProgress = null;
        _settings?.RefreshRelease();
        _releaseTask = PerformAsync();

        async Task PerformAsync()
        {
            try { Release = await operation(); }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _installing = false;
                Storage.Record("Release", ex.HResult);
                Release = new(UpdateStatus.InvalidRelease);
            }
            finally
            {
                ReleaseAction = null;
                if (!_closing) _settings?.RefreshRelease();
            }
        }
    }
}
