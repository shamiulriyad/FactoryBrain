using BunonBrain.Application.History;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Medical.MedicalCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// Medical emergencies and hospital referrals. Anyone with
/// medical.emergency.report raises an emergency; the medical team is told at
/// once (SignalR to responders on the medical hub + a stored notification).
/// Severity is classified only by responders. Reporters see the emergencies
/// they raised (status only); responders see all of their factory's.
/// </summary>
public sealed class MedicalEmergencyService : IMedicalEmergencyService
{
    private readonly MedicalCore _m;
    private readonly MedicalCareService _care;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalEmergencyService(MedicalCore core, MedicalCareService care) { _m = core; _care = care; }

    // ── Emergencies ────────────────────────────────────────────────────────

    private IQueryable<EmergencyIncident> Visible(AccessContext c, Guid? factoryId)
    {
        var q = InScope(Db.EmergencyIncidents.AsNoTracking(), c, factoryId);
        return c.Has(Permissions.MedicalEmergencyRespond) ? q : q.Where(e => e.ReportedByUserId == c.UserId);
    }

    private async Task<List<MedEmergencyListItem>> ItemsAsync(IQueryable<EmergencyIncident> q, CancellationToken ct)
    {
        var rows = await q.ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        return rows.Select(e => Item(e, e.WorkerId is { } w ? map.GetValueOrDefault(w) : null)).ToList();
    }

    private static MedEmergencyListItem Item(EmergencyIncident e, MedWorker? w) =>
        new(e.Id, e.Reference, e.FactoryId, w, e.PersonDescription, e.LineId, e.Location, e.EmergencyType, e.Severity, e.Status, e.ReportedAt, e.ReportedByEmail, e.ResponderEmail,
            e.AcknowledgedAt is { } a ? (int)Math.Round((a - e.ReportedAt).TotalMinutes) : null);

