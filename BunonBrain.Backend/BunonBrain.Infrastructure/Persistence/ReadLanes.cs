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
    private readonly IServiceScopeFactory _scopes;

    public ReadLanes(IServiceScopeFactory scopes) { _scopes = scopes; }

    /// <summary>Runs <paramref name="work"/> on a fresh context. Only for reads: nothing is saved.</summary>
    public async Task<T> RunAsync<T>(Func<BunonBrainDbContext, Task<T>> work, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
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
