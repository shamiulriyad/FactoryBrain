using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Cameras;
using BunonBrain.Application.Devices;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Monitoring;
using BunonBrain.Application.Monitoring;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Cameras;
using BunonBrain.Infrastructure.Devices;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Workers;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Monitoring;

/// <summary>
/// The central monitoring room (see <see cref="IMonitoringRoomService"/>).
/// Camera connection comes from each camera's health device (real or
/// SIMULATED, never mixed); a camera without one is UNKNOWN. A camera's AI
/// status says whether the computer-vision service has reported on it
/// recently; activity figures are predictions about temporary tracks.
/// </summary>
public sealed class MonitoringRoomService : IMonitoringRoomService
{
    public const string AiStatus = "NOT_CONNECTED";
    public const string AiMessage =
        "The computer-vision service has not reported on this camera. Vision events shown here come from the monitoring simulator " +
        "(labelled SIMULATED) or from producers using the ingestion API.";
    public static readonly TimeSpan CvActiveWindow = TimeSpan.FromMinutes(5);

    /// <summary>CONNECTED when the computer-vision service reported on the camera in the last 5 minutes, IDLE when it did before, else NOT_CONNECTED.</summary>
    public static (string Status, string Message) CvStatus(DateTimeOffset? lastCvEventAt, bool activitySeen, DateTimeOffset now)
    {
        if (lastCvEventAt is null) return (AiStatus, AiMessage);
        var activity = activitySeen
            ? " Activity recognition (pose estimation + temporal classification) has reported predicted postures for its temporary tracks."
            : " No activity predictions have been received from it.";
        return now - lastCvEventAt.Value <= CvActiveWindow
            ? ("CONNECTED", "The computer-vision service (YOLO person detection + ByteTrack) is analysing this camera." + activity +
                            " Track ids are temporary camera numbers, not identities; activities are predictions, not verified work or performance.")
            : ("IDLE", $"The computer-vision service last reported on this camera at {lastCvEventAt.Value:u}; it is not analysing it now." + activity);
    }

    private readonly BunonBrainDbContext _db;
    private readonly ReadLanes? _lanes;
    public MonitoringRoomService(BunonBrainDbContext db, ReadLanes? lanes = null) { _db = db; _lanes = lanes; }

    // ─── Camera connection ─────────────────────────────────────────────────

    private sealed record CameraRow(Camera Camera, CameraSource? Source, Device? Health, List<string> Workstations, List<string> CoverageLines);

    private async Task<List<CameraRow>> CameraRowsAsync(IQueryable<Camera> cams, CancellationToken ct)
    {
        var list = await cams.OrderBy(c => c.Code).Take(500).ToListAsync(ct);
        var ids = list.Select(c => c.Id).ToList();
        // The cameras' sources, health devices and coverage (with each workstation's code) side by side when
        // lanes are available.
        var r = ReadLanes.Start(_lanes, _db, ct);
        var sourcesT = r.Run(db => db.CameraSources.AsNoTracking().Where(s => s.RetiredAt == null && ids.Contains(s.CameraId)).ToDictionaryAsync(s => s.CameraId, ct));
        var devicesT = r.Run(db => db.Devices.AsNoTracking().Where(d => d.CameraId != null && ids.Contains(d.CameraId.Value)).ToListAsync(ct));
        var coverageT = r.Run(db => db.CameraCoverage.AsNoTracking().Where(v => v.RemovedAt == null && ids.Contains(v.CameraId))
            .Select(v => new { v.CameraId, v.LineId, v.WorkstationId, WsCode = db.Workstations.Where(w => w.Id == v.WorkstationId).Select(w => w.Code).FirstOrDefault() })
            .ToListAsync(ct));
        await Task.WhenAll(sourcesT, devicesT, coverageT);
        var sources = sourcesT.Result;
        var devices = devicesT.Result.ToDictionary(d => d.CameraId!.Value);
        var coverage = coverageT.Result;
        return list.Select(c => new CameraRow(c, sources.GetValueOrDefault(c.Id), devices.GetValueOrDefault(c.Id),
            coverage.Where(v => v.CameraId == c.Id && v.WorkstationId != null).Select(v => v.WsCode ?? "?").OrderBy(x => x).ToList(),
            coverage.Where(v => v.CameraId == c.Id).Select(v => v.LineId).Distinct().ToList())).ToList();
    }

    public static CameraConnectionDto Connection(Camera c, Device? health, DateTimeOffset now)
    {
        if (c.Status == CameraStatuses.Inactive) return new CameraConnectionDto("INACTIVE", "Deactivated", health?.IsSimulated ?? false, false, health?.LastSeenAt, health?.Code, null);
        if (c.Status == CameraStatuses.Maintenance) return new CameraConnectionDto("MAINTENANCE", "In maintenance", health?.IsSimulated ?? false, false, health?.LastSeenAt, health?.Code, null);
        if (health is null) return new CameraConnectionDto("UNKNOWN", "No health device: connection not monitored", false, false, null, null, null);
        var h = DeviceRules.Health(health.Status, health.ConnectionStatus, health.IsSimulated, health.LastSeenAt, health.OfflineAfterSeconds, now);
        var status = h.Health switch
        {
            HealthStatuses.Online => "ONLINE",
            HealthStatuses.Offline => "OFFLINE",
            _ => "UNKNOWN",
        };
        var label = h.Label + (health.IsSimulated && status == "ONLINE" ? " · SIMULATED health, not a real connection" : "");
        return new CameraConnectionDto(status, label, health.IsSimulated, h.PhysicallyConnected, health.LastSeenAt, health.Code,
            health.LastErrorAt is not null && health.LastErrorAt > now.AddHours(-24) ? health.LastErrorMessage : null);
    }

