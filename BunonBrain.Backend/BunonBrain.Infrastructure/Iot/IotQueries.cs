using System.Text.Json;
using BunonBrain.Application.Access;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Devices;
using BunonBrain.Application.Dtos.Iot;
using BunonBrain.Application.Dtos.Monitoring;
using BunonBrain.Application.Iot;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Iot;

/// <summary>
/// Reach and mapping shared by the IoT services. Machines: Super Admin every
/// factory, factory roles their factories, line roles the machines standing
/// at workstations of their lines. Seeing machines needs monitoring.view,
/// devices.view or production.view; production counts need production.view
/// or monitoring.view; configuration needs devices.manage at factory level.
/// </summary>
public static class IotQueries
{
    /// <summary>The service identity the MQTT bridge, device keys and the simulator act as (never a person).</summary>
    public static readonly Guid ServiceId = new("6b1f1c7e-0c2d-4f7a-9d3e-10f0a0b0c0d1");
    public const string ServiceName = "iot-pipeline";

    public static bool CanSeeMachines(AccessContext c) => c.HasAny(Permissions.MonitoringView, Permissions.DevicesView, Permissions.ProductionView);
    public static bool CanSeeProduction(AccessContext c) => c.HasAny(Permissions.ProductionView, Permissions.MonitoringView);
    public static bool CanConfigure(AccessContext c, Guid factoryId) =>
        c.Has(Permissions.DevicesManage) && c.Scope >= RoleScope.Factory && c.CanAccessFactory(factoryId);
    public static bool CanCorrect(AccessContext c, Guid factoryId) =>
        c.Has(Permissions.ProductionManage) && c.Scope >= RoleScope.Factory && c.CanAccessFactory(factoryId);

    /// <summary>A service caller limited to one factory, for pipeline steps that reuse services written for callers.</summary>
    public static AccessContext Service(Guid factoryId, string actor) =>
        new(ServiceId, actor, Array.Empty<string>(), new[] { Permissions.DevicesManage, Permissions.DevicesView }, new[] { factoryId }, Array.Empty<string>(),
            serviceName: ServiceName);

    public static IQueryable<Machine> MachinesInScope(BunonBrainDbContext db, AccessContext caller)
    {
        var all = db.Machines.AsNoTracking();
        if (!CanSeeMachines(caller)) return all.Where(_ => false);
        var factories = caller.FactoryIds.ToList();
        var lines = caller.LineIds.ToList();
        return caller.Scope switch
        {
            RoleScope.Platform => all,
            RoleScope.Factory => all.Where(m => factories.Contains(m.FactoryId)),
            RoleScope.Line => all.Where(m => factories.Contains(m.FactoryId) && m.WorkstationId != null
                                             && db.Workstations.Any(w => w.Id == m.WorkstationId && lines.Contains(w.LineId))),
            _ => all.Where(_ => false),
        };
    }

    public static IQueryable<ProductionCounterEvent> CountsInScope(BunonBrainDbContext db, AccessContext caller)
    {
        var all = db.ProductionCounterEvents.AsNoTracking();
        if (!CanSeeProduction(caller)) return all.Where(_ => false);
        var factories = caller.FactoryIds.ToList();
        var lines = caller.LineIds.ToList();
        return caller.Scope switch
        {
            RoleScope.Platform => all,
            RoleScope.Factory => all.Where(e => factories.Contains(e.FactoryId)),
            RoleScope.Line => all.Where(e => factories.Contains(e.FactoryId) && lines.Contains(e.LineId)),
            _ => all.Where(_ => false),
        };
    }

    public static IQueryable<ProductionCorrection> CorrectionsInScope(BunonBrainDbContext db, AccessContext caller)
    {
        var all = db.ProductionCorrections.AsNoTracking();
        if (!CanSeeProduction(caller)) return all.Where(_ => false);
        var factories = caller.FactoryIds.ToList();
        var lines = caller.LineIds.ToList();
        return caller.Scope switch
        {
            RoleScope.Platform => all,
            RoleScope.Factory => all.Where(e => factories.Contains(e.FactoryId)),
            RoleScope.Line => all.Where(e => factories.Contains(e.FactoryId) && lines.Contains(e.LineId)),
            _ => all.Where(_ => false),
        };
    }

    public static string SourceOf(string? source) => IotSourceTypes.Parse(source) ?? IotSourceTypes.Real;

