using System.Collections.Concurrent;
using System.Threading.Channels;
using BunonBrain.Application.Access;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BunonBrain.Infrastructure.ExcelAi.Runtime;

/// <summary>A run to execute, with the access of the person who asked (the assistant acts as them, XL-03).</summary>
/// <param name="TraceId">The request that asked: every log line of the run carries it (correlation across API, worker and model calls).</param>
public sealed record ExcelAiRunWork(Guid RunId, AccessContext Caller, string? TraceId = null);

/// <summary>
/// The bounded queue of runs waiting for the worker (section 18: bounded queues with back-pressure).
/// When it is full, new questions are refused with 503 instead of piling up.
/// </summary>
public sealed class ExcelAiRunQueue
{
    public const int Capacity = 64;
    private readonly Channel<ExcelAiRunWork> _channel = Channel.CreateBounded<ExcelAiRunWork>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.Wait, SingleReader = false, SingleWriter = false,
    });

    public bool TryEnqueue(ExcelAiRunWork work) => _channel.Writer.TryWrite(work);
    public ChannelReader<ExcelAiRunWork> Reader => _channel.Reader;
    public int Count => _channel.Reader.Count;
}

/// <summary>
/// In-process signals of running runs: the Stop button (cancels the model call in flight at once)
/// and "something changed" pulses that wake the event streams. Losing a pulse only delays a stream
/// until its next poll; the database stays the source of truth.
/// </summary>
public sealed class ExcelAiRunRegistry
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _cancel = new();
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> _waiters = new();

    public CancellationToken Register(Guid runId) => _cancel.GetOrAdd(runId, _ => new CancellationTokenSource()).Token;

    /// <summary>Stops the run if it runs in this process. True when it did.</summary>
    public bool Cancel(Guid runId)
    {
        if (!_cancel.TryGetValue(runId, out var cts)) return false;
        try { cts.Cancel(); } catch (ObjectDisposedException) { return false; }
        return true;
    }

    public void Done(Guid runId)
    {
        if (_cancel.TryRemove(runId, out var cts)) cts.Dispose();
        Pulse(runId);
    }

    public void Pulse(Guid runId)
    {
        if (_waiters.TryRemove(runId, out var tcs)) tcs.TrySetResult();
    }

    /// <summary>Waits for the next pulse of the run, at most <paramref name="max"/>.</summary>
    public async Task WaitAsync(Guid runId, TimeSpan max, CancellationToken ct)
    {
        var tcs = _waiters.GetOrAdd(runId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        await Task.WhenAny(tcs.Task, Task.Delay(max, ct));
        ct.ThrowIfCancellationRequested();
    }
}

/// <summary>
/// Executes queued runs in the background (a few at a time), so a closed browser tab doesn't stop
/// an analysis and the API stays responsive. Runs left QUEUED or RUNNING by a restart are marked
/// FAILED (<c>interrupted</c>) once they are older than the run time limit.
/// </summary>
public sealed class ExcelAiRunWorker : BackgroundService
{
    public const int Parallel = 4;
    private static readonly TimeSpan RecoveryEvery = TimeSpan.FromMinutes(5);
    private readonly ExcelAiRunQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ExcelAiRunWorker> _log;

    public ExcelAiRunWorker(ExcelAiRunQueue queue, IServiceScopeFactory scopes, ILogger<ExcelAiRunWorker> log)
    {
        _queue = queue; _scopes = scopes; _log = log;
    }

    protected override Task ExecuteAsync(CancellationToken stop) =>
        Task.WhenAll(Enumerable.Range(0, Parallel).Select(_ => ConsumeAsync(stop)).Append(RecoverLoopAsync(stop)));

    private async Task ConsumeAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var work in _queue.Reader.ReadAllAsync(stop))
            {
                try
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    using var logScope = _log.BeginScope(new Dictionary<string, object?> { ["ExcelAiRunId"] = work.RunId, ["TraceId"] = work.TraceId });
                    await scope.ServiceProvider.GetRequiredService<ExcelAiAgentRuntime>().ExecuteAsync(work.RunId, work.Caller, stop);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
                catch (Exception ex) { _log.LogError(ex, "Excel AI run {RunId} crashed.", work.RunId); }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    private async Task RecoverLoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
                var n = await RecoverAsync(db, DateTimeOffset.UtcNow, stop);
                if (n > 0) _log.LogWarning("Marked {Count} interrupted Excel AI run(s) as failed.", n);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) { _log.LogWarning(ex, "Excel AI run recovery failed; retrying later."); }
            try { await Task.Delay(RecoveryEvery, stop); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Runs still open long after the time limit were lost (restart, crash): mark them FAILED.</summary>
    public static Task<int> RecoverAsync(BunonBrainDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var before = now - ExcelAiAgentRuntime.RunTimeLimit - TimeSpan.FromMinutes(2);
        return db.ExcelAiRuns.Where(r => (r.Status == "QUEUED" || r.Status == "RUNNING") && r.StartedAt < before)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "FAILED").SetProperty(r => r.ErrorCode, "interrupted").SetProperty(r => r.EndedAt, now), ct);
    }
}