    public static CameraFeedDto Feed(CameraSource? s)
    {
        var type = s?.SourceType ?? CameraSourceTypes.None;
        return type switch
        {
            CameraSourceTypes.RecordedVideo => new CameraFeedDto(type, "RECORDED_VIDEO", s!.VideoKey is not null, false, null, s.VideoFileName, "N/A",
                "Recorded video (prototype source). Playing it shows the recording, not a live feed."),
            CameraSourceTypes.LocalWebcam => new CameraFeedDto(type, "LOCAL_WEBCAM", false, false, s!.WebcamLabel, null, "N/A",
                "Local webcam: a preview uses the camera of the computer you are viewing on, with your permission. It is not a factory CCTV feed."),
            CameraSourceTypes.Rtsp or CameraSourceTypes.HttpStream => new CameraFeedDto(type, "LIVE_STREAM", false, false, null, null, "NOT_CHECKED",
                "A live stream is configured, but the server does not open RTSP / HTTP streams in this phase, so no live picture is shown and the connection is not checked."),
            _ => new CameraFeedDto(CameraSourceTypes.None, "NONE", false, false, null, null, "N/A", "No video source is configured for this camera."),
        };
    }

    private async Task<Dictionary<Guid, (int Active, string? Highest)>> CameraAlertsAsync(AccessContext caller, List<Guid> ids, CancellationToken ct) =>
        (await MonitoringQueries.AlertsInScope(_db, caller).Where(a => a.CameraId != null && ids.Contains(a.CameraId.Value) && AlertStatuses.Active.Contains(a.Status))
            .Select(a => new { CameraId = a.CameraId!.Value, a.Severity }).ToListAsync(ct))
        .GroupBy(a => a.CameraId)
        .ToDictionary(g => g.Key, g => (g.Count(), (string?)g.OrderByDescending(x => AlertSeverities.Rank(x.Severity)).First().Severity));

    private async Task<Dictionary<Guid, DateTimeOffset>> CameraLastEventsAsync(AccessContext caller, List<Guid> ids, CancellationToken ct) =>
        await MonitoringQueries.EventsInScope(_db, caller).Where(e => e.CameraId != null && ids.Contains(e.CameraId.Value))
            .GroupBy(e => e.CameraId!.Value).Select(g => new { g.Key, Last = g.Max(e => e.OccurredAt) }).ToDictionaryAsync(x => x.Key, x => x.Last, ct);