    public static MachineRules Rules(MachineMonitoringProfile? p, Machine m) => p is null
        ? MachineRules.Defaults(MachineKinds.Guess(m.MachineType))
        : new MachineRules(p.CountingMode, p.PulsesPerPiece, p.RunningPowerWatts, p.IdlePowerWatts, p.StaleAfterSeconds, p.StopAlertAfterSeconds,
            p.LongIdleAlertSeconds, p.MaxTemperatureC, p.MaxVibrationMmS, p.CounterSilenceAlertSeconds, p.FlapTransitionsPer5Min, p.AlertsEnabled);

    public static MachineProfileDto ProfileDto(Machine m, MachineMonitoringProfile? p)
    {
        if (p is not null)
            return new MachineProfileDto(m.Id, p.MachineKind, p.CountingMode, p.PulsesPerPiece, p.RunningPowerWatts, p.IdlePowerWatts, p.StaleAfterSeconds,
                p.StopAlertAfterSeconds, p.LongIdleAlertSeconds, p.MaxTemperatureC, p.MaxVibrationMmS, p.CounterSilenceAlertSeconds, p.FlapTransitionsPer5Min,
                p.AlertsEnabled, false, p.UpdatedAt, p.UpdatedByEmail, p.Version);
        var kind = MachineKinds.Guess(m.MachineType);
        var r = MachineRules.Defaults(kind);
        return new MachineProfileDto(m.Id, kind, r.CountingMode, r.PulsesPerPiece, r.RunningPowerWatts, r.IdlePowerWatts, r.StaleAfterSeconds,
            r.StopAlertAfterSeconds, r.LongIdleAlertSeconds, r.MaxTemperatureC, r.MaxVibrationMmS, r.CounterSilenceAlertSeconds, r.FlapTransitionsPer5Min,
            r.AlertsEnabled, true, null, null, 0);
    }

    public static string[] Conditions(string? json)
    {
        try { return JsonSerializer.Deserialize<string[]>(string.IsNullOrWhiteSpace(json) ? "[]" : json) ?? Array.Empty<string>(); }
        catch (JsonException) { return Array.Empty<string>(); }
    }

    public static string DeviceTypeOf(Device d, DeviceIotConfiguration? c) => c?.DeviceType ?? IotDeviceTypes.Default(d.Category);

    public static string ProtocolOf(Device d, DeviceIotConfiguration? c) => c?.Protocol ?? (d.IsSimulated ? IotProtocols.Simulator : IotProtocols.Http);

    /// <summary>Whether a device's telemetry decides its machine's state.</summary>
    public static bool DecidesState(Device d, DeviceIotConfiguration? c) =>
        d.MachineId is not null && d.Status != DeviceStatuses.Disabled && IotDeviceTypes.MachineState.Contains(DeviceTypeOf(d, c))
        && d.Category is not (DeviceCategories.ProductionCounter or DeviceCategories.RfidReader or DeviceCategories.Camera);

    public static bool IsCounter(Device d, DeviceIotConfiguration? c) =>
        d.Status != DeviceStatuses.Disabled && (d.Category == DeviceCategories.ProductionCounter || DeviceTypeOf(d, c) == IotDeviceTypes.PieceCounter);

    public static DeviceHealth Health(Device d, DateTimeOffset now) =>
        DeviceRules.Health(d.Status, d.ConnectionStatus, d.IsSimulated, d.LastSeenAt, d.OfflineAfterSeconds, now);

    /// <summary>A machine's data source: REAL as soon as one real device is bound to it; simulated devices then can't move its state.</summary>
    public static string MachineSource(IEnumerable<Device> devices) =>
        devices.Any(d => !d.IsSimulated && d.Status != DeviceStatuses.Disabled) ? IotSourceTypes.Real : IotSourceTypes.Simulated;

    // ─── Machines ──────────────────────────────────────────────────────────