    public async Task<AccessResult<MedPage<MedEmergencyListItem>>> EmergenciesAsync(AccessContext caller, Guid? factoryId, string? status, bool activeOnly, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedEmergencyListItem>>();
        var (p, size) = Paging(page, pageSize);
        var q = Visible(caller, factoryId);
        if (activeOnly) q = q.Where(e => MedicalRules.ActiveEmergencyStatuses.Contains(e.Status));
        if (MedicalRules.Norm(status) is { } st) q = q.Where(e => e.Status == st);
        var days = HistoryWindow.Of(from, to);
        if (days.From is { } since) q = q.Where(x => x.ReportedAt >= since);
        if (days.Before is { } before) q = q.Where(x => x.ReportedAt < before);
        var total = await q.CountAsync(ct);
        var items = await ItemsAsync(q.OrderByDescending(e => e.ReportedAt).Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedEmergencyListItem>>.Ok(new MedPage<MedEmergencyListItem>(items, p, size, total));
    }

    private async Task<MedEmergencyDetail> DetailAsync(AccessContext caller, EmergencyIncident e, CancellationToken ct)
    {
        var responder = caller.Has(Permissions.MedicalEmergencyRespond);
        var worker = e.WorkerId is { } w ? await _m.WorkerDtoAsync(w, ct) : null;
        var timeline = await Db.EmergencyEvents.AsNoTracking().Where(x => x.EmergencyId == e.Id).OrderBy(x => x.At).ThenBy(x => x.Id)
            .Select(x => new MedEmergencyEventDto(x.Id, x.At, x.Kind, x.FromStatus, x.ToStatus, responder ? x.Note : null, x.ActorEmail)).ToListAsync(ct);
        var visitRef = e.VisitId is { } v ? await Db.MedicalVisits.AsNoTracking().Where(x => x.Id == v).Select(x => x.Reference).FirstOrDefaultAsync(ct) : null;
        var refRef = e.ReferralId is { } r ? await Db.HospitalReferrals.AsNoTracking().Where(x => x.Id == r).Select(x => x.Reference).FirstOrDefaultAsync(ct) : null;
        var active = MedicalRules.IsActiveEmergency(e.Status);
        var can = new MedEmergencyCapabilities(responder && active,
            responder && caller.Has(Permissions.MedicalRecordsManage) && e.WorkerId is not null && e.VisitId is null && e.Status != "CANCELLED",
            responder && e.WorkerId is not null && e.ReferralId is null && active,
            caller.Has(Permissions.MedicalOccupationalManage) && e.Status != "CANCELLED");
        return new MedEmergencyDetail(Item(e, worker), e.Description, e.ReporterPhone, e.AcknowledgedAt, e.OnSceneAt, e.ClosedAt,
            responder ? e.FirstAidGiven : null, responder ? e.ClosureNote : null, e.VisitId, visitRef, e.ReferralId, refRef, timeline, e.Version, can,
            await _m.FallbackAsync(e.FactoryId, ct));
    }

    private async Task<EmergencyIncident?> InScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var e = await Db.EmergencyIncidents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null || !caller.CanAccessFactory(e.FactoryId)) return null;
        if (!caller.Has(Permissions.MedicalEmergencyRespond) && e.ReportedByUserId != caller.UserId) return null;
        return e;
    }

    public async Task<AccessResult<MedEmergencyDetail>> EmergencyAsync(AccessContext caller, Guid id, CancellationToken ct) =>
        await InScopeAsync(caller, id, ct) is { } e ? AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct)) : NotFound<MedEmergencyDetail>("emergency");

    private void Event(EmergencyIncident e, AccessContext? c, string kind, string? from, string? to, string? note) =>
        Db.EmergencyEvents.Add(new EmergencyEvent
        {
            EmergencyId = e.Id, FactoryId = e.FactoryId, Kind = kind, FromStatus = from, ToStatus = to, Note = Clip(note, 1000),
            ActorUserId = c?.UserId, ActorEmail = c?.Email ?? "system:medical",
        });

    private async Task PingAsync(EmergencyIncident e, string change, CancellationToken ct)
    {
        try
        {
            await _m.Publisher.EmergencyAsync(new MedEmergencyPing(e.Id, e.Reference, e.FactoryId, change, e.Status, e.Severity, e.EmergencyType, e.Location, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { _m.Log.LogWarning(ex, "Medical emergency broadcast failed for {Reference}; the stored notifications still reach the team.", e.Reference); }
    }

    private async Task<AccessResult<MedEmergencyDetail>> RaiseAsync(AccessContext caller, Guid factoryId, Guid? workerId, string? person, string? lineId, string? location,
        string? type, string? description, string? phone, bool self, string? traceId, CancellationToken ct)
    {
        var kind = MedicalRules.Norm(type) ?? "OTHER";
        if (!MedicalRules.Is(kind, MedicalRules.EmergencyTypes)) return AccessResult<MedEmergencyDetail>.Invalid("invalid_type", "Choose the kind of emergency.");
        if (Clean(location) is not { } where) return AccessResult<MedEmergencyDetail>.Invalid("location_required", "Where is the person? (floor, line, section)");
        if (workerId is null && Clean(person) is null) return AccessResult<MedEmergencyDetail>.Invalid("person_required", "Choose the worker or describe the person (e.g. visitor, female, about 30).");
        if (lineId is not null && !await Db.ProductionLines.AnyAsync(l => l.Id == lineId && l.FactoryId == factoryId, ct))
            return AccessResult<MedEmergencyDetail>.Invalid("invalid_line", "That production line is not in this factory.");
        var e = new EmergencyIncident
        {
            Reference = await _m.NextReferenceAsync("EM", ct), FactoryId = factoryId, WorkerId = workerId, PersonDescription = Clip(Clean(person), 200), LineId = Clean(lineId),
            Location = Clip(where, 200)!, EmergencyType = kind, Description = Clip(Clean(description), 1000), ReportedByUserId = caller.UserId, ReportedByEmail = caller.Email,
            ReporterPhone = Clip(Clean(phone), 32),
        };
        Db.EmergencyIncidents.Add(e);
        Event(e, caller, "REPORTED", null, e.Status, self ? "Raised by the worker" : null);
        _m.Audit(caller, factoryId, "emergency.reported", "emergency", e.Id, workerId, null, e.Status, $"{e.Reference} · {kind} · {e.Location}", traceId);
        await _m.NotifyHoldersAsync(factoryId, Permissions.MedicalEmergencyRespond, "medical.emergency", $"EMERGENCY: {kind.Replace('_', ' ').ToLowerInvariant()}",
            $"{e.Reference} at {e.Location}. Respond now.", $"/app/medical/emergencies/{e.Id}", "medical_emergency", e.Id, caller.UserId, ct);
        await Db.SaveChangesAsync(ct);
        await PingAsync(e, "reported", ct);
        return AccessResult<MedEmergencyDetail>.Created(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedEmergencyDetail>> ReportAsync(AccessContext caller, MedEmergencyCreate b, string? traceId, CancellationToken ct)
    {
        Guid factoryId;
        if (b.WorkerId is not null)
        {
            if (await _m.WorkerAsync(caller, b.WorkerId, ct) is not { } w) return AccessResult<MedEmergencyDetail>.Invalid("worker_not_found", "No such worker in your factory.");
            factoryId = w.FactoryId;
        }
        else if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is { } f) factoryId = f;
        else return NoFactory<MedEmergencyDetail>();
        if (caller.IsLineScoped && b.LineId is { } line && !caller.LineIds.Contains(line))
            return AccessResult<MedEmergencyDetail>.Forbidden("line_out_of_scope", "You can raise an emergency for your own lines; give the location instead.");
        return await RaiseAsync(caller, factoryId, b.WorkerId, b.PersonDescription, b.LineId, b.Location, b.EmergencyType, b.Description, b.ReporterPhone, false, traceId, ct);
    }

    public async Task<AccessResult<MedEmergencyDetail>> SelfReportAsync(AccessContext caller, MedSelfEmergency b, string? traceId, CancellationToken ct)
    {
        if (await _m.SelfWorkerAsync(caller, ct) is not { } w) return AccessResult<MedEmergencyDetail>.Forbidden("no_worker_profile", "Your account is not linked to a worker profile. Call the medical centre.");
        var recent = DateTimeOffset.UtcNow.AddMinutes(-10);
        if (await Db.EmergencyIncidents.AnyAsync(e => e.ReportedByUserId == caller.UserId && e.ReportedAt > recent && MedicalRules.ActiveEmergencyStatuses.Contains(e.Status), ct))
            return AccessResult<MedEmergencyDetail>.Conflict("already_reported", "Your emergency is already with the medical team. Stay where you are; help is coming.");
        return await RaiseAsync(caller, w.FactoryId, w.Id, null, w.LineId, b.Location, b.EmergencyType, b.Description, b.ReporterPhone, true, traceId, ct);
    }

    private static bool Responds(AccessContext c) => c.Has(Permissions.MedicalEmergencyRespond);

    public async Task<AccessResult<MedEmergencyDetail>> AcknowledgeAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } e) return NotFound<MedEmergencyDetail>("emergency");
        if (!Responds(caller)) return Denied<MedEmergencyDetail>("Only the medical team responds to emergencies.");
        if (e.Status != "REPORTED") return AccessResult<MedEmergencyDetail>.Conflict("already_acknowledged", $"Already {e.Status.ToLowerInvariant().Replace('_', ' ')} by {e.ResponderEmail ?? "someone"}.");
        e.Status = "ACKNOWLEDGED"; e.AcknowledgedAt = DateTimeOffset.UtcNow; e.ResponderUserId = caller.UserId; e.ResponderEmail = caller.Email; e.UpdatedAt = e.AcknowledgedAt.Value;
        Event(e, caller, "ACKNOWLEDGED", "REPORTED", e.Status, null);
        _m.Audit(caller, e.FactoryId, "emergency.acknowledged", "emergency", e.Id, e.WorkerId, "REPORTED", e.Status, e.Reference, traceId);
        if (e.ReportedByUserId is { } rep && rep != caller.UserId)
            _m.Notify(rep, e.FactoryId, "medical.emergency_update", "Medical team is responding", $"{e.Reference}: acknowledged by the medical team.", $"/app/medical/emergencies/{e.Id}", "medical_emergency", e.Id);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return AccessResult<MedEmergencyDetail>.Conflict("already_acknowledged", "Someone else acknowledged it first."); }
        await PingAsync(e, "acknowledged", ct);
        return AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedEmergencyDetail>> UpdateAsync(AccessContext caller, Guid id, MedEmergencyStatusWrite b, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } e) return NotFound<MedEmergencyDetail>("emergency");
        if (!Responds(caller)) return Denied<MedEmergencyDetail>("Only the medical team responds to emergencies.");
        if (!MedicalRules.IsActiveEmergency(e.Status)) return AccessResult<MedEmergencyDetail>.Conflict("closed", $"The emergency is {e.Status.ToLowerInvariant()}.");
        if (b.ExpectedVersion is { } v && v != e.Version) return Stale<MedEmergencyDetail>();
        var changed = false;
        if (MedicalRules.Norm(b.Severity) is { } sev)
        {
            if (!MedicalRules.Is(sev, MedicalRules.Severities)) return AccessResult<MedEmergencyDetail>.Invalid("invalid_severity", "Severity must be minor, moderate, severe or critical.");
            if (sev != e.Severity)
            {
                Event(e, caller, "SEVERITY", e.Severity, sev, Clean(b.Note));
                _m.Audit(caller, e.FactoryId, "emergency.severity", "emergency", e.Id, e.WorkerId, e.Severity, sev, e.Reference, traceId);
                e.Severity = sev; changed = true;
                if (sev == "CRITICAL")
                    await _m.NotifyHoldersAsync(e.FactoryId, Permissions.MedicalClinicalDecide, "medical.emergency", "CRITICAL emergency",
                        $"{e.Reference} at {e.Location} was classified critical.", $"/app/medical/emergencies/{e.Id}", "medical_emergency", e.Id, caller.UserId, ct, $"critical:{e.Id}");
            }
        }
        if (MedicalRules.Norm(b.Status) is { } to && to != e.Status)
        {
            if (!MedicalRules.CanMoveEmergency(e.Status, to))
                return AccessResult<MedEmergencyDetail>.Conflict("invalid_transition", $"An emergency can't go from {e.Status.ToLowerInvariant().Replace('_', ' ')} to {to.ToLowerInvariant().Replace('_', ' ')}.");
            Event(e, caller, "STATUS", e.Status, to, Clean(b.Note));
            _m.Audit(caller, e.FactoryId, "emergency.status", "emergency", e.Id, e.WorkerId, e.Status, to, e.Reference, traceId);
            if (e.Status == "REPORTED") { e.AcknowledgedAt ??= DateTimeOffset.UtcNow; }
            if (to == "ON_SCENE") e.OnSceneAt ??= DateTimeOffset.UtcNow;
            e.Status = to; e.ResponderUserId ??= caller.UserId; e.ResponderEmail ??= caller.Email; changed = true;
        }
        else if (Clean(b.Note) is { } note && b.Severity is null)
        {
            Event(e, caller, "NOTE", null, null, note); changed = true;
        }
        if (Clean(b.FirstAidGiven) is { } aid) { e.FirstAidGiven = Clip(aid, 2000); Event(e, caller, "NOTE", null, null, "First aid recorded"); changed = true; }
        if (!changed) return AccessResult<MedEmergencyDetail>.Invalid("nothing_to_change", "Choose a new status or severity, or add a note.");
        e.UpdatedAt = DateTimeOffset.UtcNow;
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedEmergencyDetail>(); }
        await PingAsync(e, "updated", ct);
        return AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedEmergencyDetail>> NoteAsync(AccessContext caller, Guid id, string? note, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } e) return NotFound<MedEmergencyDetail>("emergency");
        if (!Responds(caller)) return Denied<MedEmergencyDetail>("Only the medical team adds notes to the timeline.");
        if (Clean(note) is not { } text) return AccessResult<MedEmergencyDetail>.Invalid("note_required", "Write the note.");
        Event(e, caller, "NOTE", null, null, text);
        e.UpdatedAt = DateTimeOffset.UtcNow;
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedEmergencyDetail>> OpenVisitAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } e) return NotFound<MedEmergencyDetail>("emergency");
        if (!Responds(caller)) return Denied<MedEmergencyDetail>("Only the medical team responds to emergencies.");
        if (e.WorkerId is not { } wid) return AccessResult<MedEmergencyDetail>.Invalid("worker_unknown", "Identify the worker first: a visit needs a worker.");
        if (e.VisitId is not null) return AccessResult<MedEmergencyDetail>.Conflict("visit_exists", "A visit is already open for this emergency.");
        var w = await Db.Workers.AsNoTracking().FirstAsync(x => x.Id == wid, ct);
        var (v, err) = await _care.NewVisitAsync(caller, w, "EMERGENCY", $"Emergency {e.Reference}: {e.EmergencyType.Replace('_', ' ').ToLowerInvariant()}{(e.Description is null ? "" : " - " + e.Description)}",
            null, e.Id, null, traceId, ct);
        if (v is null) return err!.StartsWith("Registering", StringComparison.Ordinal) ? Denied<MedEmergencyDetail>(err) : AccessResult<MedEmergencyDetail>.Conflict("open_visit", err);
        e.VisitId = v.Id; e.UpdatedAt = DateTimeOffset.UtcNow;
        Event(e, caller, "VISIT", null, null, $"Medical visit {v.Reference} opened");
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedEmergencyDetail>> ReferAsync(AccessContext caller, Guid id, MedEmergencyReferral b, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } e) return NotFound<MedEmergencyDetail>("emergency");
        if (!Responds(caller)) return Denied<MedEmergencyDetail>("Only the medical team refers from an emergency.");
        if (e.WorkerId is null) return AccessResult<MedEmergencyDetail>.Invalid("worker_unknown", "Identify the worker first.");
        if (e.ReferralId is not null) return AccessResult<MedEmergencyDetail>.Conflict("referral_exists", "This emergency already has a referral.");
        if (!MedicalRules.IsActiveEmergency(e.Status)) return AccessResult<MedEmergencyDetail>.Conflict("closed", "The emergency is closed.");
        var r = await NewReferralAsync(caller, e.FactoryId, e.WorkerId.Value, b.HospitalId, e.VisitId, e.Id, MedicalRules.Norm(b.Urgency) ?? "EMERGENCY",
            Clean(b.Reason) ?? $"Emergency {e.Reference}: {e.EmergencyType.Replace('_', ' ').ToLowerInvariant()}", e.FirstAidGiven, traceId, ct);
        if (r.Referral is null) return AccessResult<MedEmergencyDetail>.Invalid("invalid_referral", r.Error!);
        r.Referral.Transport = Clip(Clean(b.Transport), 120);
        r.Referral.Escort = Clip(Clean(b.Escort), 120);
        e.ReferralId = r.Referral.Id;
        var from = e.Status;
        if (MedicalRules.CanMoveEmergency(e.Status, "TRANSFERRED")) e.Status = "TRANSFERRED";
        Event(e, caller, "REFERRAL", from, e.Status, $"Referred to hospital ({r.Referral.Reference})");
        _m.Audit(caller, e.FactoryId, "emergency.status", "emergency", e.Id, e.WorkerId, from, e.Status, r.Referral.Reference, traceId);
        e.UpdatedAt = DateTimeOffset.UtcNow;
        await Db.SaveChangesAsync(ct);
        await PingAsync(e, "referred", ct);
        return AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedEmergencyDetail>> CloseAsync(AccessContext caller, Guid id, MedEmergencyClose b, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } e) return NotFound<MedEmergencyDetail>("emergency");
        if (!Responds(caller)) return Denied<MedEmergencyDetail>("Only the medical team closes emergencies.");
        if (!MedicalRules.IsActiveEmergency(e.Status)) return AccessResult<MedEmergencyDetail>.Conflict("closed", $"The emergency is already {e.Status.ToLowerInvariant()}.");
        if (b.ExpectedVersion is { } v && v != e.Version) return Stale<MedEmergencyDetail>();
        if (e.Severity is null) return AccessResult<MedEmergencyDetail>.Invalid("severity_required", "Classify the severity before closing.");
        if (e.Status is "REPORTED" or "ACKNOWLEDGED") return AccessResult<MedEmergencyDetail>.Conflict("not_attended", "Record the response (on scene, treated or transferred) before closing.");
        if (Clean(b.ClosureNote) is not { } note) return AccessResult<MedEmergencyDetail>.Invalid("note_required", "Write the closure note (outcome, what was done).");
        if (b.FollowUpDate is { } fd && fd < Today) return AccessResult<MedEmergencyDetail>.Invalid("in_past", "The follow-up date can't be in the past.");
        var from = e.Status;
        e.Status = "CLOSED"; e.ClosedAt = DateTimeOffset.UtcNow; e.ClosureNote = Clip(note, 1000); e.UpdatedAt = e.ClosedAt.Value;
        Event(e, caller, "CLOSED", from, e.Status, null);
        _m.Audit(caller, e.FactoryId, "emergency.closed", "emergency", e.Id, e.WorkerId, from, e.Status, e.Reference, traceId);
        if (b.FollowUpDate is { } due && e.WorkerId is { } wid)
        {
            var fu = new MedicalFollowUp { FactoryId = e.FactoryId, WorkerId = wid, SourceType = "EMERGENCY", SourceId = e.Id, DueDate = due,
                Reason = Clip(Clean(b.FollowUpReason) ?? $"Check after emergency {e.Reference}", 500)!, CreatedByEmail = caller.Email };
            Db.MedicalFollowUps.Add(fu);
            _m.Audit(caller, e.FactoryId, "follow_up.created", "follow_up", fu.Id, wid, null, fu.Status, $"after {e.Reference}", traceId);
        }
        if (e.ReportedByUserId is { } rep && rep != caller.UserId)
            _m.Notify(rep, e.FactoryId, "medical.emergency_update", "Emergency closed", $"{e.Reference} was closed by the medical team.", $"/app/medical/emergencies/{e.Id}", "medical_emergency", e.Id);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedEmergencyDetail>(); }
        await PingAsync(e, "closed", ct);
        return AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedEmergencyDetail>> CancelAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } e) return NotFound<MedEmergencyDetail>("emergency");
        if (!Responds(caller)) return Denied<MedEmergencyDetail>("Only the medical team cancels an emergency (e.g. a false alarm).");
        if (e.Status is not ("REPORTED" or "ACKNOWLEDGED" or "RESPONDING")) return AccessResult<MedEmergencyDetail>.Conflict("cannot_cancel", "Only an emergency that nobody attended yet can be cancelled; close it instead.");
        if (Clean(reason) is not { } why) return AccessResult<MedEmergencyDetail>.Invalid("reason_required", "Give the reason (e.g. false alarm, duplicate).");
        var from = e.Status;
        e.Status = "CANCELLED"; e.ClosedAt = DateTimeOffset.UtcNow; e.ClosureNote = Clip(why, 1000); e.UpdatedAt = e.ClosedAt.Value;
        Event(e, caller, "CANCELLED", from, e.Status, why);
        _m.Audit(caller, e.FactoryId, "emergency.cancelled", "emergency", e.Id, e.WorkerId, from, e.Status, e.Reference, traceId);
        await Db.SaveChangesAsync(ct);
        await PingAsync(e, "cancelled", ct);
        return AccessResult<MedEmergencyDetail>.Ok(await DetailAsync(caller, e, ct));
    }

    public async Task<AccessResult<MedFallback>> FallbackAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var f = await _m.ViewFactoryAsync(caller, factoryId, ct);
        if (f is null)
        {
            var self = await _m.SelfWorkerAsync(caller, ct);
            if (self is null) return AccessResult<MedFallback>.Ok(new MedFallback(null, null, null, null, DefaultFallback));
            f = self.FactoryId;
        }
        return AccessResult<MedFallback>.Ok(await _m.FallbackAsync(f.Value, ct));
    }

    // ── Hospitals ──────────────────────────────────────────────────────────

    private static MedHospitalDto ToDto(Hospital h) => new(h.Id, h.FactoryId, h.Name, h.Kind, h.Address, h.Phone, h.EmergencyPhone, h.DistanceKm, h.Services, h.IsActive, h.Version);

    public async Task<AccessResult<IReadOnlyList<MedHospitalDto>>> HospitalsAsync(AccessContext caller, Guid? factoryId, bool includeInactive, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedHospitalDto>>();
        var q = InScope(Db.Hospitals.AsNoTracking(), caller, factoryId);
        if (!includeInactive) q = q.Where(h => h.IsActive);
        var list = await q.OrderBy(h => h.DistanceKm == null).ThenBy(h => h.DistanceKm).ThenBy(h => h.Name).ToListAsync(ct);
        return AccessResult<IReadOnlyList<MedHospitalDto>>.Ok(list.Select(ToDto).ToList());
    }

    public async Task<AccessResult<MedHospitalDto>> SaveHospitalAsync(AccessContext caller, Guid? id, MedHospitalWrite b, string? traceId, CancellationToken ct)
    {
        Hospital h;
        if (id is { } hid)
        {
            var found = await Db.Hospitals.FirstOrDefaultAsync(x => x.Id == hid, ct);
            if (found is null || !caller.CanAccessFactory(found.FactoryId)) return NotFound<MedHospitalDto>("hospital");
            if (b.ExpectedVersion is { } v && v != found.Version) return Stale<MedHospitalDto>();
            h = found;
        }
        else
        {
            if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is not { } f) return NoFactory<MedHospitalDto>();
            h = new Hospital { FactoryId = f };
            Db.Hospitals.Add(h);
        }
        if (Clean(b.Name) is { } name) h.Name = Clip(name, 160)!; else if (id is null) return AccessResult<MedHospitalDto>.Invalid("name_required", "The hospital name is required.");
        var kind = MedicalRules.Norm(b.Kind) ?? (id is null ? "GOVERNMENT" : h.Kind);
        if (!MedicalRules.Is(kind, MedicalRules.HospitalKinds)) return AccessResult<MedHospitalDto>.Invalid("invalid_kind", "Kind must be government, private, NGO or specialist.");
        if (b.DistanceKm is { } d && (d < 0 || d > 1000)) return AccessResult<MedHospitalDto>.Invalid("invalid_distance", "Distance must be 0–1000 km.");
        h.Kind = kind;
        if (b.Address is not null) h.Address = Clip(Clean(b.Address), 300);
        if (b.Phone is not null) h.Phone = Clip(Clean(b.Phone), 40);
        if (b.EmergencyPhone is not null) h.EmergencyPhone = Clip(Clean(b.EmergencyPhone), 40);
        if (b.DistanceKm is not null) h.DistanceKm = b.DistanceKm;
        if (b.Services is not null) h.Services = Clip(Clean(b.Services), 500);
        if (b.IsActive is { } active) h.IsActive = active;
        h.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, h.FactoryId, id is null ? "hospital.created" : "hospital.updated", "hospital", h.Id, null, null, h.IsActive ? "active" : "inactive", h.Name, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedHospitalDto>(); }
        catch (DbUpdateException ex) when (IsUnique(ex)) { return AccessResult<MedHospitalDto>.Conflict("duplicate_hospital", "This factory already lists a hospital with that name."); }
        return id is null ? AccessResult<MedHospitalDto>.Created(ToDto(h)) : AccessResult<MedHospitalDto>.Ok(ToDto(h));
    }

    // ── Referrals ──────────────────────────────────────────────────────────

    private async Task<(HospitalReferral? Referral, string? Error)> NewReferralAsync(AccessContext caller, Guid factoryId, Guid workerId, Guid? hospitalId, Guid? visitId, Guid? emergencyId,
        string urgency, string reason, string? summary, string? traceId, CancellationToken ct)
    {
        if (!MedicalRules.Is(urgency, MedicalRules.Urgencies)) return (null, "Urgency must be routine, urgent or emergency.");
        if (hospitalId is not { } hid || !await Db.Hospitals.AnyAsync(h => h.Id == hid && h.FactoryId == factoryId && h.IsActive, ct))
            return (null, "Choose a hospital from this factory's hospital directory.");
        var r = new HospitalReferral
        {
            Reference = await _m.NextReferenceAsync("RF", ct), FactoryId = factoryId, WorkerId = workerId, HospitalId = hid, VisitId = visitId, EmergencyId = emergencyId,
            Urgency = urgency, Reason = Clip(reason, 1000)!, ClinicalSummary = Clip(Clean(summary), 4000), ReferredByUserId = caller.UserId, ReferredByEmail = caller.Email,
        };
        Db.HospitalReferrals.Add(r);
        _m.Audit(caller, factoryId, "referral.created", "referral", r.Id, workerId, null, r.Status, $"{r.Reference} · {urgency}", traceId);
        await _m.NotifyHoldersAsync(factoryId, Permissions.MedicalReferralsManage, "medical.referral", $"{urgency.ToLowerInvariant()} hospital referral",
            $"{r.Reference} needs arranging (transport, escort, appointment).", $"/app/medical/referrals/{r.Id}", "medical_referral", r.Id, caller.UserId, ct);
        return (r, null);
    }

    private IQueryable<HospitalReferral> VisibleReferrals(AccessContext c, Guid? factoryId) => InScope(Db.HospitalReferrals.AsNoTracking(), c, factoryId);

    public async Task<AccessResult<MedPage<MedReferralListItem>>> ReferralsAsync(AccessContext caller, Guid? factoryId, string? status, Guid? workerId, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedReferralListItem>>();
        var (p, size) = Paging(page, pageSize);
        var q = VisibleReferrals(caller, factoryId);
        if (MedicalRules.Norm(status) is { } st) q = st == "OPEN" ? q.Where(r => r.Status != "CLOSED" && r.Status != "CANCELLED") : q.Where(r => r.Status == st);
        if (workerId is { } w) q = q.Where(r => r.WorkerId == w);
        var days = HistoryWindow.Of(from, to);
        if (days.From is { } since) q = q.Where(x => x.CreatedAt >= since);
        if (days.Before is { } before) q = q.Where(x => x.CreatedAt < before);
        var total = await q.CountAsync(ct);
        var items = await MedicalQueries.ReferralItemsAsync(_m, q.OrderByDescending(r => r.CreatedAt).Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedReferralListItem>>.Ok(new MedPage<MedReferralListItem>(items, p, size, total));
    }

    private async Task<MedReferralDetail> ReferralDetailAsync(AccessContext caller, HospitalReferral r, CancellationToken ct)
    {
        var item = (await MedicalQueries.ReferralItemsAsync(_m, Db.HospitalReferrals.AsNoTracking().Where(x => x.Id == r.Id), ct))[0];
        var h = await Db.Hospitals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.HospitalId, ct);
        var visitRef = r.VisitId is { } v ? await Db.MedicalVisits.AsNoTracking().Where(x => x.Id == v).Select(x => x.Reference).FirstOrDefaultAsync(ct) : null;
        var emRef = r.EmergencyId is { } e ? await Db.EmergencyIncidents.AsNoTracking().Where(x => x.Id == e).Select(x => x.Reference).FirstOrDefaultAsync(ct) : null;
        var docs = await MedicalQueries.DocumentItemsAsync(_m, caller, Db.MedicalDocuments.AsNoTracking().Where(d => d.SourceType == "REFERRAL" && d.SourceId == r.Id), ct);
        var coordinate = (caller.Has(Permissions.MedicalReferralsManage) || caller.Has(Permissions.MedicalClinicalDecide)) && MedicalRules.IsOpenReferral(r.Status);
        return new MedReferralDetail(item, r.HospitalId, h is null ? null : ToDto(h), r.Reason, r.ClinicalSummary, r.Transport, r.Escort, r.HospitalVisitDate, r.HospitalFindings, r.Outcome,
            r.VisitId, visitRef, r.EmergencyId, emRef, r.FollowUpId, r.CoordinatorEmail, r.ClosedAt, r.CancelReason, docs, r.Version,
            new MedReferralCapabilities(coordinate, coordinate && r.Status is "REQUESTED" or "ARRANGED"));
    }

    private async Task<HospitalReferral?> ReferralInScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var r = await Db.HospitalReferrals.FirstOrDefaultAsync(x => x.Id == id, ct);
        return r is not null && caller.CanAccessFactory(r.FactoryId) ? r : null;
    }

    public async Task<AccessResult<MedReferralDetail>> ReferralAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await ReferralInScopeAsync(caller, id, ct) is not { } r) return NotFound<MedReferralDetail>("referral");
        var d = await ReferralDetailAsync(caller, r, ct);
        await _m.AuditReadAsync(caller, r.FactoryId, "referral.viewed", "referral", r.Id, r.WorkerId, r.Reference, traceId, ct);
        return AccessResult<MedReferralDetail>.Ok(d);
    }

    public async Task<AccessResult<MedReferralDetail>> CreateReferralAsync(AccessContext caller, MedReferralCreate b, string? traceId, CancellationToken ct)
    {
        Guid workerId, factoryId;
        if (b.VisitId is { } vid)
        {
            var v = await Db.MedicalVisits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == vid, ct);
            if (v is null || !caller.CanAccessFactory(v.FactoryId)) return AccessResult<MedReferralDetail>.Invalid("visit_not_found", "No such visit.");
            workerId = v.WorkerId; factoryId = v.FactoryId;
        }
        else if (await _m.WorkerAsync(caller, b.WorkerId, ct) is { } w) { workerId = w.Id; factoryId = w.FactoryId; }
        else return AccessResult<MedReferralDetail>.Invalid("worker_required", "Choose the worker or refer from a visit.");
        if (Clean(b.Reason) is not { } reason) return AccessResult<MedReferralDetail>.Invalid("reason_required", "Write why the worker is referred (for the hospital).");
        var (r, err) = await NewReferralAsync(caller, factoryId, workerId, b.HospitalId, b.VisitId, b.EmergencyId, MedicalRules.Norm(b.Urgency) ?? "ROUTINE", reason, b.ClinicalSummary, traceId, ct);
        if (r is null) return AccessResult<MedReferralDetail>.Invalid("invalid_referral", err!);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedReferralDetail>.Created(await ReferralDetailAsync(caller, r, ct));
    }

    public async Task<AccessResult<MedReferralDetail>> UpdateReferralAsync(AccessContext caller, Guid id, MedReferralUpdate b, string? traceId, CancellationToken ct)
    {
        if (await ReferralInScopeAsync(caller, id, ct) is not { } r) return NotFound<MedReferralDetail>("referral");
        if (!MedicalRules.IsOpenReferral(r.Status)) return AccessResult<MedReferralDetail>.Conflict("closed", $"The referral is {r.Status.ToLowerInvariant()}.");
        if (b.ExpectedVersion is { } v && v != r.Version) return Stale<MedReferralDetail>();
        var to = MedicalRules.Norm(b.Status) ?? r.Status;
        if (!MedicalRules.CanMoveReferral(r.Status, to))
            return AccessResult<MedReferralDetail>.Conflict("invalid_transition", $"A referral can't go from {r.Status.ToLowerInvariant().Replace('_', ' ')} to {to.ToLowerInvariant().Replace('_', ' ')}.");
        if (to == "CLOSED" && Clean(b.Outcome) is null && r.Outcome is null) return AccessResult<MedReferralDetail>.Invalid("outcome_required", "Record the outcome before closing the referral.");
        if (b.FollowUpDate is { } fd && fd < Today) return AccessResult<MedReferralDetail>.Invalid("in_past", "The follow-up date can't be in the past.");
        if (b.Transport is not null) r.Transport = Clip(Clean(b.Transport), 120);
        if (b.Escort is not null) r.Escort = Clip(Clean(b.Escort), 120);
        if (b.AppointmentAt is not null) r.AppointmentAt = b.AppointmentAt;
        if (b.HospitalVisitDate is not null) r.HospitalVisitDate = b.HospitalVisitDate;
        if (b.HospitalFindings is not null) r.HospitalFindings = Clip(Clean(b.HospitalFindings), 4000);
        if (b.Outcome is not null) r.Outcome = Clip(Clean(b.Outcome), 1000);
        var from = r.Status;
        r.Status = to;
        r.CoordinatorEmail = caller.Has(Permissions.MedicalReferralsManage) ? caller.Email : r.CoordinatorEmail;
        if (to == "CLOSED") r.ClosedAt = DateTimeOffset.UtcNow;
        r.UpdatedAt = DateTimeOffset.UtcNow;
        if (b.FollowUpDate is { } due && r.FollowUpId is null)
        {
            var fu = new MedicalFollowUp { FactoryId = r.FactoryId, WorkerId = r.WorkerId, SourceType = "REFERRAL", SourceId = r.Id, DueDate = due,
                Reason = Clip(Clean(b.FollowUpReason) ?? $"Review after hospital referral {r.Reference}", 500)!, CreatedByEmail = caller.Email };
            Db.MedicalFollowUps.Add(fu);
            r.FollowUpId = fu.Id;
            _m.Audit(caller, r.FactoryId, "follow_up.created", "follow_up", fu.Id, r.WorkerId, null, fu.Status, $"after {r.Reference}", traceId);
        }
        _m.Audit(caller, r.FactoryId, from == to ? "referral.updated" : "referral.status", "referral", r.Id, r.WorkerId, from, to, r.Reference, traceId);
        if (from != to && to is "RETURNED" or "ADMITTED")
            await _m.NotifyHoldersAsync(r.FactoryId, Permissions.MedicalClinicalDecide, "medical.referral", $"Referral {to.ToLowerInvariant()}",
                $"{r.Reference}: the worker {(to == "ADMITTED" ? "was admitted" : "is back")}. Review the hospital record.", $"/app/medical/referrals/{r.Id}", "medical_referral", r.Id, caller.UserId, ct);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedReferralDetail>(); }
        return AccessResult<MedReferralDetail>.Ok(await ReferralDetailAsync(caller, r, ct));
    }

    public async Task<AccessResult<MedReferralDetail>> CancelReferralAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct)
    {
        if (await ReferralInScopeAsync(caller, id, ct) is not { } r) return NotFound<MedReferralDetail>("referral");
        if (r.Status is not ("REQUESTED" or "ARRANGED")) return AccessResult<MedReferralDetail>.Conflict("cannot_cancel", "Once the worker reached the hospital the referral is closed with its outcome instead.");
        if (Clean(reason) is not { } why) return AccessResult<MedReferralDetail>.Invalid("reason_required", "Give the reason for cancelling.");
        var from = r.Status;
        r.Status = "CANCELLED"; r.CancelReason = Clip(why, 500); r.ClosedAt = DateTimeOffset.UtcNow; r.UpdatedAt = r.ClosedAt.Value;
        _m.Audit(caller, r.FactoryId, "referral.cancelled", "referral", r.Id, r.WorkerId, from, r.Status, r.Reference, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedReferralDetail>.Ok(await ReferralDetailAsync(caller, r, ct));
    }
}
