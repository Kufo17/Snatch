using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Snatch.Dependencies;

namespace Snatch.Downloads;

/// <summary>Bounded parallelism with a FIFO wait list. Only active jobs hold worker tasks.</summary>
public sealed class DownloadQueue : IAsyncDisposable
{
    private sealed class Job(DownloadRequest request)
    {
        public DownloadRequest Request { get; } = request;
        public CancellationTokenSource Stop { get; } = new();
        public Task? Worker { get; set; }
    }

    private readonly Dictionary<Guid, Job> _jobs = [];
    private readonly LinkedList<Job> _pending = [];
    private readonly object _gate = new();
    private readonly Func<DownloadRequest, Action<JobUpdate>, CancellationToken, Task> _execute;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private const int ParallelJobs = 3;
    private const int MaxRetries = 2;
    private int _active;
    private bool _closing;

    public event Action<JobUpdate>? Changed;

    public DownloadQueue(DependencyManager manager) : this(new DownloadPipeline(manager).RunAsync, Task.Delay) { }

    internal DownloadQueue(Func<DownloadRequest, Action<JobUpdate>, CancellationToken, Task> execute,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        _execute = execute;
        _delay = delay;
    }

    public Guid Enqueue(string url, MediaKind kind, DownloadOptions options)
    {
        var id = Guid.NewGuid();
        var job = new Job(new(id, url, kind, options));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            _jobs.Add(id, job);
            _pending.AddLast(job);
            Changed?.Invoke(job.Request.Status(JobStage.Queued));
            StartWaitingJobs();
        }
        return id;
    }

    private void StartWaitingJobs()
    {
        while (!_closing && _active < ParallelJobs && _pending.First is { } first)
        {
            var job = first.Value;
            _pending.RemoveFirst();
            _active++;
            job.Worker = Task.Run(() => RunAsync(job));
        }
    }

    public void Cancel(Guid id)
    {
        lock (_gate)
        {
            if (!_jobs.TryGetValue(id, out var job)) return;
            if (job.Worker != null)
                _ = job.Stop.CancelAsync();
            else
            {
                _pending.Remove(job);
                _jobs.Remove(id);
                job.Stop.Dispose();
                Changed?.Invoke(job.Request.Status(JobStage.Cancelled));
            }
        }
    }

    // Give explicit HTTP responses priority over the provider's surrounding error text.
    internal static DownloadError HttpFailure(int status) => status switch
    {
        401 or 403 or 407 or 451 => DownloadError.Restricted,
        429 => DownloadError.RateLimit,
        408 or 425 or 500 or 502 or 503 or 504 or >= 520 and <= 524 => DownloadError.Network,
        _ => DownloadError.Unavailable
    };

    internal static DownloadError Classify(Exception ex) => ex switch
    {
        DownloadFailure failure => failure.Error,
        HttpRequestException { StatusCode: { } status } => HttpFailure((int)status),
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError or
            HttpRequestError.UserAuthenticationError } => DownloadError.Restricted,
        HttpRequestException or TimeoutException or OperationCanceledException => DownloadError.Network,
        UnauthorizedAccessException => DownloadError.Permission,
        IOException io when (io.HResult & 0xffff) is 39 or 112 => DownloadError.DiskFull,
        IOException or ArgumentException or NotSupportedException => DownloadError.Destination,
        _ => DownloadError.Unknown
    };

    private async Task RunAsync(Job job)
    {
        var request = job.Request;
        var token = job.Stop.Token;
        string? name = null, saved = null;
        void Report(JobUpdate update)
        {
            name = update.FileName ?? name;
            saved = update.SavedPath ?? saved;
            Changed?.Invoke(update with { FileName = name });
        }
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    await _execute(request, Report, token);
                    break;
                }
                catch (Exception ex) when (attempt < MaxRetries && !token.IsCancellationRequested
                    && Classify(ex) is DownloadError.Network or DownloadError.RateLimit)
                {
                    Changed?.Invoke(request.Status(JobStage.Retrying,
                        (attempt + 1).ToString(CultureInfo.InvariantCulture)));
                    int seconds = Classify(ex) == DownloadError.RateLimit ? 10 : 1;
                    await _delay(TimeSpan.FromSeconds(Math.Min(60, seconds << attempt)), token);
                }
            }
            Report(request.Status(JobStage.Completed) with { SavedPath = saved });
        }
        catch (Exception ex)
        {
            Changed?.Invoke(token.IsCancellationRequested
                ? request.Status(JobStage.Cancelled)
                : new(request.Id, request.Kind, JobStage.Failed, Error: Classify(ex)));
        }
        finally
        {
            lock (_gate)
            {
                job.Stop.Dispose();
                _jobs.Remove(request.Id);
                _active--;
                StartWaitingJobs();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task[] workers;
        lock (_gate)
        {
            _closing = true;
            foreach (var id in _jobs.Keys.ToArray()) Cancel(id);
            workers = _jobs.Values.Select(job => job.Worker!).ToArray();
        }
        await Task.WhenAll(workers).ConfigureAwait(false);
    }
}
