using BunonBrain.Application.Access;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Analytics;
using BunonBrain.Application.Dtos.Monitoring;
using BunonBrain.Application.Iot;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// Machine performance from the derived machine state history (the IoT
/// module's transitions). Uptime = running ÷ confirmed-state time; OFFLINE
/// and UNKNOWN time is a data gap, never downtime; maintenance is excluded.
/// Machines without sensors are listed as not monitored and kept out of
/// every total.
/// </summary>
public sealed class MachineAnalyticsService : IMachineAnalytics
{
    public const int MaxMachines = 1000;

    private readonly BunonBrainDbContext _db;
    private readonly ReadLanes? _lanes;

    public MachineAnalyticsService(BunonBrainDbContext db, ReadLanes? lanes = null) { _db = db; _lanes = lanes; }

    public async Task<AccessResult<MachineAnalyticsDto>> MachinesAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct)
    {
        var c = await AnalyticsContext.CreateAsync(_db, caller, filter, ct);
        if (c.Outcome != AccessOutcome.Ok) return new AccessResult<MachineAnalyticsDto>(c.Outcome, null, c.Code, c.Message);
        if (!c.Value!.Can(AnalyticsSections.Machines))
            return AccessResult<MachineAnalyticsDto>.Forbidden("machine_access_required", "Machine analytics need monitoring.view, devices.view or production.view.");
        return AccessResult<MachineAnalyticsDto>.Ok(await BuildAsync(c.Value, ct));
    }

    public sealed record MachineTime(Guid MachineId, MachineAvailability Total, int Errors, IReadOnlyDictionary<DateOnly, (MachineAvailability Time, int Errors)> Days);

    private sealed record TimesRaw(List<Guid> Bound, List<(Guid MachineId, DateTimeOffset OccurredAt, string ToState)> InRange,
        List<(Guid MachineId, string ToState)> Before);

    /// <summary>The three state reads for the machines, as parts of <paramref name="p"/> (side by side when lanes are there).</summary>
    private static async Task<TimesRaw> LoadTimesAsync(ReadLanes.Parts p, AnalyticsContext ctx, List<Guid> ids, CancellationToken ct)
    {
        var simulated = ctx.Simulated;
        var source = ctx.Source;
        var (from, to) = (ctx.Period.FromUtc, ctx.Period.ToUtc);
        var boundT = p.Run(x => x.Devices.AsNoTracking().Where(d => d.MachineId != null && ids.Contains(d.MachineId.Value) && d.Status != "Disabled" && d.IsSimulated == simulated)
            .Select(d => d.MachineId!.Value).Distinct().ToListAsync(ct));
        var inRangeT = p.Run(async x => (await x.MachineStateTransitions.AsNoTracking()
            .Where(t => ids.Contains(t.MachineId) && t.SourceType == source && t.OccurredAt > from && t.OccurredAt < to)
            .Select(t => new { t.MachineId, t.OccurredAt, t.ToState }).ToListAsync(ct)).Select(t => (t.MachineId, t.OccurredAt, t.ToState)).ToList());
        var beforeT = p.Run(async x => (await x.MachineStateTransitions.AsNoTracking()
            .Where(t => ids.Contains(t.MachineId) && t.SourceType == source && t.OccurredAt <= from)
            .GroupBy(t => t.MachineId)
            .Select(g => g.OrderByDescending(y => y.OccurredAt).ThenByDescending(y => y.Id).Select(y => new { y.MachineId, y.ToState }).First())
            .ToListAsync(ct)).Select(b => (b.MachineId, b.ToState)).ToList());
        await Task.WhenAll(boundT, inRangeT, beforeT);
        return new TimesRaw(boundT.Result, inRangeT.Result, beforeT.Result);
    }

    private static (HashSet<Guid> Monitored, Dictionary<Guid, MachineTime> Times) Times(AnalyticsContext ctx, bool perDay, TimesRaw raw)
    {
        var (inRange, before) = (raw.InRange, raw.Before);
        var monitored = raw.Bound.ToHashSet();
        var (from, to) = (ctx.Period.FromUtc, ctx.Period.ToUtc);
        foreach (var m in inRange.Select(x => x.MachineId).Concat(before.Select(x => x.MachineId))) monitored.Add(m);

        var times = new Dictionary<Guid, MachineTime>();
        var changes = inRange.ToLookup(t => t.MachineId, t => (t.OccurredAt, t.ToState));
        var startStates = before.ToDictionary(b => b.MachineId, b => b.ToState);
        foreach (var id in monitored)
        {
            var list = changes[id].OrderBy(t => t.OccurredAt).ToList();
            var start = startStates.GetValueOrDefault(id);
            var total = MachineAvailability.From(IotMetrics.Durations(start, list, from, to));
            var errors = list.Count(t => t.ToState == MachineStates.Error);
            var days = new Dictionary<DateOnly, (MachineAvailability, int)>();
            if (perDay)
            {
                // Days and changes both run forward, so each change is looked at once however long the period is.
                var (next, state) = (0, start);
                foreach (var d in ctx.Period.Dates())
                {
                    var (a, b) = ctx.Period.Day(d, ctx.Zone, ctx.Now);
                    if (b <= a) continue;
                    for (; next < list.Count && list[next].OccurredAt <= a; next++) state = list[next].ToState;
                    var end = next;
                    while (end < list.Count && list[end].OccurredAt <= b) end++;
                    var ofDay = list.GetRange(next, end - next);
                    days[d] = (MachineAvailability.From(IotMetrics.Durations(state, ofDay, a, b)), ofDay.Count(t => t.ToState == MachineStates.Error));
                }
            }
            times[id] = new MachineTime(id, total, errors, days);
        }
        return (monitored, times);
    }

    /// <summary>Per-machine time by state over the period and per day (shared with the overview and insights).</summary>
    internal async Task<(List<BunonBrain.Domain.Entities.Machine> Machines, HashSet<Guid> Monitored, Dictionary<Guid, MachineTime> Times)> TimesAsync(AnalyticsContext ctx,
        bool perDay, CancellationToken ct)
    {
        var machines = await ctx.Machines().OrderBy(m => m.Code).Take(MaxMachines).ToListAsync(ct);
        var raw = await LoadTimesAsync(ReadLanes.Start(_lanes, _db, ct), ctx, machines.Select(m => m.Id).ToList(), ct);
        var (monitored, times) = Times(ctx, perDay, raw);
        return (machines, monitored, times);
    }

    internal async Task<MachineAnalyticsDto> BuildAsync(AnalyticsContext ctx, CancellationToken ct)
    {
        var machines = await ctx.Machines().OrderBy(m => m.Code).Take(MaxMachines).ToListAsync(ct);
        var ids = machines.Select(m => m.Id).ToList();
        var wsIds = machines.Where(m => m.WorkstationId != null).Select(m => m.WorkstationId!.Value).Distinct().ToList();
        // One round: the state reads, workstations with their line names, pieces and the states now (counted below for monitored machines).
        var p = ReadLanes.Start(_lanes, _db, ct);
        var rawT = LoadTimesAsync(p, ctx, ids, ct);
        var workstationsT = p.Run(x => x.Workstations.AsNoTracking().Where(w => wsIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct));
        var lineNamesT = p.Run(x => x.ProductionLines.AsNoTracking().Where(l => x.Workstations.Any(w => wsIds.Contains(w.Id) && w.LineId == l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.Name, ct));
        var piecesT = ctx.Can(AnalyticsSections.Production)
            ? p.Run(x => ctx.On(x).Counts().Where(e => e.MachineId != null && e.Pieces > 0).GroupBy(e => e.MachineId!.Value)
                .Select(g => new { g.Key, N = g.Sum(y => (long)y.Pieces) }).ToDictionaryAsync(y => y.Key, y => y.N, ct))
            : Task.FromResult(new Dictionary<Guid, long>());
        var statesT = p.Run(async x => (await x.MachineStates.AsNoTracking().Where(st => ids.Contains(st.MachineId))
            .Select(st => new { st.MachineId, st.State }).ToListAsync(ct)).Select(st => (st.MachineId, st.State)).ToList());
        await Task.WhenAll(rawT, workstationsT, lineNamesT, piecesT, statesT);
        var (monitored, times) = Times(ctx, true, rawT.Result);
        var workstations = workstationsT.Result;
        var lineNames = lineNamesT.Result;
        var pieces = piecesT.Result;

        var rows = machines.Select(m =>
        {
            var ws = m.WorkstationId is { } w ? workstations.GetValueOrDefault(w) : null;
            var line = ws is null ? null : new MonLine(ws.LineId, lineNames.GetValueOrDefault(ws.LineId, ws.LineId));
            if (!times.TryGetValue(m.Id, out var t))
                return new MachinePerformanceRow(m.Id, m.Code, line, ws is null ? null : new MonRef(ws.Id, ws.Code, ws.Name), 0, 0, 0, 0, 0, 0, 0, null, null, null, 0,
                    pieces.GetValueOrDefault(m.Id), false);
            var a = t.Total;
            return new MachinePerformanceRow(m.Id, m.Code, line, ws is null ? null : new MonRef(ws.Id, ws.Code, ws.Name), AnalyticsMath.Hours(a.RunningSeconds),
                AnalyticsMath.Hours(a.IdleSeconds), AnalyticsMath.Hours(a.StoppedSeconds), AnalyticsMath.Hours(a.ErrorSeconds), AnalyticsMath.Hours(a.MaintenanceSeconds),
                AnalyticsMath.Hours(a.OfflineSeconds), AnalyticsMath.Hours(a.UnknownSeconds), a.UptimePct, a.DowntimePct, a.CoveragePct, t.Errors,
                pieces.GetValueOrDefault(m.Id), monitored.Contains(m.Id));
        }).ToList();

        var lines = rows.Where(r => r.Line is not null).GroupBy(r => r.Line!.Id).Select(g =>
        {
            var sum = MachineAvailability.Sum(g.Where(r => times.ContainsKey(r.MachineId)).Select(r => times[r.MachineId].Total));
            return new LineAvailabilityRow(g.Key, g.First().Line!.Name, g.Count(), g.Count(r => r.Monitored), AnalyticsMath.Hours(sum.RunningSeconds),
                AnalyticsMath.Hours(sum.DowntimeSeconds), AnalyticsMath.Hours(sum.GapSeconds), sum.UptimePct, sum.DowntimePct, sum.CoveragePct,
                g.Sum(r => r.Errors));
        }).OrderBy(l => l.LineName).ToList();

        var daily = ctx.Period.Dates().Select(d =>
        {
            var items = times.Values.Where(t => t.Days.ContainsKey(d)).Select(t => t.Days[d]).ToList();
            var sum = MachineAvailability.Sum(items.Select(i => i.Time));
            return new MachineDayPoint(d, AnalyticsMath.Hours(sum.RunningSeconds), AnalyticsMath.Hours(sum.DowntimeSeconds), AnalyticsMath.Hours(sum.IdleSeconds),
                AnalyticsMath.Hours(sum.GapSeconds), sum.UptimePct, items.Sum(i => i.Errors));
        }).ToList();

        var total = MachineAvailability.Sum(times.Values.Select(t => t.Total));
        var nowStates = statesT.Result.Where(st => monitored.Contains(st.MachineId)).GroupBy(st => st.State).ToDictionary(g => g.Key, g => g.Count());
        var kpis = new List<Kpi>
        {
            Kpi.Count("machine.states_now", monitored.Count, $"{nowStates.GetValueOrDefault(MachineStates.Running)} running · {nowStates.GetValueOrDefault(MachineStates.Idle)} idle · " +
                $"{nowStates.GetValueOrDefault(MachineStates.Stopped)} stopped · {nowStates.GetValueOrDefault(MachineStates.Error)} error · " +
                $"{nowStates.GetValueOrDefault(MachineStates.Offline)} offline · {nowStates.GetValueOrDefault(MachineStates.Unknown)} unknown · " +
                $"{machines.Count - monitored.Count} without sensor", monitored.Count == 0 ? Availability.NoData : Availability.Ok),
            Kpi.Count("machine.running", AnalyticsMath.Hours(total.RunningSeconds)),
            Kpi.Ratio("machine.uptime", total.RunningSeconds, total.KnownSeconds),
            Kpi.Count("machine.downtime", AnalyticsMath.Hours(total.DowntimeSeconds),
                total.KnownSeconds > 0 ? $"{AnalyticsMath.Pct(total.DowntimeSeconds, total.KnownSeconds)} % of confirmed-state time" : null),
            Kpi.Count("machine.data_gap", AnalyticsMath.Hours(total.GapSeconds), total.PeriodSeconds - total.MaintenanceSeconds > 0
                ? $"coverage {AnalyticsMath.Pct(total.KnownSeconds, total.PeriodSeconds - total.MaintenanceSeconds)} %" : null),
            Kpi.Count("machine.errors", times.Values.Sum(t => t.Errors)),
        };
        var warnings = ctx.CommonWarnings().ToList();
        if (monitored.Count == 0) warnings.Add("No machine in this scope has sensor data: machine figures are unavailable, not zero.");
        if (total.GapSeconds > 0) warnings.Add($"{AnalyticsMath.Hours(total.GapSeconds)} h of machine time had no reliable data (offline or unknown); it is not counted as downtime.");
        if (ctx.Filter.ShiftId is not null) warnings.Add("Machine time is not split by shift: the shift filter doesn't apply to machine figures.");
        if (machines.Count >= MaxMachines) warnings.Add($"Only the first {MaxMachines} machines are included.");
        warnings.Add("A RUNNING machine doesn't prove anyone is operating it; machine time is never worker working time.");
        return new MachineAnalyticsDto(ctx.Dto(), kpis, rows, lines, daily, warnings);
    }
}