    private async Task<IReadOnlyList<MonitoringCameraDto>> CameraDtosAsync(AccessContext caller, List<CameraRow> rows, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var ids = rows.Select(r => r.Camera.Id).ToList();
        var floorIds = rows.Select(r => r.Camera.FloorId).Distinct().ToList();
        var lineIds = rows.Where(r => r.Camera.LineId != null).Select(r => r.Camera.LineId!).Distinct().ToList();
        // Independent reads, side by side when lanes are available (copies on a lane have none of their own).
        var p = ReadLanes.Start(_lanes, _db, ct);
        var factoriesT = p.Run(db => db.Factories.AsNoTracking().ToDictionaryAsync(f => f.Id, f => f.Code, ct));
        var floorsT = p.Run(db => db.ProductionFloors.AsNoTracking().Where(f => floorIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Name, ct));
        var linesT = p.Run(db => db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct));
        var zonesT = p.Run(db => db.CameraZones.AsNoTracking().Where(z => z.IsActive && ids.Contains(z.CameraId)).GroupBy(z => z.CameraId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct));
        var alertsT = p.Run(db => (ReferenceEquals(db, _db) ? this : new MonitoringRoomService(db)).CameraAlertsAsync(caller, ids, ct));
        var lastT = p.Run(db => (ReferenceEquals(db, _db) ? this : new MonitoringRoomService(db)).CameraLastEventsAsync(caller, ids, ct));
        await Task.WhenAll(factoriesT, floorsT, linesT, zonesT, alertsT, lastT);
        var (factories, floors, lines, zones, alerts, last) = (factoriesT.Result, floorsT.Result, linesT.Result, zonesT.Result, alertsT.Result, lastT.Result);
        return rows.Select(r =>
        {
            var c = r.Camera;
            alerts.TryGetValue(c.Id, out var a);
            return new MonitoringCameraDto(c.Id, c.Code, c.Name, c.CameraType, c.Status, c.FactoryId, factories.GetValueOrDefault(c.FactoryId, "?"),
                floors.GetValueOrDefault(c.FloorId), c.LineId is null ? null : new MonLine(c.LineId, lines.GetValueOrDefault(c.LineId, c.LineId)),
                r.Workstations, Feed(r.Source), Connection(c, r.Health, now), zones.GetValueOrDefault(c.Id), a.Active, a.Highest,
                last.TryGetValue(c.Id, out var l) ? l : null, c.ReferenceImageKey is not null);
        }).ToList();
    }

    private IQueryable<Camera> FilterCameras(AccessContext caller, Guid? factoryId, Guid? floorId, Guid? departmentId, string? lineId, Guid? cameraId)
    {
        var cams = CameraService.InScope(_db, caller);
        if (factoryId is { } f) cams = cams.Where(c => c.FactoryId == f);
        if (floorId is { } fl) cams = cams.Where(c => c.FloorId == fl);
        if (departmentId is { } d) cams = cams.Where(c => c.DepartmentId == d);
        if (!string.IsNullOrWhiteSpace(lineId))
        {
            var line = lineId.Trim();
            cams = cams.Where(c => c.LineId == line || _db.CameraCoverage.Any(v => v.CameraId == c.Id && v.RemovedAt == null && v.LineId == line));
        }
        if (cameraId is { } id) cams = cams.Where(c => c.Id == id);
        return cams;
    }

    public async Task<IReadOnlyList<MonitoringCameraDto>> CamerasAsync(AccessContext caller, MonitoringCameraQuery q, CancellationToken ct)
    {
        var cams = FilterCameras(caller, q.FactoryId, q.FloorId, null, q.LineId, null);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = "%" + OrganizationService.Like(q.Search.Trim()) + "%";
            cams = cams.Where(c => EF.Functions.ILike(c.Code, pattern, "\\") || EF.Functions.ILike(c.Name, pattern, "\\")
                                   || (c.Location != null && EF.Functions.ILike(c.Location, pattern, "\\")));
        }
        var dtos = await CameraDtosAsync(caller, await CameraRowsAsync(cams, ct), ct);
        if (!string.IsNullOrWhiteSpace(q.Connection))
        {
            var want = q.Connection.Trim().ToUpperInvariant();
            dtos = dtos.Where(d => d.Connection.Status == want).ToList();
        }
        return dtos;
    }

    public async Task<AccessResult<MonitoringCameraDetailDto>> CameraAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var rows = await CameraRowsAsync(CameraService.InScope(_db, caller).Where(c => c.Id == id), ct);
        if (rows.Count == 0) return AccessResult<MonitoringCameraDetailDto>.NotFound("camera_not_found", "Camera not found.");
        var cam = (await CameraDtosAsync(caller, rows, ct))[0];
        // The five reads are independent: side by side when lanes are there (activity is read even without a CV event; it then can't be true).
        var activityTypes = MonitoringEventTypes.Activity;
        IQueryable<MonitoringEvent> CvEvents(BunonBrainDbContext x) =>
            x.MonitoringEvents.AsNoTracking().Where(e => e.CameraId == id && e.Producer == MonitoringProducers.CvService);
        var reads = ReadLanes.Start(_lanes, _db, ct);
        var zonesT = reads.Run(x => x.CameraZones.AsNoTracking().Where(z => z.CameraId == id && z.IsActive).OrderBy(z => z.Name)
            .Select(z => new MonZone(z.Id, z.Name, z.ZoneType)).ToListAsync(ct));
        var eventsT = reads.Run(x => MonitoringQueries.EventsInScope(x, caller).Where(e => e.CameraId == id)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.ReceivedAt).Take(30).ToListAsync(ct));
        var alertsT = reads.Run(x => MonitoringQueries.AlertsInScope(x, caller).Where(a => a.CameraId == id && AlertStatuses.Active.Contains(a.Status))
            .OrderByDescending(a => a.LastOccurredAt).Take(20).ToListAsync(ct));
        var lastCvT = reads.Run(x => CvEvents(x).MaxAsync(e => (DateTimeOffset?)e.OccurredAt, ct));
        var anyActivityT = reads.Run(x => CvEvents(x).AnyAsync(e => activityTypes.Contains(e.EventType), ct));
        await Task.WhenAll(zonesT, eventsT, alertsT, lastCvT, anyActivityT);
        var (zones, events, alerts, lastCv) = (zonesT.Result, eventsT.Result, alertsT.Result, lastCvT.Result);
        var activitySeen = lastCv is not null && anyActivityT.Result;
        var (aiStatus, aiMessage) = CvStatus(lastCv, activitySeen, DateTimeOffset.UtcNow);
        return AccessResult<MonitoringCameraDetailDto>.Ok(new MonitoringCameraDetailDto(cam, zones,
            await MonitoringQueries.EventDtosAsync(_db, events, ct, _lanes), await MonitoringQueries.AlertDtosAsync(_db, caller, alerts, ct), aiStatus, aiMessage));
    }

    // ─── Activity ──────────────────────────────────────────────────────────

    public const int ActivityMaxRows = 20000;
    public const string ActivityNote =
        "Activities are predictions of basic posture and movement (standing, sitting, walking, bending, reaching) for temporary camera tracks. " +
        "They are not worker identities, not verified work activities and not productivity or performance measures. UNKNOWN means the " +
        "evidence was not good enough. Observed time is the time between a track's consecutive activity events (at most 2 minutes each).";

    public const string GarmentNote =
        "Garment activities are predictions of a trained model for temporary camera tracks, shown with the model's name, version and evaluation " +
        "status. They are not worker identities, not verified work, and not productivity or performance measures; workstation context is shown " +
        "beside them, never used as evidence. UNKNOWN means the evidence was not good enough.";

    private sealed record ParsedActivity(string? Activity, string? Reason, string? Candidate, string? Evaluation);

    private static ParsedActivity ParseActivityPayload(string json, ActivityFamily family)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var p = doc.RootElement;
            string? S(System.Text.Json.JsonElement e, string name) =>
                e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
                    ? v.GetString() : null;
            string? evaluation = null;
            if (p.TryGetProperty("model", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.Object && m.TryGetProperty("evaluation", out var ev))
                evaluation = S(ev, "status");
            return new ParsedActivity(family.Parse(S(p, "activity")), S(p, "reason"), family.Parse(S(p, "candidate")), evaluation);
        }
        catch (System.Text.Json.JsonException) { return new ParsedActivity(null, null, null, null); }
    }

    public async Task<MonitoringActivityDto> ActivityAsync(AccessContext caller, MonitoringActivityQuery q, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var family = ActivityFamily.For(q.Kind);
        var to = q.To?.ToUniversalTime() ?? now;
        if (to > now) to = now;
        var from = q.From?.ToUniversalTime() ?? to.AddHours(-1);
        if (from >= to) from = to.AddHours(-1);
        if (to - from > MonitoringRules.MaxBackdate) from = to - MonitoringRules.MaxBackdate;
        var activeSeconds = Math.Clamp(q.ActiveSeconds ?? ActivityAggregation.DefaultActiveSeconds, 30, 3600);
        var note = family == ActivityFamily.Garment ? GarmentNote : ActivityNote;
        if (!MonitoringQueries.CanSeeVision(caller))
            return new MonitoringActivityDto(now, from, to, activeSeconds, new ActivityCountsDto(0, Array.Empty<ActivityCountDto>(), 0, 0, 0, null),
                Array.Empty<ActivityTrackDto>(), Array.Empty<ActivityDistributionDto>(), Array.Empty<ActivityDistributionDto>(),
                Array.Empty<MonitoringEventDto>(), family.Labels, false, "Activity predictions need the monitoring permission.", family.Kind,
                Array.Empty<ActivityModelDto>());

        var types = family.Types.Append(MonitoringEventTypes.PersonLost).ToArray();
        var events = MonitoringQueries.EventsInScope(_db, caller)
            .Where(e => types.Contains(e.EventType) && e.CameraId != null && e.TrackId != null && e.OccurredAt >= from && e.OccurredAt <= to);
        if (q.FactoryId is { } f) events = events.Where(e => e.FactoryId == f);
        if (!string.IsNullOrWhiteSpace(q.LineId)) { var line = q.LineId.Trim(); events = events.Where(e => e.LineId == line); }
        if (q.CameraId is { } c) events = events.Where(e => e.CameraId == c);
        if (MonitoringSourceTypes.Parse(q.SourceType) is { } src) events = events.Where(e => e.SourceType == src);
        var raw = await events.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(ActivityMaxRows + 1)
            .Select(e => new { e.Id, e.EventType, CameraId = e.CameraId!.Value, TrackId = e.TrackId!, e.LineId, e.OccurredAt, e.Payload, e.Confidence,
                               e.ModelName, e.ModelVersion, e.SourceType, e.WorkerId })
            .ToListAsync(ct);
        var truncated = raw.Count > ActivityMaxRows;
        if (truncated) raw = raw.Take(ActivityMaxRows).ToList();
        var rows = raw.Select(r =>
        {
            var p = r.EventType == MonitoringEventTypes.PersonLost ? new ParsedActivity(null, null, null, null) : ParseActivityPayload(r.Payload, family);
            return new ActivityEventRow(r.Id, r.EventType, r.CameraId, r.TrackId, r.LineId, r.OccurredAt, p.Activity, p.Reason, p.Candidate, r.Confidence,
                r.ModelName, r.ModelVersion, r.SourceType, r.WorkerId, p.Evaluation);
        }).ToList();
        var picture = ActivityAggregation.Build(rows, to, TimeSpan.FromSeconds(activeSeconds), family);
        // Labels shown: the family's defaults first, then any factory-specific label that appears in the data.
        var labels = family.Labels.Concat(rows.Where(r => r.Activity is not null).Select(r => r.Activity!).Distinct().OrderBy(a => a))
            .Distinct().ToList();
        var models = rows.Where(r => r.EventType != MonitoringEventTypes.PersonLost && r.ModelName is not null)
            .GroupBy(r => (r.ModelName!, r.ModelVersion))
            .Select(g => new ActivityModelDto(g.Key.Item1, g.Key.ModelVersion, g.Count(),
                g.OrderByDescending(x => x.OccurredAt).Select(x => x.Evaluation).FirstOrDefault(x => x is not null), g.Max(x => x.OccurredAt)))
            .OrderByDescending(m => m.LastAt).ToList();

        var cameraIds = rows.Select(r => r.CameraId).Distinct().ToList();
        var cams = await _db.Cameras.AsNoTracking().Where(x => cameraIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => (x.Code, x.Name), ct);
        var lineIds = rows.Where(r => r.LineId != null).Select(r => r.LineId!).Distinct().ToList();
        var lineNames = await _db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var workerIds = picture.Tracks.Where(t => t.WorkerId != null).Select(t => t.WorkerId!.Value).Distinct().ToList();
        var workers = workerIds.Count == 0 ? new Dictionary<Guid, (string, string)>()
            : (await _db.Workers.AsNoTracking().Where(w => workerIds.Contains(w.Id)).Select(w => new { w.Id, w.WorkerCode, w.FullName }).ToListAsync(ct))
                .ToDictionary(w => w.Id, w => (w.WorkerCode, w.FullName));

        var wantActivity = family.Parse(q.Activity);
        var tracks = picture.Tracks
            .Where(t => wantActivity is null || t.Activity == wantActivity)
            .Where(t => q.UncertainOnly != true || t.Activity == ActivityLabels.Unknown)
            .Take(200)
            .Select(t => new ActivityTrackDto(t.CameraId, cams.TryGetValue(t.CameraId, out var cm) ? cm.Code : "?",
                t.LineId is null ? null : new MonLine(t.LineId, lineNames.GetValueOrDefault(t.LineId, t.LineId)), t.TrackId, t.Activity, t.Confidence,
                t.Activity == ActivityLabels.Unknown, t.Reason, t.Candidate, t.Since, t.LastAt, t.Current, t.Ended, t.Changes, t.ModelName, t.ModelVersion,
                t.SourceType, t.WorkerId is { } wid && workers.TryGetValue(wid, out var wk) ? new MonRef(wid, wk.Item1, wk.Item2) : null, t.LastEventId))
            .ToList();

        var currentTracks = picture.Tracks.Where(t => t.Current).ToList();
        var counts = new ActivityCountsDto(currentTracks.Count,
            labels.Select(a => new ActivityCountDto(a, currentTracks.Count(t => t.Activity == a))).ToList(),
            picture.Classified, picture.StateChanges, picture.Uncertain,
            picture.Classified + picture.StateChanges + picture.Uncertain is var n && n > 0 ? Math.Round((double)picture.Uncertain / n, 3) : null);

        IReadOnlyList<ActivityShareDto> Shares(ActivityTotals t) => labels.Concat(t.Predictions.Keys).Distinct()
            .Where(a => t.Predictions.ContainsKey(a))
            .Select(a => new ActivityShareDto(a, Math.Round(t.Seconds.GetValueOrDefault(a), 1), t.Predictions[a])).ToList();
        var byCamera = picture.ByCamera.Select(kv => new ActivityDistributionDto(kv.Key.ToString(), cams.TryGetValue(kv.Key, out var cm) ? cm.Code : "?",
                Shares(kv.Value), Math.Round(kv.Value.Seconds.Values.Sum(), 1), kv.Value.Tracks.Count, kv.Value.Uncertain, kv.Value.PredictionCount))
            .OrderBy(d => d.Name).ToList();
        var byLine = picture.ByLine.Select(kv => new ActivityDistributionDto(kv.Key, lineNames.GetValueOrDefault(kv.Key, kv.Key),
                Shares(kv.Value), Math.Round(kv.Value.Seconds.Values.Sum(), 1), kv.Value.Tracks.Count, kv.Value.Uncertain, kv.Value.PredictionCount))
            .OrderBy(d => d.Name).ToList();

        var transitionIds = rows
            .Where(r => r.EventType == family.Changed || r.EventType == family.Uncertain)
            .Where(r => wantActivity is null || r.Activity == wantActivity || (r.EventType == family.Uncertain && wantActivity == ActivityLabels.Unknown))
            .Where(r => q.UncertainOnly != true || r.EventType == family.Uncertain)
            .OrderByDescending(r => r.OccurredAt).Take(50).Select(r => r.Id).ToList();
        var transitionRows = await _db.MonitoringEvents.AsNoTracking().Where(e => transitionIds.Contains(e.Id)).ToListAsync(ct);
        var transitions = (await MonitoringQueries.EventDtosAsync(_db, transitionRows, ct)).OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).ToList();
        if (truncated) note += $" Only the latest {ActivityMaxRows} activity events of the range were used: narrow the range or the filters.";
        return new MonitoringActivityDto(now, from, to, activeSeconds, counts, tracks, byCamera, byLine, transitions, labels, truncated, note, family.Kind,
            models);
    }

    // ─── Overview ──────────────────────────────────────────────────────────

    public async Task<MonitoringOverviewDto> OverviewAsync(AccessContext caller, MonitoringOverviewQuery q, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var vision = MonitoringQueries.CanSeeVision(caller);

        // Eight short independent sections: cameras, devices and factories, active alerts, the alert list,
        // event counts, recent events, lines with their alerts, and line events. With lanes they run side by
        // side, each on its own connection (every query is a network round trip); without, one after another.
        // Each section writes only its own variables. The line and factory figures are put together with
        // the cameras, devices and alerts once every section is done.
        List<(CameraRow Row, CameraConnectionDto Conn)> connections = new();
        List<LineRow> lineRows = new();
        var lineAlerts = new List<(string? LineId, string Severity)>();
        var lineEvents = new Dictionary<string, (DateTimeOffset Last, int Hour)>();
        var factoryRows = new List<(Guid Id, string Code, string Name)>();
        List<(Guid FactoryId, bool IsSimulated, string H)> health = new();
        var activeRows = new List<(string Status, string Severity, string SourceType, string? LineId, Guid FactoryId)>();
        var inFilter = 0;
        IReadOnlyList<MonitoringAlertDto> alertDtos = Array.Empty<MonitoringAlertDto>();
        int lastHour = 0, lastDay = 0;
        List<HourRow> hourRows = new();
        IReadOnlyList<MonitoringEventDto> recentDtos = Array.Empty<MonitoringEventDto>();
        var from = q.From?.ToUniversalTime() ?? (q.Hours is { } hrs ? now.AddHours(-Math.Clamp(hrs, 1, 168)) : now.AddHours(-24));

        var hourAgo = now.AddHours(-1);
        var dayAgo = now.AddHours(-24);
        IQueryable<MonitoringEvent> EventScope(MonitoringRoomService svc)
        {
            var eventScope = MonitoringQueries.EventsInScope(svc._db, caller);
            if (q.FactoryId is { } ef) eventScope = eventScope.Where(e => e.FactoryId == ef);
            if (q.DepartmentId is { } ed) eventScope = eventScope.Where(e => e.DepartmentId == ed);
            if (q.FloorId is { } efl) eventScope = eventScope.Where(e => e.FloorId == efl);
            if (!string.IsNullOrWhiteSpace(q.LineId)) { var line = q.LineId.Trim(); eventScope = eventScope.Where(e => e.LineId == line); }
            if (q.CameraId is { } ec) eventScope = eventScope.Where(e => e.CameraId == ec);
            if (MonitoringEventTypes.Parse(q.EventType) is { } et) eventScope = eventScope.Where(e => e.EventType == et);
            return eventScope;
        }
        IQueryable<MonitoringEvent> Ranged(MonitoringRoomService svc)
        {
            var ranged = EventScope(svc).Where(e => e.OccurredAt >= from);
            if (q.To is { } to) { var u = to.ToUniversalTime(); ranged = ranged.Where(e => e.OccurredAt <= u); }
            return ranged;
        }
        IQueryable<MonitoringAlert> AlertScope(MonitoringRoomService svc) => MonitoringAlertService.Filter(MonitoringQueries.AlertsInScope(svc._db, caller),
            new MonitoringAlertQuery(q.FactoryId, q.DepartmentId, q.FloorId, q.LineId, q.CameraId));
        IQueryable<MonitoringAlert> Filtered(MonitoringRoomService svc) => MonitoringAlertService.Filter(AlertScope(svc), new MonitoringAlertQuery(
            Status: string.IsNullOrWhiteSpace(q.AlertStatus) ? "ACTIVE" : q.AlertStatus, From: q.From, To: q.To));

        var sections = new List<Func<MonitoringRoomService, Task>>
        {
            // Cameras: the camera monitoring view needs camera access; device-only callers still see counts via health devices.
            async svc =>
            {
                var cameraRows = await svc.CameraRowsAsync(svc.FilterCameras(caller, q.FactoryId, q.FloorId, q.DepartmentId, q.LineId, q.CameraId), ct);
                connections = cameraRows.Select(r => (Row: r, Conn: Connection(r.Camera, r.Health, now))).ToList();
            },
            // Devices, then the factories in scope.
            async svc =>
            {
                var devices = DeviceQueries.InScope(svc._db, caller);
                if (q.FactoryId is { } df) devices = devices.Where(d => d.FactoryId == df);
                if (!string.IsNullOrWhiteSpace(q.LineId)) { var line = q.LineId.Trim(); devices = devices.Where(d => d.LineId == line); }
                if (q.CameraId is { } dc) devices = devices.Where(d => d.CameraId == dc);
                var deviceRows = await devices.Select(d => new { d.Id, d.FactoryId, d.Status, d.ConnectionStatus, d.IsSimulated, d.LastSeenAt, d.OfflineAfterSeconds })
                    .Take(5000).ToListAsync(ct);
                health = deviceRows.Select(d => (d.FactoryId, d.IsSimulated, H: DeviceRules.Health(d.Status, d.ConnectionStatus, d.IsSimulated, d.LastSeenAt, d.OfflineAfterSeconds, now).Health)).ToList();
                factoryRows = await svc.FactoryRowsAsync(caller, q.FactoryId, ct);
            },
            // Active alerts, then how many match the alert filter.
            async svc =>
            {
                activeRows = (await AlertScope(svc).Where(a => AlertStatuses.Active.Contains(a.Status))
                        .Select(a => new { a.Status, a.Severity, a.SourceType, a.LineId, a.FactoryId }).ToListAsync(ct))
                    .Select(a => (a.Status, a.Severity, a.SourceType, a.LineId, a.FactoryId)).ToList();
                inFilter = await Filtered(svc).CountAsync(ct);
            },
            // The alert list, then its names (one query).
            async svc =>
            {
                var alertList = await Filtered(svc)
                    .OrderByDescending(a => a.Severity == AlertSeverities.Critical ? 4 : a.Severity == AlertSeverities.High ? 3 : a.Severity == AlertSeverities.Medium ? 2 : 1)
                    .ThenByDescending(a => a.LastOccurredAt).Take(12).ToListAsync(ct);
                alertDtos = await MonitoringQueries.AlertDtosAsync(svc._db, caller, alertList, ct);
            },
            // Event counts: the last hour is inside the last 24 hours, both from one query; then one grouped query
            // gives both the range counts and the events-over-time chart (UTC hours; Dhaka is a whole-hour offset).
            async svc =>
            {
                var recentCounts = await EventScope(svc).Where(e => e.OccurredAt >= dayAgo).GroupBy(_ => 1)
                    .Select(g => new { Day = g.Count(), Hour = g.Count(e => e.OccurredAt >= hourAgo) }).FirstOrDefaultAsync(ct);
                (lastHour, lastDay) = (recentCounts?.Hour ?? 0, recentCounts?.Day ?? 0);
                hourRows = await HourRows(Ranged(svc)).ToListAsync(ct);
            },
            // Recent events, then their names and reviews (a free lane is taken for the second read if there is one).
            async svc =>
            {
                var recent = await Ranged(svc).OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.ReceivedAt).Take(25).ToListAsync(ct);
                recentDtos = await MonitoringQueries.EventDtosAsync(svc._db, recent, ct, _lanes);
            },
            // Lines in scope (with their factory code), then their active alerts.
            async svc =>
            {
                lineRows = await svc.LineRows(caller, q).ToListAsync(ct);
                if (lineRows.Count == 0) return;
                var ids = svc.LineIds(caller, q);
                lineAlerts = (await MonitoringQueries.AlertsInScope(svc._db, caller).Where(a => a.LineId != null && ids.Contains(a.LineId) && AlertStatuses.Active.Contains(a.Status))
                    .Select(a => new { a.LineId, a.Severity }).ToListAsync(ct)).Select(a => (a.LineId, a.Severity)).ToList();
            },
            // Line events: the last one and the last hour's count per line (the same lines, as a subquery).
            async svc =>
            {
                var ids = svc.LineIds(caller, q);
                lineEvents = (await MonitoringQueries.EventsInScope(svc._db, caller).Where(e => e.LineId != null && ids.Contains(e.LineId))
                        .GroupBy(e => e.LineId!).Select(g => new { g.Key, Last = g.Max(e => e.OccurredAt), Hour = g.Count(e => e.OccurredAt >= hourAgo) })
                        .ToListAsync(ct))
                    .ToDictionary(x => x.Key, x => (x.Last, x.Hour));
            },
        };
        if (_lanes is null)
            foreach (var section in sections) await section(this);
        else
            // The first section uses the request's own context; the others get a lane each.
            await Task.WhenAll(sections.Select((section, i) => i == 0 ? section(this)
                : _lanes.RunAsync(async db => { await section(new MonitoringRoomService(db)); return true; }, ct)));

        var lines = LineStatus(lineRows, lineAlerts, lineEvents, connections.Select(c => (c.Row.Camera, c.Row.CoverageLines, c.Conn.Status)).ToList());

        var cameraCounts = new CameraCounts(connections.Count,
            connections.Count(c => c.Conn.Status == "ONLINE"), connections.Count(c => c.Conn.Status == "OFFLINE"),
            connections.Count(c => c.Conn.Status == "UNKNOWN"), connections.Count(c => c.Conn.Status is "INACTIVE" or "MAINTENANCE"),
            connections.Count(c => c.Row.Health?.IsSimulated == true));
        var deviceCounts = new DeviceCounts(health.Count, health.Count(h => h.H == HealthStatuses.Online), health.Count(h => h.H == HealthStatuses.Offline),
            health.Count(h => h.H == HealthStatuses.Unknown), health.Count(h => h.H == HealthStatuses.Maintenance), health.Count(h => h.H == HealthStatuses.Disabled),
            health.Count(h => h.IsSimulated), health.Count(h => !h.IsSimulated));
        var alertCounts = new AlertCounts(activeRows.Count, activeRows.Count(a => a.Status == AlertStatuses.Open),
            activeRows.Count(a => a.Status == AlertStatuses.Escalated), activeRows.Count(a => a.Severity == AlertSeverities.Critical),
            activeRows.Count(a => a.Severity == AlertSeverities.High), activeRows.Count(a => a.SourceType == MonitoringSourceTypes.Simulated),
            activeRows.Count(a => a.SourceType == MonitoringSourceTypes.Real), inFilter);
        var eventCounts = new EventCounts(lastHour, lastDay, hourRows.Sum(r => r.Count),
            hourRows.Where(r => r.SourceType == MonitoringSourceTypes.Simulated).Sum(r => r.Count), hourRows.Where(r => r.SourceType == MonitoringSourceTypes.Real).Sum(r => r.Count));
        var trend = EventTrend(hourRows.Select(r => new EventHourRow(
                new DateTimeOffset(r.Year, r.Month, r.Day, r.Hour, 0, 0, TimeSpan.Zero), r.Category, r.SourceType, r.Count)).ToList(),
            from, q.To?.ToUniversalTime() ?? now);

        // Factories (needs every section's figures).
        var factories = FactoryStatus(factoryRows, connections.Select(c => (c.Row.Camera.FactoryId, c.Conn.Status)).ToList(),
            health.Select(h => (h.FactoryId, h.H)).ToList(), activeRows.Select(a => (a.FactoryId, a.Severity)).ToList());

        return new MonitoringOverviewDto(now, vision, cameraCounts, deviceCounts, alertCounts, eventCounts,
            recentDtos, alertDtos, lines, factories, AiStatus, trend);
    }

    internal sealed record HourRow(int Year, int Month, int Day, int Hour, string Category, string SourceType, int Count);

    /// <summary>Events counted per UTC hour, category and source.</summary>
    internal static IQueryable<HourRow> HourRows(IQueryable<MonitoringEvent> events) => events
        .GroupBy(e => new { e.OccurredAt.Year, e.OccurredAt.Month, e.OccurredAt.Day, e.OccurredAt.Hour, e.Category, e.SourceType })
        .Select(g => new HourRow(g.Key.Year, g.Key.Month, g.Key.Day, g.Key.Hour, g.Key.Category, g.Key.SourceType, g.Count()));

    internal sealed record EventHourRow(DateTimeOffset Hour, string Category, string SourceType, int Count);

    private static readonly TimeSpan Dhaka = TimeSpan.FromHours(6);

    /// <summary>
    /// Every hour (or, for ranges over 72 h, every Dhaka day) from <paramref name="from"/> to <paramref name="to"/>,
    /// with the events of each; empty buckets are zeros so the chart shows quiet time as quiet.
    /// </summary>
    internal static EventTrendDto EventTrend(IReadOnlyList<EventHourRow> rows, DateTimeOffset from, DateTimeOffset to)
    {
        if (to < from) to = from;
        var byDay = (to - from).TotalHours > 72;
        DateTimeOffset Floor(DateTimeOffset t)
        {
            var u = t.ToUniversalTime();
            if (!byDay) return new DateTimeOffset(u.Year, u.Month, u.Day, u.Hour, 0, 0, TimeSpan.Zero);
            var local = u.ToOffset(Dhaka);
            return new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, Dhaka).ToUniversalTime();
        }
        var step = byDay ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1);
        var start = Floor(from);
        var end = Floor(to);
        // A custom range of many months would make thousands of buckets: keep the newest 400.
        if ((end - start).Ticks / step.Ticks > 400) start = end - step * 400;
        var groups = rows.GroupBy(r => Floor(r.Hour)).ToDictionary(g => g.Key, g => g.ToList());
        var points = new List<EventBucketDto>();
        for (var t = start; t <= end; t += step)
        {
            var g = groups.GetValueOrDefault(t);
            points.Add(g is null ? new EventBucketDto(t, 0, 0, 0, 0) : new EventBucketDto(t,
                g.Where(r => r.Category == MonitoringCategories.Vision).Sum(r => r.Count),
                g.Where(r => r.Category != MonitoringCategories.Vision).Sum(r => r.Count),
                g.Where(r => r.SourceType == MonitoringSourceTypes.Simulated).Sum(r => r.Count),
                g.Where(r => r.SourceType == MonitoringSourceTypes.Real).Sum(r => r.Count)));
        }
        return new EventTrendDto(byDay ? "DAY" : "HOUR", from, to, points);
    }

    internal sealed record LineRow(string Id, string Name, Guid? FactoryId, string? FactoryCode);

    /// <summary>The active lines in the caller's scope and the overview filter, each with its factory code.</summary>
    private IQueryable<LineRow> LineRows(AccessContext caller, MonitoringOverviewQuery q) =>
        ScopedLines(caller, q).Select(l => new LineRow(l.Id, l.Name, l.FactoryId, _db.Factories.Where(x => x.Id == l.FactoryId).Select(x => x.Code).FirstOrDefault()));

    /// <summary>The ids of the same lines, for a subquery.</summary>
    private IQueryable<string> LineIds(AccessContext caller, MonitoringOverviewQuery q) => ScopedLines(caller, q).Select(l => l.Id);

    /// <summary>The active lines in the caller's scope and the overview filter (at most 100, by name).</summary>
    private IQueryable<ProductionLine> ScopedLines(AccessContext caller, MonitoringOverviewQuery q)
    {
        var lines = _db.ProductionLines.AsNoTracking().Where(l => l.IsActive && l.FactoryId != null);
        var factoryIds = caller.FactoryIds.ToList();
        var lineIds = caller.LineIds.ToList();
        lines = caller.Scope switch
        {
            RoleScope.Platform => lines,
            RoleScope.Factory => lines.Where(l => factoryIds.Contains(l.FactoryId!.Value)),
            RoleScope.Line => lines.Where(l => factoryIds.Contains(l.FactoryId!.Value) && lineIds.Contains(l.Id)),
            _ => lines.Where(_ => false),
        };
        if (q.FactoryId is { } f) lines = lines.Where(l => l.FactoryId == f);
        if (!string.IsNullOrWhiteSpace(q.LineId)) { var line = q.LineId.Trim(); lines = lines.Where(l => l.Id == line); }
        return lines.OrderBy(l => l.Name).Take(100);
    }

    private static IReadOnlyList<LineStatusDto> LineStatus(List<LineRow> rows, List<(string? LineId, string Severity)> alerts,
        Dictionary<string, (DateTimeOffset Last, int Hour)> events, List<(Camera Camera, List<string> CoverageLines, string Status)> cameras)
    {
        if (rows.Count == 0) return Array.Empty<LineStatusDto>();
        return rows.Select(l =>
        {
            var cams = cameras.Where(c => c.Camera.LineId == l.Id || c.CoverageLines.Contains(l.Id)).ToList();
            var lineAlerts = alerts.Where(a => a.LineId == l.Id).ToList();
            var highest = lineAlerts.OrderByDescending(a => AlertSeverities.Rank(a.Severity)).Select(a => (string?)a.Severity).FirstOrDefault();
            var offline = cams.Count(c => c.Status == "OFFLINE");
            var status = cams.Count == 0 ? "NO_COVERAGE"
                : AlertSeverities.Rank(highest) >= AlertSeverities.Rank(AlertSeverities.High) ? "ALERT"
                : lineAlerts.Count > 0 || offline > 0 ? "ATTENTION"
                : "NORMAL";
            var hasEvents = events.TryGetValue(l.Id, out var ev);
            return new LineStatusDto(l.Id, l.Name, l.FactoryId, l.FactoryId is not null ? l.FactoryCode : null, cams.Count,
                cams.Count(c => c.Status == "ONLINE"), offline, lineAlerts.Count, highest, hasEvents ? ev.Last : null, hasEvents ? ev.Hour : 0, status);
        }).ToList();
    }

    /// <summary>The active factories in the caller's scope and the filter (at most 50, by code).</summary>
    private async Task<List<(Guid Id, string Code, string Name)>> FactoryRowsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var factories = _db.Factories.AsNoTracking().Where(f => f.IsActive);
        if (!caller.IsPlatform) { var mine = caller.FactoryIds.ToList(); factories = factories.Where(f => mine.Contains(f.Id)); }
        if (factoryId is { } id) factories = factories.Where(f => f.Id == id);
        return (await factories.OrderBy(f => f.Code).Take(50).Select(f => new { f.Id, f.Code, f.Name }).ToListAsync(ct)).Select(f => (f.Id, f.Code, f.Name)).ToList();
    }

    private static IReadOnlyList<FactoryStatusDto> FactoryStatus(List<(Guid Id, string Code, string Name)> rows,
        List<(Guid FactoryId, string Status)> cameras, List<(Guid FactoryId, string Health)> devices, List<(Guid FactoryId, string Severity)> alerts)
    {
        return rows.Select(f =>
        {
            var cams = cameras.Where(c => c.FactoryId == f.Id).ToList();
            var devs = devices.Where(d => d.FactoryId == f.Id).ToList();
            var al = alerts.Where(a => a.FactoryId == f.Id).ToList();
            var highest = al.OrderByDescending(a => AlertSeverities.Rank(a.Severity)).FirstOrDefault().Severity;
            var camsOffline = cams.Count(c => c.Status == "OFFLINE");
            var devsOffline = devs.Count(d => d.Health == HealthStatuses.Offline);
            var status = AlertSeverities.Rank(highest) >= AlertSeverities.Rank(AlertSeverities.High) ? "ALERT"
                : al.Count > 0 || camsOffline > 0 || devsOffline > 0 ? "ATTENTION" : "NORMAL";
            return new FactoryStatusDto(f.Id, f.Code, f.Name, cams.Count, cams.Count(c => c.Status == "ONLINE"), camsOffline, devs.Count, devsOffline,
                al.Count, highest, status);
        }).ToList();
    }
}
