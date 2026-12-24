using System.Globalization;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Devices;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Iot;
using BunonBrain.Application.Dtos.Monitoring;
using BunonBrain.Application.Iot;
using BunonBrain.Application.Monitoring;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Devices;
using BunonBrain.Infrastructure.Monitoring;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BunonBrain.Infrastructure.Iot;

/// <summary>
/// Machine, production and device views. Simulated and real data are never
/// added together: every production figure is for one source (REAL by
/// default). Machine running time is reported as machine data only.
/// </summary>
public sealed class IotQueryService : IIotQueryService
{
    public const int MaxRangeDays = 366;
    public const int MaxHourlyDays = 3;

    public const string SeparationNote =
        "Machine data only: running time is the machine's, not a worker's working time; counts are machine output, not an individual's output. " +
        "Attendance, predicted activity and verified workstation identity are separate records.";

    private readonly BunonBrainDbContext _db;
    private readonly IMqttBridgeState _bridge;
    private readonly IotOptions _options;
    private readonly ReadLanes? _lanes;

    public IotQueryService(BunonBrainDbContext db, IMqttBridgeState bridge, IOptions<IotOptions> options, ReadLanes? lanes = null)
    {
        _db = db; _bridge = bridge; _options = options.Value; _lanes = lanes;
    }

    /// <summary>The same service on a lane's context (no lanes of its own).</summary>
    private IotQueryService On(BunonBrainDbContext db) => ReferenceEquals(db, _db) ? this : new IotQueryService(db, _bridge, Options.Create(_options));

    public IotBridgeStatusDto Bridge() => _bridge.Snapshot();

    /// <summary>
    /// Runs independent read-only sections: with lanes side by side (the first on the request's context,
    /// each other on a lane of its own), without lanes one after another. Each section writes only its own
    /// variables; the same queries run either way, so the answers are the same.
    /// </summary>
    private async Task RunSectionsAsync(IReadOnlyList<Func<IotQueryService, Task>> sections, CancellationToken ct)
    {
        if (_lanes is null || sections.Count < 2)
            foreach (var section in sections) await section(this);
        else
            await Task.WhenAll(sections.Select((section, i) => i == 0 ? section(this)
                : _lanes.RunAsync(async db => { await section(On(db)); return true; }, ct)));
    }

    // ─── Machines ──────────────────────────────────────────────────────────

