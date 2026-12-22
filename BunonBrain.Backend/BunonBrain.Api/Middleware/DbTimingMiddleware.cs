using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BunonBrain.Api.Middleware;

/// <summary>
/// Database work of one request: how many commands ran and how long they took.
/// Each command from the API to the Supabase pooler is a network round trip,
/// so the count is what makes a page slow or fast.
/// </summary>
public sealed class RequestDbStats
{
    private static readonly AsyncLocal<RequestDbStats?> CurrentStats = new();
    private int _commands;
    private long _ticks;

    public static RequestDbStats? Current => CurrentStats.Value;
    public int Commands => _commands;
    public double Milliseconds => TimeSpan.FromTicks(Interlocked.Read(ref _ticks)).TotalMilliseconds;

    public static RequestDbStats Begin() => CurrentStats.Value = new RequestDbStats();

    public void Add(TimeSpan duration)
    {
        Interlocked.Increment(ref _commands);
        Interlocked.Add(ref _ticks, duration.Ticks);
    }
}

/// <summary>Counts every command EF Core runs into the current request's <see cref="RequestDbStats"/>.</summary>
public sealed class DbCommandCounter : DbCommandInterceptor
{
    public static readonly DbCommandCounter Instance = new();

    private static void Count(CommandExecutedEventData e) => RequestDbStats.Current?.Add(e.Duration);

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    { Count(eventData); return result; }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    { Count(eventData); return ValueTask.FromResult(result); }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    { Count(eventData); return result; }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    { Count(eventData); return ValueTask.FromResult(result); }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    { Count(eventData); return result; }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    { Count(eventData); return ValueTask.FromResult(result); }
}

/// <summary>
/// Adds a <c>Server-Timing</c> header to every /api response:
/// <c>db;desc="N queries";dur=…, app;dur=…</c>. Browsers show it in the network
/// panel, so a slow page can be traced to the endpoint and its query count
/// without server logs. It carries no data, only counts and times.
/// </summary>
public sealed class DbTimingMiddleware
{
    private readonly RequestDelegate _next;

    public DbTimingMiddleware(RequestDelegate next) { _next = next; }

    public Task Invoke(HttpContext ctx)
    {
        if (!ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)) return _next(ctx);
        var stats = RequestDbStats.Begin();
        var clock = Stopwatch.StartNew();
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers.Append("Server-Timing",
                FormattableString.Invariant($"db;desc=\"{stats.Commands} queries\";dur={stats.Milliseconds:0.0}, app;dur={clock.Elapsed.TotalMilliseconds:0.0}"));
            return Task.CompletedTask;
        });
        return _next(ctx);
    }
}
