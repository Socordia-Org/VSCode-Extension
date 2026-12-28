using System.Diagnostics;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

public sealed class DiagnosticsSource : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<DocumentUri, Job> _jobs = new();
    private readonly bool _logTimings = Environment.GetEnvironmentVariable("SOCORDIA_LSP_DIAGNOSTIC_TIMINGS") == "1";
    private bool _disposed;

    public void Schedule(DocumentUri uri, TimeSpan delay, Func<CancellationToken, List<Diagnostic>> analyze,
        Action<List<Diagnostic>>? publish)
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            RemoveJob(uri);
            var job = new Job();
            _jobs[uri] = job;
            _ = Task.Run(() => AnalyzeAsync(uri, job, delay, analyze, publish));
        }
    }

    public void Store(DocumentUri uri, List<Diagnostic> diagnostics)
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            RemoveJob(uri);
            var job = new Job { Finished = true };
            job.Result.SetResult(diagnostics);
            job.Cancellation.Dispose();
            _jobs[uri] = job;
        }
    }

    public void Forget(DocumentUri uri)
    {
        lock (_gate)
            RemoveJob(uri);
    }

    public async Task<List<Diagnostic>> DiagnosticsForAsync(DocumentUri uri, CancellationToken cancellationToken)
    {
        for (;;)
        {
            Job? job;
            lock (_gate)
                job = _jobs.GetValueOrDefault(uri);

            if (job is null)
                return [];

            var items = await job.Result.Task.WaitAsync(cancellationToken);
            lock (_gate)
            {
                if (_jobs.GetValueOrDefault(uri) == job)
                    return items;
            }
        }
    }

    private async Task AnalyzeAsync(DocumentUri uri, Job job, TimeSpan delay,
        Func<CancellationToken, List<Diagnostic>> analyze, Action<List<Diagnostic>>? publish)
    {
        var token = job.Cancellation.Token;
        try
        {
            await Task.Delay(delay, token);
            token.ThrowIfCancellationRequested();
            var started = Stopwatch.GetTimestamp();
            var items = analyze(token);
            if (_logTimings)
                Console.Error.WriteLine($"Socordia diagnostics: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms ({items.Count} items)");

            lock (_gate)
            {
                if (_jobs.GetValueOrDefault(uri) == job)
                {
                    publish?.Invoke(items);
                    job.Result.TrySetResult(items);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Analyzing '{uri}' failed: {exception}");
        }
        finally
        {
            lock (_gate)
            {
                job.Result.TrySetResult([]);
                job.Cancellation.Dispose();
                job.Finished = true;
            }
        }
    }

    private void RemoveJob(DocumentUri uri)
    {
        if (_jobs.Remove(uri, out var job) && !job.Finished)
        {
            job.Cancellation.Cancel();
            job.Result.TrySetResult([]);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var uri in _jobs.Keys.ToArray())
                RemoveJob(uri);
        }
    }

    private sealed class Job
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public TaskCompletionSource<List<Diagnostic>> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Finished { get; set; }
    }
}