    private IQueryable<Machine> Machines(AccessContext caller, IotFilter f)
    {
        var q = IotQueries.MachinesInScope(_db, caller).Where(m => m.IsActive);
        if (f.FactoryId is { } fid) q = q.Where(m => m.FactoryId == fid);
        if (f.MachineId is { } mid) q = q.Where(m => m.Id == mid);
        if (f.WorkstationId is { } wid) q = q.Where(m => m.WorkstationId == wid);
        if (!string.IsNullOrWhiteSpace(f.LineId)) { var l = f.LineId.Trim(); q = q.Where(m => _db.Workstations.Any(w => w.Id == m.WorkstationId && w.LineId == l)); }
        if (f.DepartmentId is { } dep) q = q.Where(m => _db.Workstations.Any(w => w.Id == m.WorkstationId && w.DepartmentId == dep));
        if (f.FloorId is { } fl) q = q.Where(m => _db.Workstations.Any(w => w.Id == m.WorkstationId && w.FloorId == fl));
        if (f.DeviceId is { } dev) q = q.Where(m => _db.Devices.Any(d => d.Id == dev && d.MachineId == m.Id));
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var s = "%" + f.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(m => EF.Functions.ILike(m.Code, s, "\\") || (m.MachineType != null && EF.Functions.ILike(m.MachineType, s, "\\")));
        }
        var source = IotSourceTypes.Parse(f.Source);
        if (source == IotSourceTypes.Simulated)
            q = q.Where(m => _db.Devices.Any(d => d.MachineId == m.Id && d.IsSimulated) && !_db.Devices.Any(d => d.MachineId == m.Id && !d.IsSimulated && d.Status != DeviceStatuses.Disabled));
        else if (source == IotSourceTypes.Real)
            q = q.Where(m => !_db.Devices.Any(d => d.MachineId == m.Id && d.IsSimulated) || _db.Devices.Any(d => d.MachineId == m.Id && !d.IsSimulated && d.Status != DeviceStatuses.Disabled));
        if (MachineStates.Parse(f.State) is { } st)
            q = st == MachineStates.Unknown
                ? q.Where(m => !_db.MachineStates.Any(s => s.MachineId == m.Id) || _db.MachineStates.Any(s => s.MachineId == m.Id && s.State == st))
                : q.Where(m => _db.MachineStates.Any(s => s.MachineId == m.Id && s.State == st));
        return q;
    }

    public async Task<PagedResult<MachineDto>> MachinesAsync(AccessContext caller, IotFilter f, CancellationToken ct)
    {
        var page = Math.Max(1, f.Page);
        var size = Math.Clamp(f.PageSize, 1, 500);
        var q = Machines(caller, f);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(m => m.Code).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<MachineDto>(await IotQueries.MachineDtosAsync(_db, rows, ct), page, size, total);
    }

    public async Task<MachineOverviewDto> OverviewAsync(AccessContext caller, IotFilter f, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var source = IotQueries.SourceOf(f.Source);
        var canProduction = IotQueries.CanSeeProduction(caller);
        var machineFilter = f with { Source = source, State = null, Search = null };

        // Four independent sections: today's production, machines, recent device events and machine alerts.
        // With lanes they run side by side, each on its own connection (every query is a network round trip);
        // without, one after another. Each section writes only its own variables. Production is first: it runs
        // on the request's own context, so its own rounds get lanes too. The others may take a free lane for
        // their lookups (ReadLanes.Parts never waits for one from inside a lane).
        IReadOnlyList<MachineDto> machines = Array.Empty<MachineDto>();
        ProductionReportDto? today = null;
        List<RecentDeviceEventDto> recent = new();
        IReadOnlyList<MonitoringAlertDto> alerts = Array.Empty<MonitoringAlertDto>();
        var sections = new List<Func<IotQueryService, Task>>
        {
            async svc =>
            {
                var rows = await svc.Machines(caller, machineFilter).OrderBy(m => m.Code).Take(500).ToListAsync(ct);
                machines = await IotQueries.MachineDtosAsync(svc._db, rows, ct, _lanes);
            },
            async svc =>
            {
                // The same machines as above, as a subquery: the latest device events of their devices, each with
                // its device's code, in one query.
                var db = svc._db;
                var machineIds = svc.Machines(caller, machineFilter).OrderBy(m => m.Code).Take(500).Select(m => m.Id);
                var deviceIds = db.Devices.AsNoTracking().Where(d => d.MachineId != null && machineIds.Contains(d.MachineId.Value)).Select(d => d.Id);
                var deviceEvents = await db.DeviceEvents.AsNoTracking().Where(e => deviceIds.Contains(e.DeviceId))
                    .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(15)
                    .Select(e => new { E = e, Code = db.Devices.Where(d => d.Id == e.DeviceId).Select(d => d.Code).FirstOrDefault() }).ToListAsync(ct);
                recent = deviceEvents.Select(x => new RecentDeviceEventDto(x.E.Id, x.E.DeviceId, x.Code ?? "?", x.E.EventType, x.E.Severity,
                    x.E.Message, x.E.IsSimulated, x.E.OccurredAt)).ToList();
            },
            async svc =>
            {
                var alertRows = await MonitoringQueries.AlertsInScope(svc._db, caller)
                    .Where(a => AlertTypes.Machine.Contains(a.AlertType) && AlertStatuses.Active.Contains(a.Status) && a.SourceType == source)
                    .Where(a => f.FactoryId == null || a.FactoryId == f.FactoryId)
                    .OrderByDescending(a => a.LastOccurredAt).Take(20).ToListAsync(ct);
                alerts = await MonitoringQueries.AlertDtosAsync(svc._db, caller, alertRows, ct);
            },
        };
        if (canProduction)
            sections.Insert(0, async svc =>
            {
                // The calendar once: the production report reuses it (same factory filter).
                var cal = await svc.CalendarForAsync(caller, f.FactoryId, ct);
                var day = DateOnly.FromDateTime(cal.Local(now));
                today = await svc.ProductionAsync(caller, f with { Source = source, From = cal.DayStartUtc(day), To = now, ShiftId = null }, cal, ct);
            });
        await RunSectionsAsync(sections, ct);

        var monitored = machines.Where(m => m.Monitored).ToList();
        int N(string s) => monitored.Count(m => m.State == s);
        var counts = new MachineCounts(machines.Count, N(MachineStates.Running), N(MachineStates.Stopped), N(MachineStates.Idle), N(MachineStates.Offline),
            N(MachineStates.Error), N(MachineStates.Maintenance), N(MachineStates.Unknown), machines.Count - monitored.Count);

        return new MachineOverviewDto(now, source, counts, machines, today?.TotalPieces ?? 0, today?.ByLine ?? Array.Empty<GroupCount>(),
            today?.ByShift ?? Array.Empty<GroupCount>(), today?.DowntimeSeconds ?? 0, recent, alerts, _bridge.Snapshot(), canProduction,
            (source == IotSourceTypes.Simulated ? "SIMULATED data from the IoT simulator, not from real machines. " : "") + SeparationNote);
    }

    public async Task<AccessResult<MachineDetailDto>> MachineAsync(AccessContext caller, Guid machineId, string? source, CancellationToken ct)
    {
        var m = await IotQueries.MachinesInScope(_db, caller).FirstOrDefaultAsync(x => x.Id == machineId, ct);
        if (m is null) return AccessResult<MachineDetailDto>.NotFound("machine_not_found", "Machine not found.");
        var dto = (await IotQueries.MachineDtosAsync(_db, new[] { m }, ct))[0];
        var profile = await _db.MachineMonitoringProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.MachineId == m.Id, ct);
        var src = IotSourceTypes.Parse(source) ?? (dto.IsSimulated ? IotSourceTypes.Simulated : IotSourceTypes.Real);
        var cal = await IotQueries.CalendarAsync(_db, m.FactoryId, ct);
        var now = DateTimeOffset.UtcNow;
        var start = cal.DayStartUtc(DateOnly.FromDateTime(cal.Local(now)));
        var canProduction = IotQueries.CanSeeProduction(caller);
        var today = (await MachineMetricsAsync(new[] { m }, start, now, src, canProduction, ct))[0];

        var transitions = await _db.MachineStateTransitions.AsNoTracking().Where(t => t.MachineId == m.Id).OrderByDescending(t => t.OccurredAt).ThenByDescending(t => t.Id)
            .Take(50).ToListAsync(ct);
        var telemetry = await _db.MachineTelemetry.AsNoTracking().Where(t => t.MachineId == m.Id).OrderByDescending(t => t.OccurredAt).ThenByDescending(t => t.Id)
            .Take(50).ToListAsync(ct);
        var counts = canProduction
            ? await IotQueries.CountsInScope(_db, caller).Where(e => e.MachineId == m.Id).OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(50).ToListAsync(ct)
            : new List<ProductionCounterEvent>();
        var alertRows = await MonitoringQueries.AlertsInScope(_db, caller).Where(a => a.MachineId == m.Id)
            .OrderByDescending(a => a.LastOccurredAt).Take(30).ToListAsync(ct);

        return AccessResult<MachineDetailDto>.Ok(new MachineDetailDto(dto, IotQueries.ProfileDto(m, profile), today,
            await TransitionDtosAsync(transitions, ct), await TelemetryDtosAsync(telemetry, ct), await CounterDtosAsync(counts, ct),
            await MonitoringQueries.AlertDtosAsync(_db, caller, alertRows, ct), await ContextAsync(caller, m, ct),
            IotQueries.CanConfigure(caller, m.FactoryId), IotQueries.CanCorrect(caller, m.FactoryId), canProduction));
    }

    /// <summary>The workstation's scheduled assignment and verified identity, side by side with (never merged into) the machine data.</summary>
    private async Task<MachineContextDto?> ContextAsync(AccessContext caller, Machine m, CancellationToken ct)
    {
        if (m.WorkstationId is not { } ws) return null;
        MonRef? assigned = null;
        DateTimeOffset? since = null;
        if (caller.Has(Permissions.WorkersView))
        {
            var a = await _db.Assignments.AsNoTracking().Where(x => x.WorkstationId == ws && x.EndAt == null).OrderByDescending(x => x.StartAt).FirstOrDefaultAsync(ct);
            if (a is not null)
            {
                var w = await _db.Workers.AsNoTracking().Where(x => x.Id == a.WorkerId).Select(x => new { x.Id, x.WorkerCode, x.FullName }).FirstOrDefaultAsync(ct);
                if (w is not null) { assigned = new MonRef(w.Id, w.WorkerCode, w.FullName); since = a.StartAt; }
            }
        }
        MonRef? verified = null;
        string? camera = null, track = null;
        DateTimeOffset? verifiedAt = null;
        if (caller.Has(Permissions.MonitoringView))
        {
            var now = DateTimeOffset.UtcNow;
            var v = await _db.WorkerTrackAssociations.AsNoTracking()
                .Where(x => x.WorkstationId == ws && x.Status == "VERIFIED" && x.EndAt == null && x.ExpiresAt > now && x.WorkerId != null)
                .OrderByDescending(x => x.StartAt).FirstOrDefaultAsync(ct);
            if (v is not null)
            {
                var w = await _db.Workers.AsNoTracking().Where(x => x.Id == v.WorkerId).Select(x => new { x.Id, x.WorkerCode, x.FullName }).FirstOrDefaultAsync(ct);
                camera = await _db.Cameras.AsNoTracking().Where(c => c.Id == v.CameraId).Select(c => c.Code).FirstOrDefaultAsync(ct);
                if (w is not null) { verified = new MonRef(w.Id, w.WorkerCode, w.FullName); track = v.TrackId; verifiedAt = v.StartAt; }
            }
        }
        return new MachineContextDto(assigned, since, verified, camera, track, verifiedAt,
            "Kept separate from the machine data. An assignment is a schedule; a verified identity says who was at the workstation. " +
            "Neither proves who operated the machine, and a RUNNING machine doesn't prove anyone is working on it.");
    }

    // ─── History ───────────────────────────────────────────────────────────

    public async Task<AccessResult<PagedResult<StateTransitionDto>>> StateHistoryAsync(AccessContext caller, IotFilter f, CancellationToken ct)
    {
        var machines = Machines(caller, f with { Source = null, State = null }).Select(m => m.Id);
        var q = _db.MachineStateTransitions.AsNoTracking().Where(t => machines.Contains(t.MachineId));
        if (IotSourceTypes.Parse(f.Source) is { } s) q = q.Where(t => t.SourceType == s);
        if (MachineStates.Parse(f.State) is { } st) q = q.Where(t => t.ToState == st);
        if (f.From is { } from) q = q.Where(t => t.OccurredAt >= from);
        if (f.To is { } to) q = q.Where(t => t.OccurredAt <= to);
        var page = Math.Max(1, f.Page);
        var size = Math.Clamp(f.PageSize, 1, 200);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(t => t.OccurredAt).ThenByDescending(t => t.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return AccessResult<PagedResult<StateTransitionDto>>.Ok(new PagedResult<StateTransitionDto>(await TransitionDtosAsync(rows, ct), page, size, total));
    }

    public async Task<AccessResult<TelemetryDaysDto>> TelemetryDaysAsync(AccessContext caller, Guid machineId, Guid? deviceId, string? source, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var factoryId = await IotQueries.MachinesInScope(_db, caller).Where(m => m.Id == machineId).Select(m => (Guid?)m.FactoryId).FirstOrDefaultAsync(ct);
        if (factoryId is not { } fid) return AccessResult<TelemetryDaysDto>.NotFound("machine_not_found", "Machine not found.");
        var cal = await IotQueries.CalendarAsync(_db, fid, ct);
        var end = to ?? DateOnly.FromDateTime(cal.Local(DateTimeOffset.UtcNow));
        var start = from ?? end.AddDays(-29);
        if (end < start) return AccessResult<TelemetryDaysDto>.Invalid("invalid_period", "The end date can't be before the start date.");
        if (end.DayNumber - start.DayNumber + 1 > MaxRangeDays) return AccessResult<TelemetryDaysDto>.Invalid("period_too_long", $"At most {MaxRangeDays} days at a time.");
        var type = IotQueries.SourceOf(source);
        var rows = await TelemetryHistory.DaysAsync(_db, machineId, deviceId, type, start, end, await TelemetryHistory.ZonesAsync(_db, fid, ct), ct);
        return AccessResult<TelemetryDaysDto>.Ok(new TelemetryDaysDto(machineId, start, end, cal.TimeZone.Id, type, _options.TelemetryRetentionDays,
            rows.Select(r => new TelemetryDayDto(r.Day, r.Summarised, r.Messages, r.ErrorMessages,
                Stat(r.PowerCount, r.PowerSum, r.PowerMin, r.PowerMax), Stat(r.CurrentCount, r.CurrentSum, r.CurrentMin, r.CurrentMax),
                Stat(r.TemperatureCount, r.TemperatureSum, r.TemperatureMin, r.TemperatureMax), Stat(r.VibrationCount, r.VibrationSum, r.VibrationMin, r.VibrationMax))).ToList()));

        static TelemetryStat? Stat(long n, double? sum, double? min, double? max) =>
            n == 0 || sum is null ? null : new TelemetryStat(Math.Round(sum.Value / n, 2), min ?? 0, max ?? 0, n);
    }

    public async Task<AccessResult<PagedResult<TelemetryDto>>> TelemetryAsync(AccessContext caller, Guid machineId, IotFilter f, CancellationToken ct)
    {
        if (!await IotQueries.MachinesInScope(_db, caller).AnyAsync(m => m.Id == machineId, ct))
            return AccessResult<PagedResult<TelemetryDto>>.NotFound("machine_not_found", "Machine not found.");
        var q = _db.MachineTelemetry.AsNoTracking().Where(t => t.MachineId == machineId);
        if (f.DeviceId is { } d) q = q.Where(t => t.DeviceId == d);
        if (f.From is { } from) q = q.Where(t => t.OccurredAt >= from);
        if (f.To is { } to) q = q.Where(t => t.OccurredAt <= to);
        var page = Math.Max(1, f.Page);
        var size = Math.Clamp(f.PageSize, 1, 200);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(t => t.OccurredAt).ThenByDescending(t => t.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return AccessResult<PagedResult<TelemetryDto>>.Ok(new PagedResult<TelemetryDto>(await TelemetryDtosAsync(rows, ct), page, size, total));
    }

    private IQueryable<ProductionCounterEvent> Counts(AccessContext caller, IotFilter f)
    {
        var q = IotQueries.CountsInScope(_db, caller);
        if (f.FactoryId is { } fid) q = q.Where(e => e.FactoryId == fid);
        if (!string.IsNullOrWhiteSpace(f.LineId)) { var l = f.LineId.Trim(); q = q.Where(e => e.LineId == l); }
        if (f.DepartmentId is { } dep) q = q.Where(e => e.DepartmentId == dep);
        if (f.FloorId is { } fl) q = q.Where(e => e.FloorId == fl);
        if (f.WorkstationId is { } w) q = q.Where(e => e.WorkstationId == w);
        if (f.MachineId is { } m) q = q.Where(e => e.MachineId == m);
        if (f.DeviceId is { } d) q = q.Where(e => e.DeviceId == d);
        if (f.ShiftId is { } s) q = q.Where(e => e.ShiftId == s);
        var source = IotQueries.SourceOf(f.Source);
        return q.Where(e => e.SourceType == source);
    }

    public async Task<PagedResult<CounterEventDto>> CounterEventsAsync(AccessContext caller, IotFilter f, CancellationToken ct)
    {
        var q = Counts(caller, f);
        if (f.From is { } from) q = q.Where(e => e.OccurredAt >= from);
        if (f.To is { } to) q = q.Where(e => e.OccurredAt <= to);
        var page = Math.Max(1, f.Page);
        var size = Math.Clamp(f.PageSize, 1, 200);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<CounterEventDto>(await CounterDtosAsync(rows, ct), page, size, total);
    }

    public async Task<PagedResult<ProductionCorrectionDto>> CorrectionsAsync(AccessContext caller, IotFilter f, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var q = IotQueries.CorrectionsInScope(_db, caller).Where(c => c.SourceType == IotQueries.SourceOf(f.Source));
        if (f.FactoryId is { } fid) q = q.Where(c => c.FactoryId == fid);
        if (!string.IsNullOrWhiteSpace(f.LineId)) { var l = f.LineId.Trim(); q = q.Where(c => c.LineId == l); }
        if (f.MachineId is { } m) q = q.Where(c => c.MachineId == m);
        if (from is { } first) q = q.Where(c => c.ProductionDate >= first);
        if (to is { } last) q = q.Where(c => c.ProductionDate <= last);
        var page = Math.Max(1, f.Page);
        var size = Math.Clamp(f.PageSize, 1, 200);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(c => c.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var names = await NamesAsync(rows.Select(r => r.LineId), rows.Select(r => r.WorkstationId), rows.Select(r => r.MachineId), ct);
        return new PagedResult<ProductionCorrectionDto>(rows.Select(c => new ProductionCorrectionDto(c.Id, c.FactoryId, names.Line(c.LineId), names.Ws(c.WorkstationId),
            names.Machine(c.MachineId), c.ProductionDate, c.ShiftCode, c.HourStart, c.PiecesDelta, c.Reason, c.SourceType, c.CreatedByEmail, c.CreatedByRole,
            c.CreatedAt)).ToList(), page, size, total);
    }

    // ─── Production report ─────────────────────────────────────────────────

    public Task<ProductionReportDto> ProductionAsync(AccessContext caller, IotFilter f, CancellationToken ct) => ProductionAsync(caller, f, null, ct);

    /// <param name="calendar">The factory's calendar when the caller already loaded it (for the same factory filter).</param>
    private async Task<ProductionReportDto> ProductionAsync(AccessContext caller, IotFilter f, ShiftCalendar? calendar, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var cal = calendar ?? await CalendarForAsync(caller, f.FactoryId, ct);
        var to = f.To ?? now;
        var from = f.From ?? cal.DayStartUtc(DateOnly.FromDateTime(cal.Local(to)));
        if (to <= from) to = from.AddMinutes(1);
        if (to - from > TimeSpan.FromDays(MaxRangeDays)) from = to.AddDays(-MaxRangeDays);
        var source = IotQueries.SourceOf(f.Source);

        // First round, all independent: the counts by line, workstation, machine, shift and day, the
        // hourly points, the corrections and the machines in the filter. With lanes side by side.
        IQueryable<ProductionCounterEvent> Events(IotQueryService svc) => svc.Counts(caller, f).Where(e => e.OccurredAt >= from && e.OccurredAt < to && e.Pieces > 0);
        var withHourly = to - from <= TimeSpan.FromDays(MaxHourlyDays);
        var fromDay = DateOnly.FromDateTime(cal.Local(from));
        var toDay = DateOnly.FromDateTime(cal.Local(to));
        List<(string Key, long N)> byLine = new();
        List<(Guid Key, long N)> byWs = new(), byMachine = new();
        List<(string? Key, long N)> byShift = new();
        List<(DateOnly Key, long N)> byDay = new();
        List<(DateTimeOffset OccurredAt, int Pieces)> points = new();
        List<ProductionCorrection> corr = new();
        List<Machine> machineRows = new();
        var round1 = new List<Func<IotQueryService, Task>>
        {
            async svc => byLine = (await Events(svc).GroupBy(e => e.LineId).Select(g => new { g.Key, N = g.Sum(x => (long)x.Pieces) }).ToListAsync(ct))
                .Select(x => (x.Key, x.N)).ToList(),
            async svc => byWs = (await Events(svc).Where(e => e.WorkstationId != null).GroupBy(e => e.WorkstationId!.Value).Select(g => new { g.Key, N = g.Sum(x => (long)x.Pieces) }).ToListAsync(ct))
                .Select(x => (x.Key, x.N)).ToList(),
            async svc => byMachine = (await Events(svc).Where(e => e.MachineId != null).GroupBy(e => e.MachineId!.Value).Select(g => new { g.Key, N = g.Sum(x => (long)x.Pieces) }).ToListAsync(ct))
                .Select(x => (x.Key, x.N)).ToList(),
            async svc => byShift = (await Events(svc).GroupBy(e => e.ShiftCode).Select(g => new { g.Key, N = g.Sum(x => (long)x.Pieces) }).ToListAsync(ct))
                .Select(x => (x.Key, x.N)).ToList(),
            async svc => byDay = (await Events(svc).GroupBy(e => e.ProductionDate).Select(g => new { g.Key, N = g.Sum(x => (long)x.Pieces) }).ToListAsync(ct))
                .Select(x => (x.Key, x.N)).ToList(),
            async svc =>
            {
                // Corrections: by production date (and hour, when given) inside the range.
                var corrections = IotQueries.CorrectionsInScope(svc._db, caller).Where(c => c.SourceType == source && c.ProductionDate >= fromDay && c.ProductionDate <= toDay);
                if (f.FactoryId is { } fid) corrections = corrections.Where(c => c.FactoryId == fid);
                if (!string.IsNullOrWhiteSpace(f.LineId)) { var l = f.LineId.Trim(); corrections = corrections.Where(c => c.LineId == l); }
                if (f.WorkstationId is { } wsf) corrections = corrections.Where(c => c.WorkstationId == wsf);
                if (f.MachineId is { } mf) corrections = corrections.Where(c => c.MachineId == mf);
                if (f.ShiftId is { } sf) corrections = corrections.Where(c => c.ShiftId == sf);
                if (f.DeviceId is not null) corrections = corrections.Where(_ => false); // corrections aren't per device
                corr = await corrections.ToListAsync(ct);
            },
            // Machine running time and downtime are for the machines in the filter.
            async svc => machineRows = await svc.Machines(caller, f with { Source = source, State = null, Search = null }).OrderBy(m => m.Code).Take(500).ToListAsync(ct),
        };
        // Hourly buckets only for short ranges (the rows are read and bucketed here).
        if (withHourly)
            round1.Add(async svc => points = (await Events(svc).Select(e => new { e.OccurredAt, e.Pieces }).ToListAsync(ct)).Select(x => (x.OccurredAt, x.Pieces)).ToList());
        await RunSectionsAsync(round1, ct);
        var counted = byLine.Sum(x => x.N);

        var hourly = new List<BucketCount>();
        if (withHourly)
        {
            var buckets = new SortedDictionary<DateTimeOffset, long>();
            for (var h = Hour(from); h < to; h = h.AddHours(1)) buckets[h] = 0;
            foreach (var p in points) { var h = Hour(p.OccurredAt); buckets[h] = buckets.GetValueOrDefault(h) + p.Pieces; }
            hourly = buckets.Select(b => new BucketCount(b.Key, cal.Local(b.Key).ToString("HH:00", CultureInfo.InvariantCulture), b.Value)).ToList();
        }
        var correctionPieces = corr.Sum(c => (long)c.PiecesDelta);

        Dictionary<TK, long> Merge<TK>(IEnumerable<(TK Key, long N)> a, IEnumerable<(TK Key, long N)> b) where TK : notnull
        {
            var d = new Dictionary<TK, long>();
            foreach (var (k, n) in a.Concat(b)) d[k] = d.GetValueOrDefault(k) + n;
            return d;
        }
        var lines = Merge(byLine.Select(x => (x.Key, x.N)), corr.Select(c => (c.LineId, (long)c.PiecesDelta)));
        var wss = Merge(byWs.Select(x => (x.Key, x.N)), corr.Where(c => c.WorkstationId != null).Select(c => (c.WorkstationId!.Value, (long)c.PiecesDelta)));
        var machinesCount = Merge(byMachine.Select(x => (x.Key, x.N)), corr.Where(c => c.MachineId != null).Select(c => (c.MachineId!.Value, (long)c.PiecesDelta)));
        var shifts = Merge(byShift.Select(x => (x.Key ?? "", x.N)), corr.Select(c => (c.ShiftCode ?? "", (long)c.PiecesDelta)));
        var days = Merge(byDay.Select(x => (x.Key, x.N)), corr.Select(c => (c.ProductionDate, (long)c.PiecesDelta)));
        foreach (var c in corr.Where(c => c.HourStart is not null))
        {
            var h = Hour(c.HourStart!.Value);
            var i = hourly.FindIndex(b => b.Start == h);
            if (i >= 0) hourly[i] = hourly[i] with { Pieces = hourly[i].Pieces + c.PiecesDelta };
        }

        var seconds = (Min(to, now) - from).TotalSeconds;
        // Second round, also independent: names, shift names and the machines' running time.
        NameSet names = new();
        Dictionary<string, string> shiftNames = new();
        IReadOnlyList<MachineMetricsDto> metrics = Array.Empty<MachineMetricsDto>();
        var shiftCodes = shifts.Keys.ToList();
        await RunSectionsAsync(new List<Func<IotQueryService, Task>>
        {
            async svc => names = await svc.NamesAsync(lines.Keys, wss.Keys.Select(x => (Guid?)x), machinesCount.Keys.Select(x => (Guid?)x), ct),
            async svc =>
            {
                // The first shift of each code, as FirstOrDefault picked before.
                foreach (var s in await svc._db.Shifts.AsNoTracking().Where(s => shiftCodes.Contains(s.Code)).Select(s => new { s.Code, s.Name }).ToListAsync(ct))
                    shiftNames.TryAdd(s.Code, s.Name);
            },
            async svc => metrics = await svc.MachineMetricsAsync(machineRows, from, Min(to, now), source, true, ct, machinesCount),
        }, ct);

        var total = counted + correctionPieces;
        return new ProductionReportDto(from, to, source, cal.TimeZone.Id, total, counted, correctionPieces, IotMetrics.RatePerHour(total, seconds),
            lines.OrderByDescending(x => x.Value).Select(x => new GroupCount(x.Key, names.Line(x.Key)?.Name ?? x.Key, x.Value, IotMetrics.RatePerHour(x.Value, seconds))).ToList(),
            wss.OrderByDescending(x => x.Value).Select(x => new GroupCount(x.Key.ToString(), names.Ws(x.Key)?.Code ?? "?", x.Value, IotMetrics.RatePerHour(x.Value, seconds))).ToList(),
            machinesCount.OrderByDescending(x => x.Value).Select(x => new GroupCount(x.Key.ToString(), names.Machine(x.Key)?.Code ?? "?", x.Value, IotMetrics.RatePerHour(x.Value, seconds))).ToList(),
            shifts.OrderBy(x => x.Key).Select(x => new GroupCount(x.Key, x.Key == "" ? "Outside shifts" : shiftNames.GetValueOrDefault(x.Key) ?? x.Key,
                x.Value, null)).ToList(),
            hourly,
            days.OrderBy(x => x.Key).Select(x => new BucketCount(cal.DayStartUtc(x.Key), x.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), x.Value)).ToList(),
            metrics, metrics.Sum(m => m.RunningSeconds), metrics.Sum(m => m.IdleSeconds), metrics.Sum(m => m.DowntimeSeconds),
            (source == IotSourceTypes.Simulated ? "SIMULATED production from the IoT simulator, not real output. " : "") + SeparationNote +
            " Counts come from production counters under each machine's counting rule; camera activity predictions are never used as production quantity.");
    }

    private async Task<IReadOnlyList<MachineMetricsDto>> MachineMetricsAsync(IReadOnlyList<Machine> machines, DateTimeOffset from, DateTimeOffset to, string source,
        bool withPieces, CancellationToken ct, Dictionary<Guid, long>? pieces = null)
    {
        if (machines.Count == 0) return Array.Empty<MachineMetricsDto>();
        var ids = machines.Select(m => m.Id).ToList();
        var inRange = await _db.MachineStateTransitions.AsNoTracking()
            .Where(t => ids.Contains(t.MachineId) && t.SourceType == source && t.OccurredAt > from && t.OccurredAt < to)
            .Select(t => new { t.MachineId, t.OccurredAt, t.ToState }).ToListAsync(ct);
        var before = await _db.MachineStateTransitions.AsNoTracking()
            .Where(t => ids.Contains(t.MachineId) && t.SourceType == source && t.OccurredAt <= from)
            .GroupBy(t => t.MachineId)
            .Select(g => g.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).Select(x => new { x.MachineId, x.ToState }).First())
            .ToListAsync(ct);
        if (withPieces && pieces is null)
            pieces = await _db.ProductionCounterEvents.AsNoTracking()
                .Where(e => e.MachineId != null && ids.Contains(e.MachineId.Value) && e.SourceType == source && e.OccurredAt >= from && e.OccurredAt < to)
                .GroupBy(e => e.MachineId!.Value).Select(g => new { g.Key, N = g.Sum(x => (long)x.Pieces) }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var names = await NamesAsync(Array.Empty<string>(), machines.Select(m => m.WorkstationId), Array.Empty<Guid?>(), ct);
        var changes = inRange.ToLookup(t => t.MachineId, t => (t.OccurredAt, t.ToState));
        var startStates = before.ToDictionary(b => b.MachineId, b => b.ToState);
        return machines.Select(m =>
        {
            var totals = IotMetrics.Durations(startStates.GetValueOrDefault(m.Id), changes[m.Id], from, to);
            var n = withPieces ? pieces!.GetValueOrDefault(m.Id) : 0;
            var ws = names.WsRow(m.WorkstationId);
            return new MachineMetricsDto(m.Id, m.Code, ws is null ? null : names.Line(ws.LineId), ws is null ? null : new MonRef(ws.Id, ws.Code, ws.Name), n,
                totals.Running, totals.Idle, totals.Downtime, totals.Of(MachineStates.Stopped), totals.Of(MachineStates.Error), totals.Of(MachineStates.Offline),
                totals.Of(MachineStates.Unknown), totals.Of(MachineStates.Maintenance), withPieces ? IotMetrics.RatePerRunningHour(n, totals.Running) : null,
                totals.CoveredSeconds < 1 ? null : Math.Round(totals.Running / totals.CoveredSeconds, 3));
        }).ToList();
    }

    // ─── Devices ───────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<DeviceIotDto>> DevicesAsync(AccessContext caller, IotFilter f, CancellationToken ct)
    {
        var q = DeviceQueries.InScope(_db, caller).Where(d => d.Category != DeviceCategories.Camera);
        if (f.FactoryId is { } fid) q = q.Where(d => d.FactoryId == fid);
        if (f.MachineId is { } m) q = q.Where(d => d.MachineId == m);
        if (f.WorkstationId is { } w) q = q.Where(d => d.WorkstationId == w || _db.Machines.Any(x => x.Id == d.MachineId && x.WorkstationId == w));
        if (!string.IsNullOrWhiteSpace(f.LineId)) { var l = f.LineId.Trim(); q = q.Where(d => d.LineId == l); }
        if (IotSourceTypes.Parse(f.Source) is { } s) q = q.Where(d => d.IsSimulated == (s == IotSourceTypes.Simulated));
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var p = "%" + f.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(d => EF.Functions.ILike(d.Code, p, "\\") || EF.Functions.ILike(d.Name, p, "\\"));
        }
        var rows = await q.OrderBy(d => d.Code).Take(500).ToListAsync(ct);
        return await IotQueries.DeviceDtosAsync(_db, rows, _options.Mqtt.TopicPrefix, ct, _lanes);
    }

    public async Task<AccessResult<DeviceIotDto>> DeviceAsync(AccessContext caller, Guid deviceId, CancellationToken ct)
    {
        var d = await DeviceQueries.InScope(_db, caller).FirstOrDefaultAsync(x => x.Id == deviceId, ct);
        if (d is null) return AccessResult<DeviceIotDto>.NotFound("device_not_found", "Device not found.");
        return AccessResult<DeviceIotDto>.Ok((await IotQueries.DeviceDtosAsync(_db, new[] { d }, _options.Mqtt.TopicPrefix, ct))[0]);
    }

    // ─── Mapping ───────────────────────────────────────────────────────────

    private async Task<ShiftCalendar> CalendarForAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var fid = factoryId ?? caller.FactoryIds.OrderBy(x => x).FirstOrDefault();
        return await IotQueries.CalendarAsync(_db, fid, ct, _lanes);
    }

    private static DateTimeOffset Hour(DateTimeOffset t)
    {
        var u = t.ToUniversalTime();
        return new DateTimeOffset(u.Year, u.Month, u.Day, u.Hour, 0, 0, TimeSpan.Zero);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private sealed class NameSet
    {
        public Dictionary<string, string> Lines = new();
        public Dictionary<Guid, Workstation> Workstations = new();
        public Dictionary<Guid, (string Code, string? Type)> Machines = new();
        public MonLine? Line(string? id) => id is null ? null : new MonLine(id, Lines.GetValueOrDefault(id, id));
        public Workstation? WsRow(Guid? id) => id is { } g ? Workstations.GetValueOrDefault(g) : null;
        public MonRef? Ws(Guid? id) => WsRow(id) is { } w ? new MonRef(w.Id, w.Code, w.Name) : null;
        public MonRef? Machine(Guid? id) => id is { } g && Machines.TryGetValue(g, out var m) ? new MonRef(g, m.Code, m.Type) : null;
    }

    private async Task<NameSet> NamesAsync(IEnumerable<string?> lineIds, IEnumerable<Guid?> wsIds, IEnumerable<Guid?> machineIds, CancellationToken ct)
    {
        var n = new NameSet();
        var w = wsIds.Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        if (w.Count > 0) n.Workstations = await _db.Workstations.AsNoTracking().Where(x => w.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var l = lineIds.Where(x => x is not null).Select(x => x!).Concat(n.Workstations.Values.Select(x => x.LineId)).Distinct().ToList();
        if (l.Count > 0) n.Lines = await _db.ProductionLines.AsNoTracking().Where(x => l.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var m = machineIds.Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        if (m.Count > 0)
            n.Machines = (await _db.Machines.AsNoTracking().Where(x => m.Contains(x.Id)).Select(x => new { x.Id, x.Code, x.MachineType }).ToListAsync(ct))
                .ToDictionary(x => x.Id, x => (x.Code, x.MachineType));
        return n;
    }

    private async Task<IReadOnlyList<StateTransitionDto>> TransitionDtosAsync(IReadOnlyList<MachineStateTransition> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return Array.Empty<StateTransitionDto>();
        var machineIds = rows.Select(r => r.MachineId).Distinct().ToList();
        var oldest = rows.Min(r => r.OccurredAt);
        // The next transition of each machine ends the state: read the following changes once.
        var following = await _db.MachineStateTransitions.AsNoTracking().Where(t => machineIds.Contains(t.MachineId) && t.OccurredAt >= oldest)
            .Select(t => new { t.Id, t.MachineId, t.OccurredAt }).ToListAsync(ct);
        var devIds = rows.Where(r => r.DeviceId != null).Select(r => r.DeviceId!.Value).Distinct().ToList();
        var devices = await _db.Devices.AsNoTracking().Where(d => devIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        var names = await NamesAsync(Array.Empty<string>(), Array.Empty<Guid?>(), machineIds.Select(x => (Guid?)x), ct);
        var now = DateTimeOffset.UtcNow;
        return rows.Select(r =>
        {
            var next = following.Where(x => x.MachineId == r.MachineId && (x.OccurredAt > r.OccurredAt || (x.OccurredAt == r.OccurredAt && x.Id > r.Id)))
                .OrderBy(x => x.OccurredAt).ThenBy(x => x.Id).FirstOrDefault();
            var end = next?.OccurredAt ?? now;
            return new StateTransitionDto(r.Id, r.MachineId, names.Machine(r.MachineId)?.Code ?? "?", r.FromState, r.ToState, r.Reason, r.Trigger, r.SourceType,
                r.DeviceId is { } d ? devices.GetValueOrDefault(d) : null, r.OccurredAt, Math.Max(0, (end - r.OccurredAt).TotalSeconds));
        }).ToList();
    }

    private async Task<IReadOnlyList<TelemetryDto>> TelemetryDtosAsync(IReadOnlyList<MachineTelemetry> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return Array.Empty<TelemetryDto>();
        var devIds = rows.Select(r => r.DeviceId).Distinct().ToList();
        var devices = await _db.Devices.AsNoTracking().Where(d => devIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        return rows.Select(t => new TelemetryDto(t.Id, t.DeviceId, devices.GetValueOrDefault(t.DeviceId, "?"), t.ReportedState, t.PowerWatts, t.CurrentAmps,
            t.TemperatureC, t.VibrationMmS, t.ErrorCode, t.Metrics is null ? null : MonitoringQueries.Json(t.Metrics), t.SourceType, t.Transport, t.Outcome,
            t.MessageId, t.OccurredAt, t.ReceivedAt)).ToList();
    }

    private async Task<IReadOnlyList<CounterEventDto>> CounterDtosAsync(IReadOnlyList<ProductionCounterEvent> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return Array.Empty<CounterEventDto>();
        var devIds = rows.Select(r => r.DeviceId).Distinct().ToList();
        var devices = await _db.Devices.AsNoTracking().Where(d => devIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        var names = await NamesAsync(rows.Select(r => (string?)r.LineId), rows.Select(r => r.WorkstationId), rows.Select(r => r.MachineId), ct);
        return rows.Select(e => new CounterEventDto(e.Id, e.DeviceId, devices.GetValueOrDefault(e.DeviceId, "?"), names.Machine(e.MachineId), names.Ws(e.WorkstationId),
            names.Line(e.LineId), e.CounterMode, e.RawValue, e.Pulses, e.Pieces, e.Status, e.Note, e.ShiftCode, e.ProductionDate, e.SourceType, e.Transport,
            e.MessageId, e.OccurredAt, e.ReceivedAt)).ToList();
    }
}