    public static async Task<IReadOnlyList<MachineDto>> MachineDtosAsync(BunonBrainDbContext db, IReadOnlyList<Machine> machines, CancellationToken ct,
        ReadLanes? lanes = null)
    {
        if (machines.Count == 0) return Array.Empty<MachineDto>();
        var now = DateTimeOffset.UtcNow;
        var ids = machines.Select(m => m.Id).ToList();
        // Three queries instead of nine: workstations with their line, department and floor names;
        // each machine's state, profile and factory code; the machines' devices with their IoT settings.
        var wsIds = machines.Where(m => m.WorkstationId != null).Select(m => m.WorkstationId!.Value).Distinct().ToList();
        // The three reads are independent: side by side when lanes are there, one after another otherwise.
        var reads = ReadLanes.Start(lanes, db, ct);
        var wsRowsT = reads.Run(x => x.Workstations.AsNoTracking().Where(w => wsIds.Contains(w.Id))
            .Select(w => new
            {
                W = w,
                Line = x.ProductionLines.Where(l => l.Id == w.LineId).Select(l => l.Name).FirstOrDefault(),
                Dept = x.Departments.Where(d => d.Id == w.DepartmentId).Select(d => d.Name).FirstOrDefault(),
                Floor = x.ProductionFloors.Where(pf => pf.Id == w.FloorId).Select(pf => pf.Name).FirstOrDefault(),
            }).ToListAsync(ct));
        var perMachineT = reads.Run(x => x.Machines.AsNoTracking().Where(m => ids.Contains(m.Id))
            .Select(m => new
            {
                m.Id,
                m.FactoryId,
                Factory = x.Factories.Where(f => f.Id == m.FactoryId).Select(f => f.Code).FirstOrDefault(),
                State = x.MachineStates.FirstOrDefault(s => s.MachineId == m.Id),
                Profile = x.MachineMonitoringProfiles.FirstOrDefault(p => p.MachineId == m.Id),
            }).ToListAsync(ct));
        var devRowsT = reads.Run(x => (from d in x.Devices.AsNoTracking()
                             where d.MachineId != null && ids.Contains(d.MachineId.Value)
                             join c in x.DeviceIotConfigurations.AsNoTracking() on d.Id equals c.DeviceId into cj
                             from c in cj.DefaultIfEmpty()
                             select new { D = d, C = c }).ToListAsync(ct));
        await Task.WhenAll(wsRowsT, perMachineT, devRowsT);
        var (wsRows, perMachine, devRows) = (wsRowsT.Result, perMachineT.Result, devRowsT.Result);
        var workstations = wsRows.ToDictionary(x => x.W.Id, x => x.W);
        var lines = new Dictionary<string, string>();
        var departments = new Dictionary<Guid, string>();
        var floors = new Dictionary<Guid, string>();
        foreach (var x in wsRows)
        {
            if (x.Line is not null) lines[x.W.LineId] = x.Line;
            if (x.Dept is not null) departments[x.W.DepartmentId] = x.Dept;
            if (x.Floor is not null && x.W.FloorId is { } fl) floors[fl] = x.Floor;
        }

        var states = perMachine.Where(x => x.State is not null).ToDictionary(x => x.Id, x => x.State!);
        var profiles = perMachine.Where(x => x.Profile is not null).ToDictionary(x => x.Id, x => x.Profile!);
        var factories = new Dictionary<Guid, string>();
        foreach (var x in perMachine) if (x.Factory is not null) factories[x.FactoryId] = x.Factory;

        var devices = devRows.Select(x => x.D).ToList();
        var configs = devRows.Where(x => x.C != null).ToDictionary(x => x.D.Id, x => x.C!);

        return machines.Select(m =>
        {
            Workstation? ws = m.WorkstationId is { } w ? workstations.GetValueOrDefault(w) : null;
            states.TryGetValue(m.Id, out var s);
            profiles.TryGetValue(m.Id, out var p);
            var mine = devices.Where(d => d.MachineId == m.Id).OrderBy(d => d.Code).ToList();
            var devDtos = mine.Select(d =>
            {
                configs.TryGetValue(d.Id, out var c);
                var h = Health(d, now);
                var type = DeviceTypeOf(d, c);
                return new MachineDeviceDto(d.Id, d.Code, d.Name, d.Category, type, IotDeviceTypes.Label(type), ProtocolOf(d, c), d.IsSimulated, h.Health, h.Label,
                    d.LastHeartbeatAt, d.LastSeenAt, d.FirmwareVersion, IsCounter(d, c), DecidesState(d, c));
            }).ToList();
            var monitored = devDtos.Any(d => d.DecidesState || d.IsCounter);
            var lastHeartbeat = mine.Where(d => d.LastHeartbeatAt != null).Select(d => d.LastHeartbeatAt).DefaultIfEmpty(null).Max();
            var simulated = mine.Count > 0 && MachineSource(mine) == IotSourceTypes.Simulated;
            return new MachineDto(m.Id, m.Code, m.MachineType, p?.MachineKind ?? MachineKinds.Guess(m.MachineType), m.FactoryId,
                factories.GetValueOrDefault(m.FactoryId, "?"),
                ws is null ? null : new MonRef(ws.Id, ws.Code, ws.Name),
                ws is null ? null : new MonLine(ws.LineId, lines.GetValueOrDefault(ws.LineId, ws.LineId)),
                ws is null ? null : departments.GetValueOrDefault(ws.DepartmentId),
                ws?.FloorId is { } fl ? floors.GetValueOrDefault(fl) : null,
                m.IsActive, monitored,
                s?.State ?? MachineStates.Unknown, s?.Since, s?.Reason ?? (monitored ? "No telemetry received yet" : "No machine sensor bound to this machine"),
                s?.SourceType, simulated, s?.PowerWatts, s?.CurrentAmps, s?.TemperatureC, s?.VibrationMmS, s?.ReadingsAt, s?.LastTelemetryAt, lastHeartbeat,
                s?.LastCountAt, s?.ErrorCode, s?.InMaintenance ?? false, s?.MaintenanceReason, Conditions(s?.ActiveConditions), devDtos);
        }).ToList();
    }

