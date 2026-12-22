using Microsoft.Extensions.DependencyInjection;

namespace BunonBrain.Infrastructure.Persistence;

/// <summary>
/// Runs independent read-only parts of one request side by side, each on its own
/// <see cref="BunonBrainDbContext"/> (so its own connection). Every query to the
/// Supabase pooler is a network round trip, so a dashboard that asks 27 questions
/// one after another waits for 27 trips; in lanes it waits for the longest part.
/// The same queries run either way, so the answers are the same.
///
/// At most <see cref="MaxLanes"/> extra connections are used at once across the
/// whole API, which keeps it inside its connection pool (and the pooler's limit);
/// a part that finds every lane busy waits for one. The lane's context is created
/// in the current async flow, so it uses the same database as the request
/// (production or the interactive demo).
/// </summary>
public sealed class ReadLanes
{
    public const int MaxLanes = 6;
    private static readonly SemaphoreSlim Gate = new(MaxLanes, MaxLanes);
    private static readonly AsyncLocal<bool> Held = new();
    private readonly IServiceScopeFactory _scopes;

    /// <summary>True while the current flow runs inside a lane (set for the lane's work and everything it awaits).</summary>
    public static bool InLane => Held.Value;

    public ReadLanes(IServiceScopeFactory scopes) { _scopes = scopes; }

    /// <summary>
    /// Starts the independent read-only parts of one answer. The first part runs on <paramref name="here"/>
    /// (the request's context), each later one on a lane of its own; with no lanes every part runs on
    /// <paramref name="here"/>, one at a time. While parts run, the caller doesn't use <paramref name="here"/>
    /// itself. Inside a lane (<see cref="InLane"/>) a later part takes another lane only if one is free at
    /// once, otherwise it runs on <paramref name="here"/> after the others: a flow that holds a lane never
    /// waits for another, so lanes can't deadlock. The same queries run either way, so the answers are the same.
    /// </summary>
    public static Parts Start(ReadLanes? lanes, BunonBrainDbContext here, CancellationToken ct) => new(lanes, here, ct);

    /// <summary>The parts of one answer (see <see cref="Start"/>). Use a new one for each round of parts.</summary>
    public sealed class Parts
    {
        private readonly ReadLanes? _lanes;
        private readonly BunonBrainDbContext _here;
        private readonly CancellationToken _ct;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _hereUsed;

        internal Parts(ReadLanes? lanes, BunonBrainDbContext here, CancellationToken ct) { _lanes = lanes; _here = here; _ct = ct; }

        public Task<T> Run<T>(Func<BunonBrainDbContext, Task<T>> work)
        {
            if (_lanes is null || !_hereUsed) { _hereUsed = true; return HereAsync(work); }
            if (!InLane) return _lanes.RunAsync(work, _ct);
            return _lanes.TryRunNow(work) ?? HereAsync(work);
        }

        private async Task<T> HereAsync<T>(Func<BunonBrainDbContext, Task<T>> work)
        {
            await _gate.WaitAsync(_ct);
            try { return await work(_here); }
            finally { _gate.Release(); }
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> on a fresh context, waiting for a free lane. Only for reads: nothing is
    /// saved. Not for a flow already inside a lane (it would wait while holding one): those use <see cref="Parts"/>.
    /// </summary>
    public async Task<T> RunAsync<T>(Func<BunonBrainDbContext, Task<T>> work, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        return await HeldAsync(work);
    }

    /// <summary>Runs <paramref name="work"/> on a lane only if one is free now; null when every lane is busy.</summary>
    internal Task<T>? TryRunNow<T>(Func<BunonBrainDbContext, Task<T>> work) => Gate.Wait(0) ? HeldAsync(work) : null;

    /// <summary>Runs the work on a fresh context in a lane already taken from the gate, and gives the lane back.</summary>
    private async Task<T> HeldAsync<T>(Func<BunonBrainDbContext, Task<T>> work)
    {
        try
        {
            Held.Value = true; // flows into the work only; the caller's flow keeps its own value
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
            return await work(db);
        }
        finally
        {
            Gate.Release();
        }
    }
}
