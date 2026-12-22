using BunonBrain.Application.Access;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Devices;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Analytics;
using BunonBrain.Application.Iot;
using BunonBrain.Application.Production;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// Gathers aggregated facts from the analytics services (only the sections
/// the caller may see) and runs the rule-based <see cref="InsightEngine"/>.
/// A rule whose data the caller can't see is reported as not evaluated.
/// </summary>
public sealed class OperationalInsightsService : IOperationalInsights
{
    private readonly BunonBrainDbContext _db;
    private readonly ProductionOptions _options;
    private readonly ReadLanes? _lanes;

    public OperationalInsightsService(BunonBrainDbContext db, ProductionOptions options, ReadLanes? lanes = null) { _db = db; _options = options; _lanes = lanes; }

    public async Task<AccessResult<OperationalInsightsDto>> InsightsAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct)
    {
        var c = await AnalyticsContext.CreateAsync(_db, caller, filter, ct);
        if (c.Outcome != AccessOutcome.Ok) return new AccessResult<OperationalInsightsDto>(c.Outcome, null, c.Code, c.Message);
        return AccessResult<OperationalInsightsDto>.Ok(await BuildAsync(c.Value!, ct));
    }

    internal async Task<OperationalInsightsDto> BuildAsync(AnalyticsContext ctx, CancellationToken ct)
    {
        var canProd = ctx.Can(AnalyticsSections.Production);
        var canMach = ctx.Can(AnalyticsSections.Machines);
        var canAtt = ctx.Can(AnalyticsSections.Attendance);
        var canOt = ctx.Can(AnalyticsSections.Overtime);
        var canAssign = ctx.Can(AnalyticsSections.Assignments);
        var canAlerts = ctx.Can(AnalyticsSections.Alerts);
        var canDevices = ctx.Can(AnalyticsSections.Devices);
        var canActivity = ctx.Can(AnalyticsSections.Activity);
        var wantCoverage = canDevices || canMach || canActivity;

        // The facts are gathered in independent parts. With lanes they run side by side, each on its
        // own connection (every query is a network round trip); without, one after another. Each part
        // writes only its own variables, and the facts are put together once all parts are done.
        var machineFacts = new List<MachineFacts>();
        var counterMachines = new HashSet<Guid>();
        var machineLine = new Dictionary<Guid, string?>();
        double coveragePct = 100;
        var monitoredCount = 0;
        IReadOnlyCollection<string> scopeLines = Array.Empty<string>();
        var lineNamesAll = new Dictionary<string, string>();
        ProductionAnalyticsDto? production = null;
        IReadOnlyList<WorkforceAnalyticsService.LineStaff> staff = Array.Empty<WorkforceAnalyticsService.LineStaff>();
        var ot = new Dictionary<string, (int Approved, int Actual)>();
        var alertFacts = new List<AlertFacts>();
        var coverageDevices = 0;
        var coverageOnline = 0;
        (int Active, int Reporting) cameraCoverage = (0, 0);

        var parts = new List<Func<BunonBrainDbContext, AnalyticsContext, Task>>();

        // Line staffing (the workforce build; the largest part, so it starts first). Being first, it runs on the
        // request's own context and holds no lane, so it may use lanes for its own parts; on a lane it may not.
        if (canAtt || canAssign)
            parts.Add(async (db, c) => staff = await new WorkforceAnalyticsService(db, _options, ReferenceEquals(db, _db) ? _lanes : null).LineStaffAsync(c, ct));

        // Machines and their counters.
        if (canMach)
            parts.Add(async (db, c) =>
            {
                var (machines, monitored, times) = await new MachineAnalyticsService(db).TimesAsync(c, false, ct);
                monitoredCount = monitored.Count;
                var ids = machines.Select(m => m.Id).ToList();
                var devices = await db.Devices.AsNoTracking().Where(d => d.MachineId != null && ids.Contains(d.MachineId.Value) && d.Status != "Disabled" && d.IsSimulated == c.Simulated)
                    .Select(d => new { d.Id, MachineId = d.MachineId!.Value, d.Category }).ToListAsync(ct);
                var devIds = devices.Select(d => d.Id).ToList();
                var types = await db.DeviceIotConfigurations.AsNoTracking().Where(x => devIds.Contains(x.DeviceId)).ToDictionaryAsync(x => x.DeviceId, x => x.DeviceType, ct);
                counterMachines = devices.Where(d => d.Category == DeviceCategories.ProductionCounter || types.GetValueOrDefault(d.Id) == IotDeviceTypes.PieceCounter)
                    .Select(d => d.MachineId).ToHashSet();
                var wsIds = machines.Where(m => m.WorkstationId != null).Select(m => m.WorkstationId!.Value).ToList();
                var ws = await db.Workstations.AsNoTracking().Where(w => wsIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.LineId, ct);
                var lineNames = await c.LineNamesAsync(ws.Values, ct);
                var pieces = canProd
                    ? await c.Counts().Where(e => e.MachineId != null && e.Pieces > 0).GroupBy(e => e.MachineId!.Value).Select(g => new { g.Key, N = g.Sum(x => (long)x.Pieces) })
                        .ToDictionaryAsync(x => x.Key, x => x.N, ct)
                    : new Dictionary<Guid, long>();
                foreach (var m in machines)
                {
                    var line = m.WorkstationId is { } w ? ws.GetValueOrDefault(w) : null;
                    machineLine[m.Id] = line;
                    if (!times.TryGetValue(m.Id, out var t)) continue;
                    machineFacts.Add(new MachineFacts(m.Id, m.Code, line, line is null ? null : lineNames.GetValueOrDefault(line, line), t.Total, t.Errors,
                        canProd && counterMachines.Contains(m.Id), pieces.GetValueOrDefault(m.Id)));
                }
                var sum = MachineAvailability.Sum(times.Values.Select(t => t.Total));
                coveragePct = sum.CoveragePct ?? 100;
            });

        // Plans and output per line. Only planned and actual per line are used here, so the summary
        // build is enough (it skips the breakdowns and their labels; planned and actual are the same).
        if (canProd)
            parts.Add(async (db, c) =>
            {
                var prodSvc = new ProductionAnalyticsService(db, _options);
                production = await prodSvc.BuildAsync(c, ct, summary: true, scopeLines: await prodSvc.ScopeLinesAsync(c, ct));
            });

        // The lines in scope and their names.
        parts.Add(async (db, c) =>
        {
            scopeLines = await new ProductionAnalyticsService(db, _options).ScopeLinesAsync(c, ct);
            lineNamesAll = await c.LineNamesAsync(scopeLines, ct);
        });

        // Overtime per line, and alerts raised in the period by type and subject.
        if (canOt || canAlerts)
            parts.Add(async (db, c) =>
            {
                if (canOt)
                    ot = await c.Overtime().Where(o => o.LineId != null && (o.Status == "Approved" || o.Status == "InProgress" || o.Status == "Completed"))
                        .GroupBy(o => o.LineId!).Select(g => new { g.Key, A = g.Sum(x => x.ApprovedMinutes ?? 0), U = g.Sum(x => x.ActualMinutes ?? 0) })
                        .ToDictionaryAsync(x => x.Key, x => (x.A, x.U), ct);
                if (canAlerts)
                {
                    var (from, to) = (c.Period.FromUtc, c.Period.ToUtc);
                    var rows = await c.Alerts().Where(a => a.LastOccurredAt >= from && a.FirstOccurredAt < to)
                        .GroupBy(a => new { a.AlertType, a.MachineId, a.CameraId, a.DeviceId })
                        .Select(g => new { g.Key.AlertType, g.Key.MachineId, g.Key.CameraId, g.Key.DeviceId, Alerts = g.Count(), Occ = g.Sum(x => x.OccurrenceCount), Title = g.Max(x => x.Title) })
                        .ToListAsync(ct);
                    alertFacts = rows.Select(r => new AlertFacts(r.AlertType, r.Title ?? r.AlertType, null, r.Alerts, r.Occ)).ToList();
                }
            });

        // Coverage: devices online and cameras reporting.
        if (wantCoverage && (canDevices || canActivity))
            parts.Add(async (db, c) =>
            {
                if (canDevices)
                {
                    var devices = await c.Devices().Select(d => new { d.Status, d.ConnectionStatus, d.IsSimulated, d.LastSeenAt, d.OfflineAfterSeconds }).ToListAsync(ct);
                    coverageDevices = devices.Count;
                    coverageOnline = devices.Count(d => DeviceRules.Health(d.Status, d.ConnectionStatus, d.IsSimulated, d.LastSeenAt, d.OfflineAfterSeconds, c.Now).Connection == ConnectionStatuses.Online);
                }
                if (canActivity) cameraCoverage = await new ActivityAnalyticsService(db).CameraCoverageAsync(c, ct);
            });

        if (_lanes is null)
            foreach (var part in parts) await part(_db, ctx);
        else
            // The first part uses the request's own context; the others get a lane each.
            await Task.WhenAll(parts.Select((part, i) => i == 0 ? part(_db, ctx) : _lanes.RunAsync(async db => { await part(db, ctx.On(db)); return true; }, ct)));

        // Lines: plans and output, staffing, assignments, overtime.
        var lineFacts = new List<LineFacts>();
        foreach (var l in scopeLines)
        {
            var plan = production?.PlanVsActual.FirstOrDefault(p => p.LineId == l);
            var s = staff.FirstOrDefault(x => x.LineId == l);
            var machinesOnLine = machineLine.Where(x => x.Value == l).Select(x => x.Key).ToList();
            lineFacts.Add(new LineFacts(l, lineNamesAll.GetValueOrDefault(l, l), plan?.Planned ?? 0, plan?.Actual ?? 0, machinesOnLine.Count(counterMachines.Contains),
                machinesOnLine.Count, canAtt ? s?.ScheduledStarted ?? 0 : 0, canAtt ? s?.ScheduledPresent ?? 0 : 0, canAtt ? s?.PlannedOperatorsToday ?? 0 : 0,
                canAtt ? s?.PresentToday ?? 0 : 0, s?.EmptyWorkstations ?? 0, s?.ActiveWorkstations ?? 0, canOt && canAtt ? s?.AttendanceMinutes ?? 0 : 0,
                ot.TryGetValue(l, out var o) ? o.Actual : 0, ot.TryGetValue(l, out var o2) ? o2.Approved : 0));
        }

        // Coverage.
        CoverageFacts? coverage = wantCoverage
            ? new CoverageFacts(coverageDevices, coverageOnline, cameraCoverage.Active, cameraCoverage.Reporting, coveragePct, monitoredCount)
            : null;

        var factory = ctx.Filter.FactoryId is { } fid ? await _db.Factories.AsNoTracking().Where(f => f.Id == fid).Select(f => new { f.Id, f.Code }).FirstOrDefaultAsync(ct) : null;
        var facts = new InsightFacts(factory?.Id ?? Guid.Empty, factory?.Code ?? ctx.ScopeLabel, ctx.Period, ctx.Source, lineFacts, machineFacts, alertFacts, coverage, ctx.Sections);
        var insights = InsightEngine.Evaluate(facts, ctx.Now);

        string? Why(bool ok, string section) => ok ? null : $"Needs {AnalyticsSections.PermissionFor(section)}.";
        var rules = new List<InsightRuleStatus>
        {
            new(InsightTypes.LineBelowTarget, canProd && production?.PlanVsActual.Count > 0, !canProd ? Why(false, AnalyticsSections.Production) : production?.PlanVsActual.Count > 0 ? null : "No active plan covers these lines and dates."),
            new(InsightTypes.HighMachineDowntime, canMach && monitoredCount > 0, canMach ? (monitoredCount == 0 ? "No machine sensor data." : null) : Why(false, AnalyticsSections.Machines)),
            new(InsightTypes.RepeatedMachineErrors, canMach && monitoredCount > 0, canMach ? (monitoredCount == 0 ? "No machine sensor data." : null) : Why(false, AnalyticsSections.Machines)),
            new(InsightTypes.CounterInactivity, canMach && canProd && counterMachines.Count > 0, !canMach || !canProd ? "Needs machine and production access." : counterMachines.Count == 0 ? "No machine has a counter." : null),
            new(InsightTypes.AttendanceShortage, canAtt, Why(canAtt, AnalyticsSections.Attendance)),
            new(InsightTypes.AssignmentGap, canAssign, Why(canAssign, AnalyticsSections.Assignments)),
            new(InsightTypes.HighOvertime, canOt && canAtt, canOt && canAtt ? null : "Needs attendance.view and overtime.view."),
            new(InsightTypes.LowDataCoverage, coverage is not null, coverage is null ? "Needs device, machine or monitoring access." : null),
            new(InsightTypes.RepeatedAlerts, canAlerts, Why(canAlerts, AnalyticsSections.Alerts)),
        };
        var warnings = ctx.CommonWarnings().ToList();
        if (coverage is { } cv && cv.MonitoredMachines > 0 && cv.MachineCoveragePct < InsightThresholds.LowCoveragePct)
            warnings.Add("Machine data coverage is low in this period: machine-based insights are less reliable.");
        return new OperationalInsightsDto(ctx.Dto(), insights, rules, warnings,
            "Insights point to where to look; they are rule-based, show their evidence and never claim a root cause. Low output or downtime is not evidence that workers underperformed.");
    }
}
