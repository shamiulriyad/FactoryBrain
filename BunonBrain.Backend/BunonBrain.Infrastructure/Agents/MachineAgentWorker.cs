using System.Collections.Concurrent;
using BunonBrain.Application.Abstractions;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Agents;
using BunonBrain.Application.Monitoring;
using BunonBrain.Infrastructure.Iot;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Agents;

/// <summary>
/// Starts the maintenance agent when a machine's sensors raise an alert, with
/// nobody clicking. Bounded: one run per alert, a pause per machine, a daily
/// limit over all companies, and alerts older than ten minutes are left alone.
/// The agent only advises: its insight waits in Approvals for a person.
/// Registered only with <c>AGENT_AUTO_RUN_ENABLED=true</c>.
/// </summary>
public sealed class MachineAgentWorker : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    public const string ActorEmail = "system:machine-agent";
    private const int MaxAttempts = 3;

    private readonly IServiceScopeFactory _scopes;
    private readonly MachineAgentOptions _options;
    private readonly ILogger<MachineAgentWorker> _log;
    /// <summary>Tries per alert, so an answer that can't be had is not asked for again and again.</summary>
    private readonly ConcurrentDictionary<Guid, (int Tries, DateTimeOffset At)> _tried = new();

    public MachineAgentWorker(IServiceScopeFactory scopes, MachineAgentOptions options, ILogger<MachineAgentWorker> log)
    {
        _scopes = scopes; _options = options; _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { await RunOnceAsync(DateTimeOffset.UtcNow, stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    _log.LogWarning(ex, "Machine agent check failed; retrying in {Interval}.", Interval);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <summary>Look at the newest alerts once. Returns how many insights were stored.</summary>
    /// <param name="onlyFactory">Limits the pass to one company (tests share one database).</param>
    internal async Task<int> RunOnceAsync(DateTimeOffset now, CancellationToken ct, Guid? onlyFactory = null)
    {
        foreach (var old in _tried.Where(t => now - t.Value.At > MachineAgentRules.MaxAlertAge * 2).Select(t => t.Key).ToList()) _tried.TryRemove(old, out _);

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
        var since = now - MachineAgentRules.MaxAlertAge;
        var events = await db.MonitoringEvents.AsNoTracking()
            .Where(e => e.EventType == MonitoringEventTypes.MachineCondition && e.OccurredAt >= since && e.MachineId != null
                && (onlyFactory == null || e.FactoryId == onlyFactory))
            .OrderByDescending(e => e.OccurredAt).Take(200)
            .Select(e => new { e.Id, e.FactoryId, MachineId = e.MachineId!.Value, e.Payload, e.SourceType, e.OccurredAt }).ToListAsync(ct);
        // Newest first: what is happening now matters more than an alert that has waited.
        var alerts = events.Select(e => MachineAgentRules.Raised(e.Payload) is { } r
                ? new MachineAlert(e.Id, e.FactoryId, e.MachineId, r.Condition, r.Reason, e.SourceType, e.OccurredAt) : null)
            .OfType<MachineAlert>().Where(a => !_tried.TryGetValue(a.EventId, out var t) || t.Tries < MaxAttempts).ToList();
        if (alerts.Count == 0) return 0;

        var dayAgo = now.UtcDateTime.AddDays(-1);
        var recent = await db.Insights.AsNoTracking().Where(i => i.Id.StartsWith(MachineInsightId.Prefix) && i.CreatedAt >= dayAgo)
            .Select(i => new { i.Id, i.CreatedAt }).ToListAsync(ct);
        var today = recent.Count;
        var cooling = now.UtcDateTime.AddMinutes(-_options.CooldownMinutes);
        var busy = new HashSet<Guid>();
        foreach (var i in recent)
            if (i.CreatedAt >= cooling && MachineInsightId.TryMachine(i.Id, out var m)) busy.Add(m);

        var stored = 0;
        foreach (var a in alerts)
        {
            if (busy.Contains(a.MachineId)) continue;
            if (today >= _options.MaxPerDay)
            {
                _log.LogWarning("Machine agent: the daily limit of {Max} runs is reached; {Condition} on machine {Machine} was not analysed.",
                    _options.MaxPerDay, a.Condition, a.MachineId);
                break;
            }
            // One attempt per machine and pass.
            busy.Add(a.MachineId);
            var tries = _tried.AddOrUpdate(a.EventId, (1, now), (_, t) => (t.Tries + 1, now)).Tries;
            await using var run = _scopes.CreateAsyncScope();
            try
            {
                var agents = run.ServiceProvider.GetRequiredService<IAgentRunService>();
                if (await agents.RunForMachineAsync(IotQueries.Service(a.FactoryId, ActorEmail), a, ct) is null) continue;
                stored++; today++;
                _log.LogInformation("Machine agent answered {Condition} on machine {Machine} ({Source}).", a.Condition, a.MachineId, a.SourceType);
            }
            catch (AgentNoSourceException)
            {
                // Asking again would get the same: the documents don't cover it.
                _tried[a.EventId] = (MaxAttempts, now);
                _log.LogInformation("Machine agent: no document covers {Condition} on machine {Machine}; nothing stored.", a.Condition, a.MachineId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogWarning(ex, "Machine agent run failed for machine {Machine} (try {Try} of {Max}).", a.MachineId, tries, MaxAttempts);
            }
        }
        return stored;
    }
}
