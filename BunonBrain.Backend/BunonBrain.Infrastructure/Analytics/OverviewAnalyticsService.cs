using BunonBrain.Application.Access;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Analytics;
using BunonBrain.Application.Iot;
using BunonBrain.Application.Monitoring;
using BunonBrain.Application.Production;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// The factory overview: workforce today, production, machines now,
/// overtime, open alerts and data coverage. Sections the caller's role
/// doesn't include are marked NOT_PERMITTED, never computed.
/// It uses the summary builds of the workforce and production analytics
/// (only the figures shown here) and asks for each count with its latest
/// time in one query: every query is a round trip to the database.
/// The sections don't depend on each other, so with <see cref="ReadLanes"/>
/// they run side by side (each on its own connection) and the overview waits
/// only for the slowest; without lanes they run one after another.
/// </summary>
public sealed class OverviewAnalyticsService : IOverviewAnalytics
{
    private readonly BunonBrainDbContext _db;
    private readonly ProductionOptions _options;
    private readonly ReadLanes? _lanes;

    public OverviewAnalyticsService(BunonBrainDbContext db, ProductionOptions options, ReadLanes? lanes = null) { _db = db; _options = options; _lanes = lanes; }

    public async Task<AccessResult<FactoryOverviewDto>> OverviewAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct)
    {
        var c = await AnalyticsContext.CreateAsync(_db, caller, filter, ct);
        if (c.Outcome != AccessOutcome.Ok) return new AccessResult<FactoryOverviewDto>(c.Outcome, null, c.Code, c.Message);
        return AccessResult<FactoryOverviewDto>.Ok(await BuildAsync(c.Value!, ct));
    }

    /// <summary>What one section adds: its KPI groups, its data-source lines and its warnings.</summary>
    private sealed record Part(IReadOnlyList<KpiGroup> Groups, IReadOnlyList<DataSourceStatus> Coverage, IReadOnlyList<string> Warnings)
    {
        public static readonly Part None = new(Array.Empty<KpiGroup>(), Array.Empty<DataSourceStatus>(), Array.Empty<string>());
    }

    internal async Task<FactoryOverviewDto> BuildAsync(AnalyticsContext ctx, CancellationToken ct)
    {
        // In display order; each section reads only through its own context.
        var sections = new List<Func<BunonBrainDbContext, AnalyticsContext, Task<Part>>> { WorkforceAsync, ProductionAsync };
        if (ctx.Can(AnalyticsSections.Machines)) sections.Add(MachinesAsync);
        if (ctx.Can(AnalyticsSections.Devices)) sections.Add(DevicesAsync);
        if (ctx.Can(AnalyticsSections.Alerts)) sections.Add(AlertsAsync);
        if (ctx.Can(AnalyticsSections.Activity)) sections.Add(CameraAiAsync);

        Part[] parts;
        if (_lanes is null)
        {
            parts = new Part[sections.Count];
            for (var i = 0; i < sections.Count; i++) parts[i] = await sections[i](_db, ctx);
        }
        else
        {
            // The first section uses the request's own context; the others get a lane each.
            parts = await Task.WhenAll(sections.Select((s, i) => i == 0 ? s(_db, ctx) : _lanes.RunAsync(db => s(db, ctx.On(db)), ct)));
        }

        var warnings = ctx.CommonWarnings().ToList();
        foreach (var p in parts) warnings.AddRange(p.Warnings.Where(x => !warnings.Contains(x)));
        return new FactoryOverviewDto(ctx.Dto(), parts.SelectMany(p => p.Groups).ToList(), parts.SelectMany(p => p.Coverage).ToList(), warnings.Distinct().ToList());

        // ── Workforce (the period; "now" figures are live) ──
        async Task<Part> WorkforceAsync(BunonBrainDbContext db, AnalyticsContext c)
        {
            if (!(c.Can(AnalyticsSections.Attendance) || c.Can(AnalyticsSections.Overtime) || c.Can(AnalyticsSections.Assignments)))
                return new Part(new[] { new KpiGroup("workforce", "Workforce", new[] { Kpi.Hidden("attendance.present", "attendance.view") }, null, null) },
                    Array.Empty<DataSourceStatus>(), Array.Empty<string>());
            var groups = new List<KpiGroup>();
            var coverage = new List<DataSourceStatus>();
            // The workforce section is first, so it runs on the request's own context and holds no lane: its parts
            // get lanes. (From inside a lane they would take only free ones, so passing lanes is always safe.)
            var w = await new WorkforceAnalyticsService(db, _options, _lanes).BuildAsync(c, ct, summary: true);
            var kpis = w.Kpis.Where(k => k.MetricId is "workers.registered" or "workers.scheduled" or "attendance.present" or "attendance.rate" or "attendance.absent"
                or "attendance.late" or "assignment.coverage").ToList();
            if (c.Can(AnalyticsSections.Attendance))
            {
                // The two counts side by side when lanes are there.
                var reads = ReadLanes.Start(_lanes, db, ct);
                var onBreakT = reads.Run(x =>
                {
                    var cx = c.On(x);
                    var open = cx.Sessions().Where(s => s.Status == SessionStatuses.Open).Select(s => s.Id);
                    return x.BreakSessions.AsNoTracking().CountAsync(b => b.Status == BreakStatuses.Active && open.Contains(b.AttendanceSessionId), ct);
                });
                var statsT = reads.Run(x => c.On(x).Sessions().GroupBy(_ => 1).Select(g => new { N = g.Count(), Last = g.Max(s => (DateTimeOffset?)s.CheckInAt) }).FirstOrDefaultAsync(ct));
                await Task.WhenAll(onBreakT, statsT);
                kpis.Add(Kpi.Count("attendance.on_break", onBreakT.Result));
                var stats = statsT.Result;
                var (n, last) = (stats?.N ?? 0, stats?.Last);
                coverage.Add(new DataSourceStatus("attendance_sessions", "Attendance punches", n, last, n == 0 ? Availability.NoData : Availability.Ok,
                    n == 0 ? "No attendance session in this scope and period." : null));
            }
            groups.Add(new KpiGroup("workforce", "Workforce", kpis, "/app/analytics/workforce", null));
            if (c.Can(AnalyticsSections.Overtime))
                groups.Add(new KpiGroup("overtime", "Overtime", w.Kpis.Where(k => k.MetricId.StartsWith("overtime.", StringComparison.Ordinal)).ToList(), "/app/analytics/workforce",
                    "Approved and actual overtime are separate numbers; actual comes from punches."));
            return new Part(groups, coverage, w.Warnings);
        }

        // ── Production ──
        async Task<Part> ProductionAsync(BunonBrainDbContext db, AnalyticsContext c)
        {
            if (!c.Can(AnalyticsSections.Production))
                return new Part(new[] { new KpiGroup("production", "Production", new[] { Kpi.Hidden("production.pieces", "production.view or monitoring.view") }, null, null) },
                    Array.Empty<DataSourceStatus>(), Array.Empty<string>());
            // The lines in scope and the last counter event side by side, then the summary (its parts on lanes too:
            // from inside a lane only lanes that are free at once).
            var production = new ProductionAnalyticsService(db, _options, _lanes);
            var first = ReadLanes.Start(_lanes, db, ct);
            var linesT = first.Run(x => new ProductionAnalyticsService(x, _options).ScopeLinesAsync(c.On(x), ct));
            var lastT = first.Run(x => c.On(x).Counts().MaxAsync(e => (DateTimeOffset?)e.OccurredAt, ct));
            await Task.WhenAll(linesT, lastT);
            var lines = linesT.Result;
            var p = await production.BuildAsync(c, ct, summary: true, scopeLines: lines);
            var kpis = p.Kpis.Where(k => k.MetricId is "production.pieces" or "production.pieces_per_hour" or "production.achievement").ToList();
            kpis.Insert(0, new Kpi("lines.active", "Active production lines", lines.Count, "lines", p.ByLine.Count(x => x.Pieces > 0), lines.Count, MetricKinds.Measured,
                lines.Count == 0 ? Availability.NoData : Availability.Ok, $"{p.ByLine.Count(x => x.Pieces > 0)} reported output in the period"));
            var last = lastT.Result;
            return new Part(new[] { new KpiGroup("production", "Production", kpis, "/app/analytics/production", null) },
                new[] { new DataSourceStatus("production_counter_events", "Production counters", p.Quality.CountEvents, last,
                    p.Quality.CountEvents == 0 ? Availability.NoData : Availability.Ok, p.Quality.CountEvents == 0 ? "No counter data." : null) },
                Array.Empty<string>());
        }

        // ── Machines now ──
        async Task<Part> MachinesAsync(BunonBrainDbContext db, AnalyticsContext c)
        {
            // Four reads side by side when lanes are there; the states follow the same monitored machines as a subquery.
            var (from, to) = (c.Period.FromUtc, c.Period.ToUtc);
            IQueryable<Guid> Monitored(BunonBrainDbContext x, AnalyticsContext cx)
            {
                var ms = cx.Machines().Select(m => m.Id);
                return x.Devices.AsNoTracking().Where(d => d.MachineId != null && ms.Contains(d.MachineId.Value) && d.Status != "Disabled" && d.IsSimulated == cx.Simulated)
                    .Select(d => d.MachineId!.Value).Distinct();
            }
            var reads = ReadLanes.Start(_lanes, db, ct);
            var monitoredT = reads.Run(x => Monitored(x, c.On(x)).ToListAsync(ct));
            var statesT = reads.Run(x =>
            {
                var mon = Monitored(x, c.On(x));
                return x.MachineStates.AsNoTracking().Where(s => mon.Contains(s.MachineId)).GroupBy(s => s.State)
                    .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N, ct);
            });
            var totalT = reads.Run(x => c.On(x).Machines().Select(m => m.Id).CountAsync(ct));
            var tstatsT = reads.Run(x =>
            {
                var ms = c.On(x).Machines().Select(m => m.Id);
                var source = c.Source;
                return x.MachineTelemetry.AsNoTracking()
                    .Where(t => t.MachineId != null && ms.Contains(t.MachineId.Value) && t.SourceType == source && t.OccurredAt >= from && t.OccurredAt < to)
                    .GroupBy(_ => 1).Select(g => new { N = g.Count(), Last = g.Max(t => (DateTimeOffset?)t.OccurredAt) }).FirstOrDefaultAsync(ct);
            });
            await Task.WhenAll(monitoredT, statesT, totalT, tstatsT);
            var monitored = monitoredT.Result;
            var states = statesT.Result;
            Kpi S(string state, string label) => new($"machine.state.{state.ToLowerInvariant()}", label, states.GetValueOrDefault(state), "machines", states.GetValueOrDefault(state),
                monitored.Count, MetricKinds.Measured, monitored.Count == 0 ? Availability.NoData : Availability.Ok, null);
            var total = totalT.Result;
            var group = new KpiGroup("machines", "Machines now", new[]
            {
                new Kpi("machine.states_now", "Monitored machines", monitored.Count, "machines", monitored.Count, total, MetricKinds.Measured,
                    monitored.Count == 0 ? Availability.NoData : Availability.Ok, $"{total - monitored.Count} of {total} without a sensor"),
                S(MachineStates.Running, "Running"), S(MachineStates.Idle, "Idle"), S(MachineStates.Stopped, "Stopped"), S(MachineStates.Error, "Error"),
                S(MachineStates.Offline, "Offline"), S(MachineStates.Unknown, "Unknown"), S(MachineStates.Maintenance, "Maintenance"),
            }, "/app/analytics/machines", "Machine state from sensors; RUNNING doesn't prove anyone is operating the machine.");
            var tstats = tstatsT.Result;
            var n = tstats?.N ?? 0;
            return new Part(new[] { group },
                new[] { new DataSourceStatus("machine_telemetry", "Machine telemetry", n, tstats?.Last,
                    n == 0 ? Availability.NoData : Availability.Ok, n == 0 ? "No machine telemetry (raw telemetry is kept for the retention period)." : null) },
                Array.Empty<string>());
        }

        // ── Devices ──
        async Task<Part> DevicesAsync(BunonBrainDbContext db, AnalyticsContext c)
        {
            var devices = await c.Devices().Select(d => new { d.Status, d.ConnectionStatus, d.IsSimulated, d.LastSeenAt, d.OfflineAfterSeconds }).ToListAsync(ct);
            var online = devices.Count(d => BunonBrain.Application.Devices.DeviceRules.Health(d.Status, d.ConnectionStatus, d.IsSimulated, d.LastSeenAt, d.OfflineAfterSeconds, c.Now)
                .Connection == BunonBrain.Application.Devices.ConnectionStatuses.Online);
            var last = devices.Max(d => d.LastSeenAt);
            return new Part(Array.Empty<KpiGroup>(),
                new[] { new DataSourceStatus("devices", "Devices online", devices.Count, last, devices.Count == 0 ? Availability.NoData : Availability.Ok,
                    devices.Count == 0 ? "No devices." : $"{online} of {devices.Count} online now") },
                Array.Empty<string>());
        }

        // ── Alerts ──
        async Task<Part> AlertsAsync(BunonBrainDbContext db, AnalyticsContext c)
        {
            var open = await c.Alerts().Where(a => AlertStatuses.Active.Contains(a.Status)).GroupBy(a => a.Severity).Select(g => new { g.Key, N = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.N, ct);
            return new Part(new[] { new KpiGroup("alerts", "Open operational alerts", new[]
                {
                    Kpi.Count("alerts.open", open.Values.Sum(), $"{open.GetValueOrDefault(AlertSeverities.Critical)} critical · {open.GetValueOrDefault(AlertSeverities.High)} high · " +
                        $"{open.GetValueOrDefault(AlertSeverities.Medium)} medium · {open.GetValueOrDefault(AlertSeverities.Low)} low"),
                }, "/app/monitoring/alerts", null) },
                Array.Empty<DataSourceStatus>(), Array.Empty<string>());
        }

        // ── Camera AI ──
        async Task<Part> CameraAiAsync(BunonBrainDbContext db, AnalyticsContext c)
        {
            var ev = c.Events().Where(e => MonitoringEventTypes.Vision.Contains(e.EventType));
            var estats = await ev.GroupBy(_ => 1).Select(g => new { N = g.Count(), Last = g.Max(e => (DateTimeOffset?)e.OccurredAt) }).FirstOrDefaultAsync(ct);
            var n = estats?.N ?? 0;
            return new Part(Array.Empty<KpiGroup>(),
                new[] { new DataSourceStatus("monitoring_events", "Camera AI observations", n, estats?.Last,
                    n == 0 ? Availability.NoData : Availability.Ok, n == 0 ? "No camera AI events." : "AI observations: estimates, not facts.") },
                Array.Empty<string>());
        }
    }
}