    public static async Task<IReadOnlyList<DeviceIotDto>> DeviceDtosAsync(BunonBrainDbContext db, IReadOnlyList<Device> devices, string? topicPrefix,
        CancellationToken ct, ReadLanes? lanes = null)
    {
        if (devices.Count == 0) return Array.Empty<DeviceIotDto>();
        var now = DateTimeOffset.UtcNow;
        var ids = devices.Select(d => d.Id).ToList();
        var machineIds = devices.Where(d => d.MachineId != null).Select(d => d.MachineId!.Value).Distinct().ToList();
        var deviceWsIds = devices.Where(d => d.WorkstationId != null).Select(d => d.WorkstationId!.Value).Distinct().ToList();
        var deviceLineIds = devices.Where(d => d.LineId != null).Select(d => d.LineId!).Distinct().ToList();
        var factoryIds = devices.Select(d => d.FactoryId).Distinct().ToList();
        var since = now.AddHours(-1);

        // The same rows as before, read side by side: gateways come with their
        // configuration, and workstations and lines follow the machines in SQL.
        IQueryable<Workstation> WsQ(BunonBrainDbContext x) => x.Workstations.AsNoTracking()
            .Where(w => deviceWsIds.Contains(w.Id) || x.Machines.Any(m => machineIds.Contains(m.Id) && m.WorkstationId == w.Id));
        var p = ReadLanes.Start(lanes, db, ct);
        var configsT = p.Run(x => x.DeviceIotConfigurations.AsNoTracking().Where(c => ids.Contains(c.DeviceId))
            .Select(c => new { C = c, Gw = x.Devices.Where(g => g.Id == c.GatewayDeviceId).Select(g => new { g.Code, g.Name }).FirstOrDefault() })
            .ToListAsync(ct));
        var machinesT = p.Run(x => x.Machines.AsNoTracking().Where(m => machineIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct));
        var workstationsT = p.Run(x => { var wsQ = WsQ(x); return wsQ.ToDictionaryAsync(w => w.Id, ct); });
        var linesT = p.Run(x =>
        {
            var wsQ = WsQ(x);
            return x.ProductionLines.AsNoTracking().Where(l => deviceLineIds.Contains(l.Id) || wsQ.Any(w => w.LineId == l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        });
        var factoriesT = p.Run(x => x.Factories.AsNoTracking().Where(f => factoryIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Code, ct));
        var telemetryT = p.Run(x => x.MachineTelemetry.AsNoTracking().Where(t => ids.Contains(t.DeviceId) && t.ReceivedAt >= since)
            .GroupBy(t => t.DeviceId).Select(g => new { g.Key, N = g.LongCount() }).ToDictionaryAsync(r => r.Key, r => r.N, ct));
        var countsT = p.Run(x => x.ProductionCounterEvents.AsNoTracking().Where(t => ids.Contains(t.DeviceId) && t.ReceivedAt >= since)
            .GroupBy(t => t.DeviceId).Select(g => new { g.Key, N = g.LongCount() }).ToDictionaryAsync(r => r.Key, r => r.N, ct));
        await Task.WhenAll(configsT, machinesT, workstationsT, linesT, factoriesT, telemetryT, countsT);

        var configRows = configsT.Result;
        var configs = configRows.ToDictionary(r => r.C.DeviceId, r => r.C);
        var gateways = new Dictionary<Guid, (string Code, string Name)>();
        foreach (var r in configRows)
            if (r.C.GatewayDeviceId is { } gid && r.Gw is not null) gateways[gid] = (r.Gw.Code, r.Gw.Name);
        var machines = machinesT.Result;
        var workstations = workstationsT.Result;
        var lines = linesT.Result;
        var factories = factoriesT.Result;
        var telemetry = telemetryT.Result;
        var counts = countsT.Result;

        return devices.Select(d =>
        {
            configs.TryGetValue(d.Id, out var c);
            var h = Health(d, now);
            var type = DeviceTypeOf(d, c);
            Machine? m = d.MachineId is { } mid ? machines.GetValueOrDefault(mid) : null;
            var wsId = m?.WorkstationId ?? d.WorkstationId;
            Workstation? ws = wsId is { } w ? workstations.GetValueOrDefault(w) : null;
            var lineId = ws?.LineId ?? d.LineId;
            var factory = factories.GetValueOrDefault(d.FactoryId, "?");
            var topics = ProtocolOf(d, c) == IotProtocols.Mqtt
                ? new List<string>
                {
                    IotTopics.Device(topicPrefix, factory, d.Code, IotTopics.Telemetry),
                    IotTopics.Device(topicPrefix, factory, d.Code, IotTopics.Status),
                    IotTopics.Device(topicPrefix, factory, d.Code, IotTopics.Heartbeat),
                }
                : new List<string>();
            if (topics.Count > 0 && IsCounter(d, c) && m is not null) topics.Add(IotTopics.Machine(topicPrefix, factory, m.Code));
            return new DeviceIotDto(d.Id, d.Code, d.Name, d.Category, d.FactoryId, factory, d.IsSimulated, c is not null, type, IotDeviceTypes.Label(type),
                ProtocolOf(d, c), c?.ConnectionVia ?? IotConnectionVia.Direct,
                c?.GatewayDeviceId is { } g && gateways.TryGetValue(g, out var gw) ? new MonRef(g, gw.Code, gw.Name) : null,
                c?.MqttClientId, c?.TelemetryIntervalSeconds, DeviceRules.ReadMetadata(c?.Settings),
                m is null ? null : new MonRef(m.Id, m.Code, m.MachineType),
                ws is null ? null : new MonRef(ws.Id, ws.Code, ws.Name),
                lineId is null ? null : new MonLine(lineId, lines.GetValueOrDefault(lineId, lineId)),
                d.Status, h.Health, h.Label, d.LastHeartbeatAt, d.LastSeenAt, d.FirmwareVersion, d.CreatedAt,
                c?.KeyHash is not null, c?.KeyPrefix, c?.KeyIssuedAt, topics,
                telemetry.GetValueOrDefault(d.Id) + counts.GetValueOrDefault(d.Id), c?.Version ?? 0);
        }).ToList();
    }

    // ─── Shift calendar ────────────────────────────────────────────────────

    public static async Task<ShiftCalendar> CalendarAsync(BunonBrainDbContext db, Guid factoryId, CancellationToken ct, ReadLanes? lanes = null)
    {
        // The time zone and the shifts side by side when lanes are there.
        var reads = ReadLanes.Start(lanes, db, ct);
        var tzT = reads.Run(x => x.AttendancePolicies.AsNoTracking().Where(p => p.FactoryId == factoryId).Select(p => p.TimeZoneId).FirstOrDefaultAsync(ct));
        var shiftsT = reads.Run(x => x.Shifts.AsNoTracking().Include(s => s.Breaks).Where(s => s.FactoryId == factoryId && s.IsActive).ToListAsync(ct));
        await Task.WhenAll(tzT, shiftsT);
        var tzId = tzT.Result;
        var tz = AttendanceRules.ResolveTimeZone(tzId ?? "Asia/Dhaka") ?? AttendanceRules.ResolveTimeZone("Asia/Dhaka") ?? TimeZoneInfo.Utc;
        var shifts = shiftsT.Result;
        return new ShiftCalendar(shifts.Select(s => new ShiftWindow(s.Id, s.Code, s.Name, s.StartLocal, s.EndLocal, s.WorkingDays,
            s.Breaks.Select(b => (b.StartLocal, b.DurationMinutes)).ToList())).ToList(), tz);
    }
}
