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
/// Worker medical profiles, visits (registration → assessment → consultation →
/// completion), prescriptions, appointments, follow-ups and the worker's own
/// medical page. Clinical decisions need medical.clinical.decide, finalising a
/// prescription needs medical.prescribe; every opening of a clinical record and
/// every change is written to the medical access log.
/// </summary>
public sealed class MedicalCareService : IMedicalCareService
{
    private readonly MedicalCore _m;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalCareService(MedicalCore core) { _m = core; }

    // ── Directory ──────────────────────────────────────────────────────────

    public async Task<AccessResult<IReadOnlyList<MedWorker>>> SearchWorkersAsync(AccessContext caller, Guid? factoryId, string? q, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedWorker>>();
        var query = InScope(Db.Workers.AsNoTracking(), caller, factoryId).Where(w => w.Status == "Active");
        if (Clean(q) is { } s)
        {
            var like = $"%{s}%";
            query = query.Where(w => EF.Functions.ILike(w.WorkerCode, like) || EF.Functions.ILike(w.FullName, like) || (w.EmployeeCode != null && EF.Functions.ILike(w.EmployeeCode, like)));
        }
        var ids = await query.OrderBy(w => w.WorkerCode).Select(w => w.Id).Take(30).ToListAsync(ct);
        var map = await _m.WorkersAsync(ids, ct);
        return AccessResult<IReadOnlyList<MedWorker>>.Ok(ids.Select(i => map[i]).ToList());
    }

    public async Task<AccessResult<MedOrg>> OrgAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var f = await _m.ViewFactoryAsync(caller, factoryId, ct);
        if (f is null) return NoFactory<MedOrg>();
        var departments = await Db.Departments.AsNoTracking().Where(d => d.FactoryId == f && d.IsActive).OrderBy(d => d.Name)
            .Select(d => new MedOrgRef(d.Id.ToString(), d.Name)).ToListAsync(ct);
        var lines = await Db.ProductionLines.AsNoTracking().Where(l => l.FactoryId == f && l.IsActive).OrderBy(l => l.Name)
            .Select(l => new MedOrgRef(l.Id, l.Name)).ToListAsync(ct);
        return AccessResult<MedOrg>.Ok(new MedOrg(f.Value, departments, lines));
    }

    public async Task<AccessResult<IReadOnlyList<MedStaff>>> StaffAsync(AccessContext caller, Guid? factoryId, string? kind, CancellationToken ct)
    {
        var f = await _m.ViewFactoryAsync(caller, factoryId, ct);
        if (f is null) return NoFactory<IReadOnlyList<MedStaff>>();
        var perm = kind switch
        {
            "complaints" => Permissions.MedicalComplaintsManage,
            "referrals" => Permissions.MedicalReferralsManage,
            "pharmacy" => Permissions.MedicalPharmacyDispense,
            _ => Permissions.MedicalClinicalDecide,
        };
        var ids = await _m.HoldersAsync(f.Value, perm, ct);
        var users = await Db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Email, u.FullName }).ToListAsync(ct);
        var roles = await Db.UserRoles.AsNoTracking().Where(r => ids.Contains(r.UserId)).ToListAsync(ct);
        return AccessResult<IReadOnlyList<MedStaff>>.Ok(users.OrderBy(u => u.FullName ?? u.Email)
            .Select(u => new MedStaff(u.Id, u.Email, u.FullName, roles.Where(r => r.UserId == u.Id).Select(r => r.RoleId).Where(SystemRoles.Medical.Contains).ToList())).ToList());
    }

    // ── Profiles ───────────────────────────────────────────────────────────

    public async Task<AccessResult<MedPage<MedProfileListItem>>> ProfilesAsync(AccessContext caller, Guid? factoryId, string? q, int page, int pageSize, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedProfileListItem>>();
        var (p, size) = Paging(page, pageSize);
        var workers = InScope(Db.Workers.AsNoTracking(), caller, factoryId);
        if (Clean(q) is { } s)
        {
            var like = $"%{s}%";
            workers = workers.Where(w => EF.Functions.ILike(w.WorkerCode, like) || EF.Functions.ILike(w.FullName, like) || (w.EmployeeCode != null && EF.Functions.ILike(w.EmployeeCode, like)));
        }
        else
        {
            // Without a search, list the workers the medical centre knows: a profile or a visit.
            workers = workers.Where(w => Db.MedicalProfiles.Any(m => m.WorkerId == w.Id) || Db.MedicalVisits.Any(v => v.WorkerId == w.Id));
        }
        var total = await workers.CountAsync(ct);
        var rows = await workers.OrderBy(w => w.WorkerCode).Skip((p - 1) * size).Take(size)
            .Select(w => new
            {
                w.Id,
                Profile = Db.MedicalProfiles.Where(m => m.WorkerId == w.Id).Select(m => new { m.BloodGroup, m.Allergies, m.ChronicConditions }).FirstOrDefault(),
                LastVisit = Db.MedicalVisits.Where(v => v.WorkerId == w.Id).Max(v => (DateTimeOffset?)v.ArrivedAt),
                Visits = Db.MedicalVisits.Count(v => v.WorkerId == w.Id),
            }).ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.Id), ct);
        return AccessResult<MedPage<MedProfileListItem>>.Ok(new MedPage<MedProfileListItem>(rows.Select(r => new MedProfileListItem(map[r.Id], r.Profile?.BloodGroup,
            !string.IsNullOrWhiteSpace(r.Profile?.Allergies), !string.IsNullOrWhiteSpace(r.Profile?.ChronicConditions), r.LastVisit, r.Visits)).ToList(), p, size, total));
    }

    private static MedConsentDto ToDto(MedicalConsent c) => new(c.Id, c.Kind, c.Granted, c.Note, c.RecordedAt, c.RecordedByEmail, c.WithdrawnAt, c.WithdrawnByEmail);

    private async Task<MedProfileDetail> ProfileDetailAsync(AccessContext caller, WorkerProfile w, CancellationToken ct, DateOnly? from = null, DateOnly? to = null)
    {
        var prof = await Db.MedicalProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.WorkerId == w.Id, ct);
        var consents = await Db.MedicalConsents.AsNoTracking().Where(x => x.WorkerId == w.Id).OrderByDescending(x => x.RecordedAt).ToListAsync(ct);
        var worker = await _m.WorkerDtoAsync(w.Id, ct);
        // Without dates the newest of each kind; with dates everything of that period.
        var days = HistoryWindow.Of(from, to);
        var (since, before, chosen) = (days.From ?? DateTimeOffset.MinValue, days.Before ?? DateTimeOffset.MaxValue, from is not null || to is not null);
        var (first, last) = (from ?? DateOnly.MinValue, to ?? DateOnly.MaxValue);
        int Most(int usual) => chosen ? 500 : usual;
        var visits = await VisitItemsAsync(Db.MedicalVisits.AsNoTracking().Where(v => v.WorkerId == w.Id && v.ArrivedAt >= since && v.ArrivedAt < before).OrderByDescending(v => v.ArrivedAt).Take(Most(50)), true, ct);
        var rx = await PrescriptionItemsAsync(Db.Prescriptions.AsNoTracking().Where(x => x.WorkerId == w.Id && x.CreatedAt >= since && x.CreatedAt < before).OrderByDescending(x => x.CreatedAt).Take(Most(50)), ct);
        var referrals = await MedicalQueries.ReferralItemsAsync(_m, Db.HospitalReferrals.AsNoTracking().Where(x => x.WorkerId == w.Id && x.CreatedAt >= since && x.CreatedAt < before).OrderByDescending(x => x.CreatedAt).Take(Most(30)), ct);
        var follow = await FollowUpItemsAsync(Db.MedicalFollowUps.AsNoTracking().Where(x => x.WorkerId == w.Id && x.DueDate >= first && x.DueDate <= last).OrderByDescending(x => x.DueDate).Take(Most(30)), ct);
        var checkups = await MedicalQueries.CheckupRecordsAsync(_m, Db.CheckupRecords.AsNoTracking().Where(x => x.WorkerId == w.Id && x.ScheduledOn >= first && x.ScheduledOn <= last).OrderByDescending(x => x.ScheduledOn).Take(Most(20)), true, ct);
        var docs = await MedicalQueries.DocumentItemsAsync(_m, caller, Db.MedicalDocuments.AsNoTracking().Where(d => d.WorkerId == w.Id && d.CreatedAt >= since && d.CreatedAt < before).OrderByDescending(d => d.CreatedAt).Take(Most(30)), ct);
        var appts = caller.Has(Permissions.MedicalAppointmentsManage) || caller.Has(Permissions.MedicalRecordsView)
            ? await AppointmentItemsAsync(Db.MedicalAppointments.AsNoTracking().Where(a => a.WorkerId == w.Id && (a.ScheduledAt ?? a.CreatedAt) >= since && (a.ScheduledAt ?? a.CreatedAt) < before).OrderByDescending(a => a.CreatedAt).Take(Most(20)), ct)
            : new List<MedAppointmentDto>();
        return new MedProfileDetail(worker, w.FactoryId, new MedEmergencyContact(w.EmergencyContactName, w.EmergencyContactPhone, w.EmergencyContactRelation),
            prof is null ? new MedProfileDto(null, null, null, null, null, null, null, null, null, 0)
                : new MedProfileDto(prof.BloodGroup, prof.Allergies, prof.ChronicConditions, prof.CurrentMedications, prof.PastHistory, prof.Disabilities, prof.Notes, prof.UpdatedAt, prof.UpdatedByEmail, prof.Version),
            consents.Select(ToDto).ToList(), visits, rx, referrals, follow, checkups, docs, appts);
    }

    public async Task<AccessResult<MedProfileDetail>> ProfileAsync(AccessContext caller, Guid workerId, DateOnly? from, DateOnly? to, string? traceId, CancellationToken ct)
    {
        if (await _m.WorkerAsync(caller, workerId, ct) is not { } w) return NotFound<MedProfileDetail>("worker");
        var detail = await ProfileDetailAsync(caller, w, ct, from, to);
        await _m.AuditReadAsync(caller, w.FactoryId, "profile.viewed", "worker", w.Id, w.Id, $"medical profile of {w.WorkerCode}", traceId, ct);
        return AccessResult<MedProfileDetail>.Ok(detail);
    }

    public async Task<AccessResult<MedProfileDetail>> SaveProfileAsync(AccessContext caller, Guid workerId, MedProfileWrite b, string? traceId, CancellationToken ct)
    {
        if (await _m.WorkerAsync(caller, workerId, ct) is not { } w) return NotFound<MedProfileDetail>("worker");
        var blood = Clean(b.BloodGroup)?.ToUpperInvariant();
        if (blood is not null && !MedicalRules.BloodGroups.Contains(blood)) return AccessResult<MedProfileDetail>.Invalid("invalid_blood_group", "Blood group must be one of A+, A-, B+, B-, AB+, AB-, O+, O-.");
        var prof = await Db.MedicalProfiles.FirstOrDefaultAsync(x => x.WorkerId == w.Id, ct);
        var creating = prof is null;
        if (prof is null)
        {
            prof = new MedicalProfile { FactoryId = w.FactoryId, WorkerId = w.Id, UpdatedByEmail = caller.Email };
            Db.MedicalProfiles.Add(prof);
        }
        else if (b.ExpectedVersion is { } v && v != prof.Version) return Stale<MedProfileDetail>();
        prof.BloodGroup = blood;
        prof.Allergies = Clip(Clean(b.Allergies), 2000);
        prof.ChronicConditions = Clip(Clean(b.ChronicConditions), 2000);
        prof.CurrentMedications = Clip(Clean(b.CurrentMedications), 2000);
        prof.PastHistory = Clip(Clean(b.PastHistory), 4000);
        prof.Disabilities = Clip(Clean(b.Disabilities), 1000);
        prof.Notes = Clip(Clean(b.Notes), 2000);
        prof.UpdatedAt = DateTimeOffset.UtcNow;
        prof.UpdatedByEmail = caller.Email;
        _m.Audit(caller, w.FactoryId, creating ? "profile.created" : "profile.updated", "worker", w.Id, w.Id, detail: $"medical profile of {w.WorkerCode}", traceId: traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedProfileDetail>(); }
        catch (DbUpdateException ex) when (IsUnique(ex)) { return AccessResult<MedProfileDetail>.Conflict("profile_exists", "The profile was just created by someone else. Reload and try again."); }
        return AccessResult<MedProfileDetail>.Ok(await ProfileDetailAsync(caller, w, ct));
    }

    public async Task<AccessResult<MedConsentDto>> RecordConsentAsync(AccessContext caller, Guid workerId, MedConsentWrite b, string? traceId, CancellationToken ct)
    {
        if (await _m.WorkerAsync(caller, workerId, ct) is not { } w) return NotFound<MedConsentDto>("worker");
        var kind = MedicalRules.Norm(b.Kind);
        if (!MedicalRules.Is(kind, MedicalRules.ConsentKinds)) return AccessResult<MedConsentDto>.Invalid("invalid_kind", "Choose what the consent is for: treatment, data sharing, referral sharing or checkup.");
        if (b.Granted is null) return AccessResult<MedConsentDto>.Invalid("granted_required", "Say whether the worker gave or refused consent.");
        var c = new MedicalConsent { FactoryId = w.FactoryId, WorkerId = w.Id, Kind = kind!, Granted = b.Granted.Value, Note = Clip(Clean(b.Note), 500), RecordedByUserId = caller.UserId, RecordedByEmail = caller.Email };
        Db.MedicalConsents.Add(c);
        _m.Audit(caller, w.FactoryId, "consent.recorded", "consent", c.Id, w.Id, null, c.Granted ? "GRANTED" : "REFUSED", kind, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedConsentDto>.Created(ToDto(c));
    }

    public async Task<AccessResult<MedConsentDto>> WithdrawConsentAsync(AccessContext caller, Guid consentId, string? traceId, CancellationToken ct)
    {
        var c = await Db.MedicalConsents.FirstOrDefaultAsync(x => x.Id == consentId, ct);
        if (c is null || !caller.CanAccessFactory(c.FactoryId)) return NotFound<MedConsentDto>("consent");
        if (c.WithdrawnAt is not null) return AccessResult<MedConsentDto>.Conflict("already_withdrawn", "This consent was already withdrawn.");
        c.WithdrawnAt = DateTimeOffset.UtcNow;
        c.WithdrawnByEmail = caller.Email;
        _m.Audit(caller, c.FactoryId, "consent.withdrawn", "consent", c.Id, c.WorkerId, c.Granted ? "GRANTED" : "REFUSED", "WITHDRAWN", c.Kind, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedConsentDto>.Ok(ToDto(c));
    }

    // ── Visits ─────────────────────────────────────────────────────────────

    internal async Task<List<MedVisitListItem>> VisitItemsAsync(IQueryable<MedicalVisit> q, bool clinical, CancellationToken ct)
    {
        var rows = await q.Select(v => new
        {
            v.Id, v.Reference, v.FactoryId, v.WorkerId, v.VisitType, v.Status, v.ArrivedAt, v.ChiefComplaint, v.Outcome, v.ClinicianEmail, v.CompletedAt,
            Triage = Db.ClinicalAssessments.Where(a => a.VisitId == v.Id).OrderByDescending(a => a.RecordedAt).Select(a => a.Triage).FirstOrDefault(),
        }).ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        return rows.Select(r => new MedVisitListItem(r.Id, r.Reference, r.FactoryId, map[r.WorkerId], r.VisitType, r.Status, r.ArrivedAt,
            clinical ? r.ChiefComplaint : null, r.Triage, r.Outcome, r.ClinicianEmail, r.CompletedAt)).ToList();
    }

    public async Task<AccessResult<MedPage<MedVisitListItem>>> VisitsAsync(AccessContext caller, MedVisitQuery query, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, query.FactoryId)) return NoFactory<MedPage<MedVisitListItem>>();
        var (p, size) = Paging(query.Page, query.PageSize);
        var q = InScope(Db.MedicalVisits.AsNoTracking(), caller, query.FactoryId);
        if (MedicalRules.Norm(query.Status) is { } st)
            q = st == "OPEN" ? q.Where(v => MedicalRules.OpenVisitStatuses.Contains(v.Status)) : q.Where(v => v.Status == st);
        if (query.WorkerId is { } wid) q = q.Where(v => v.WorkerId == wid);
        if (query.From is { } from) { var t = DayStart(from); q = q.Where(v => v.ArrivedAt >= t); }
        if (query.To is { } to) { var t = DayStart(to.AddDays(1)); q = q.Where(v => v.ArrivedAt < t); }
        if (Clean(query.Q) is { } s)
        {
            var like = $"%{s}%";
            q = q.Where(v => EF.Functions.ILike(v.Reference, like) || Db.Workers.Any(w => w.Id == v.WorkerId && (EF.Functions.ILike(w.WorkerCode, like) || EF.Functions.ILike(w.FullName, like))));
        }
        var total = await q.CountAsync(ct);
        var items = await VisitItemsAsync(q.OrderByDescending(v => v.ArrivedAt).Skip((p - 1) * size).Take(size), true, ct);
        return AccessResult<MedPage<MedVisitListItem>>.Ok(new MedPage<MedVisitListItem>(items, p, size, total));
    }

    private static MedAssessmentDto ToDto(ClinicalAssessment a) => new(a.Id, a.TemperatureC, a.PulseBpm, a.SystolicBp, a.DiastolicBp, a.RespiratoryRate, a.SpO2,
        a.WeightKg, a.HeightCm, a.PainScore, a.Triage, a.Notes, a.RecordedAt, a.RecordedByEmail);

    private async Task<MedVisitDetail> VisitDetailAsync(AccessContext caller, MedicalVisit v, CancellationToken ct)
    {
        var worker = await _m.WorkerDtoAsync(v.WorkerId, ct);
        var prof = await Db.MedicalProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.WorkerId == v.WorkerId, ct);
        var assessments = await Db.ClinicalAssessments.AsNoTracking().Where(a => a.VisitId == v.Id).OrderBy(a => a.RecordedAt).ToListAsync(ct);
        var rx = await PrescriptionItemsAsync(Db.Prescriptions.AsNoTracking().Where(x => x.VisitId == v.Id).OrderBy(x => x.CreatedAt), ct);
        var refs = await MedicalQueries.ReferralItemsAsync(_m, Db.HospitalReferrals.AsNoTracking().Where(x => x.VisitId == v.Id), ct);
        var follow = await FollowUpItemsAsync(Db.MedicalFollowUps.AsNoTracking().Where(x => x.SourceType == "VISIT" && x.SourceId == v.Id || x.Id == v.FollowUpId), ct);
        var docs = await MedicalQueries.DocumentItemsAsync(_m, caller, Db.MedicalDocuments.AsNoTracking().Where(d => d.SourceType == "VISIT" && d.SourceId == v.Id), ct);
        var emRef = v.EmergencyId is { } eid ? await Db.EmergencyIncidents.AsNoTracking().Where(e => e.Id == eid).Select(e => e.Reference).FirstOrDefaultAsync(ct) : null;
        var open = MedicalRules.OpenVisitStatuses.Contains(v.Status);
        var can = new MedVisitCapabilities(
            caller.Has(Permissions.MedicalRecordsManage) && MedicalRules.CanAssess(v.Status),
            caller.Has(Permissions.MedicalClinicalDecide) && MedicalRules.CanConsult(v.Status),
            caller.Has(Permissions.MedicalClinicalDecide) && MedicalRules.CanComplete(v.Status),
            caller.Has(Permissions.MedicalRecordsManage) && MedicalRules.CanCancelVisit(v.Status),
            caller.Has(Permissions.MedicalPrescribe) && v.Status != "CANCELLED",
            (caller.Has(Permissions.MedicalRecordsManage) || caller.Has(Permissions.MedicalPrescribe)) && v.Status != "CANCELLED",
            caller.Has(Permissions.MedicalClinicalDecide) && (open || v.Status == "COMPLETED"));
        return new MedVisitDetail(v.Id, v.Reference, v.FactoryId, worker, v.VisitType, v.Status, v.ArrivedAt, v.ChiefComplaint, v.ClinicalNotes, v.Diagnosis, v.TreatmentPlan, v.Outcome,
            v.RegisteredByEmail, v.ClinicianEmail, v.ConsultationStartedAt, v.CompletedAt, v.CancelReason, v.AppointmentId, v.EmergencyId, emRef, v.FollowUpId,
            prof?.Allergies, prof?.ChronicConditions, prof?.CurrentMedications,
            assessments.Select(ToDto).ToList(), rx, refs, follow, docs, v.Version, can);
    }

    private async Task<MedicalVisit?> VisitInScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var v = await Db.MedicalVisits.FirstOrDefaultAsync(x => x.Id == id, ct);
        return v is not null && caller.CanAccessFactory(v.FactoryId) ? v : null;
    }

    public async Task<AccessResult<MedVisitDetail>> VisitAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await VisitInScopeAsync(caller, id, ct) is not { } v) return NotFound<MedVisitDetail>("visit");
        var d = await VisitDetailAsync(caller, v, ct);
        await _m.AuditReadAsync(caller, v.FactoryId, "visit.viewed", "visit", v.Id, v.WorkerId, v.Reference, traceId, ct);
        return AccessResult<MedVisitDetail>.Ok(d);
    }

    /// <summary>Registers a visit (also used by appointment check-in and emergencies). Saves nothing; the caller saves.</summary>
    internal async Task<(MedicalVisit? Visit, string? Error)> NewVisitAsync(AccessContext caller, WorkerProfile w, string type, string complaint, Guid? appointmentId, Guid? emergencyId, Guid? followUpId, string? traceId, CancellationToken ct)
    {
        if (!caller.Has(Permissions.MedicalRecordsManage)) return (null, "Registering a medical visit needs the permission to record clinical information.");
        var open = await Db.MedicalVisits.AsNoTracking().Where(x => x.WorkerId == w.Id && MedicalRules.OpenVisitStatuses.Contains(x.Status)).Select(x => x.Reference).FirstOrDefaultAsync(ct);
        if (open is not null) return (null, $"{w.WorkerCode} already has an open visit ({open}). Finish or cancel it first.");
        var v = new MedicalVisit
        {
            Reference = await _m.NextReferenceAsync("MV", ct), FactoryId = w.FactoryId, WorkerId = w.Id, VisitType = type, ChiefComplaint = Clip(complaint, 1000)!,
            AppointmentId = appointmentId, EmergencyId = emergencyId, FollowUpId = followUpId, RegisteredByUserId = caller.UserId, RegisteredByEmail = caller.Email,
        };
        Db.MedicalVisits.Add(v);
        _m.Audit(caller, w.FactoryId, "visit.registered", "visit", v.Id, w.Id, null, v.Status, $"{v.Reference} · {type}", traceId);
        return (v, null);
    }

    public async Task<AccessResult<MedVisitDetail>> CreateVisitAsync(AccessContext caller, MedVisitCreate b, string? traceId, CancellationToken ct)
    {
        if (await _m.WorkerAsync(caller, b.WorkerId, ct) is not { } w) return AccessResult<MedVisitDetail>.Invalid("worker_required", "Choose the worker (search by Worker ID or name).");
        if (b.FactoryId is { } f && f != w.FactoryId) return AccessResult<MedVisitDetail>.Invalid("factory_mismatch", "The worker belongs to another factory.");
        var type = MedicalRules.Norm(b.VisitType) ?? "WALK_IN";
        if (!MedicalRules.Is(type, MedicalRules.VisitTypes)) return AccessResult<MedVisitDetail>.Invalid("invalid_type", "Visit type must be walk-in, appointment, emergency, follow-up or checkup.");
        if (Clean(b.ChiefComplaint) is not { } complaint) return AccessResult<MedVisitDetail>.Invalid("complaint_required", "Write the worker's main complaint (why they came).");
        if (b.FollowUpId is { } fu && !await Db.MedicalFollowUps.AnyAsync(x => x.Id == fu && x.WorkerId == w.Id, ct))
            return AccessResult<MedVisitDetail>.Invalid("follow_up_mismatch", "That follow-up belongs to another worker.");
        var (v, err) = await NewVisitAsync(caller, w, type, complaint, b.AppointmentId, b.EmergencyId, b.FollowUpId, traceId, ct);
        if (v is null) return err!.StartsWith("Registering", StringComparison.Ordinal) ? Denied<MedVisitDetail>(err) : AccessResult<MedVisitDetail>.Conflict("open_visit", err);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedVisitDetail>.Created(await VisitDetailAsync(caller, v, ct));
    }

    public async Task<AccessResult<MedVisitDetail>> AssessAsync(AccessContext caller, Guid id, MedAssessmentWrite b, string? traceId, CancellationToken ct)
    {
        if (await VisitInScopeAsync(caller, id, ct) is not { } v) return NotFound<MedVisitDetail>("visit");
        if (!MedicalRules.CanAssess(v.Status)) return AccessResult<MedVisitDetail>.Conflict("visit_closed", $"The visit is {v.Status.ToLowerInvariant()}; assessments can't be added.");
        var triage = MedicalRules.Norm(b.Triage) ?? "ROUTINE";
        if (!MedicalRules.Is(triage, MedicalRules.Triage)) return AccessResult<MedVisitDetail>.Invalid("invalid_triage", "Triage must be routine, urgent or emergency.");
        if (MedicalRules.CheckVitals(b.TemperatureC, b.PulseBpm, b.SystolicBp, b.DiastolicBp, b.SpO2, b.PainScore, b.RespiratoryRate, b.WeightKg, b.HeightCm) is { } bad)
            return AccessResult<MedVisitDetail>.Invalid("invalid_vitals", bad);
        if (b is { TemperatureC: null, PulseBpm: null, SystolicBp: null, DiastolicBp: null, SpO2: null, RespiratoryRate: null, WeightKg: null, HeightCm: null, PainScore: null } && Clean(b.Notes) is null)
            return AccessResult<MedVisitDetail>.Invalid("empty_assessment", "Record at least one vital sign or a note.");
        Db.ClinicalAssessments.Add(new ClinicalAssessment
        {
            FactoryId = v.FactoryId, VisitId = v.Id, WorkerId = v.WorkerId, TemperatureC = b.TemperatureC, PulseBpm = b.PulseBpm, SystolicBp = b.SystolicBp, DiastolicBp = b.DiastolicBp,
            RespiratoryRate = b.RespiratoryRate, SpO2 = b.SpO2, WeightKg = b.WeightKg, HeightCm = b.HeightCm, PainScore = b.PainScore, Triage = triage, Notes = Clip(Clean(b.Notes), 2000),
            RecordedByUserId = caller.UserId, RecordedByEmail = caller.Email,
        });
        var from = v.Status;
        if (v.Status == "REGISTERED") v.Status = "ASSESSED";
        v.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, v.FactoryId, "visit.assessed", "visit", v.Id, v.WorkerId, from, v.Status, $"{v.Reference} · triage {triage}", traceId);
        if (triage != "ROUTINE")
            await _m.NotifyHoldersAsync(v.FactoryId, Permissions.MedicalClinicalDecide, "medical.visit_triage", $"{triage.ToLowerInvariant()} patient waiting",
                $"Visit {v.Reference} was triaged {triage.ToLowerInvariant()} and is waiting for a doctor.", $"/app/medical/visits/{v.Id}", "medical_visit", v.Id, caller.UserId, ct);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedVisitDetail>(); }
        return AccessResult<MedVisitDetail>.Ok(await VisitDetailAsync(caller, v, ct));
    }

    public async Task<AccessResult<MedVisitDetail>> ConsultAsync(AccessContext caller, Guid id, MedConsultationWrite b, string? traceId, CancellationToken ct)
    {
        if (await VisitInScopeAsync(caller, id, ct) is not { } v) return NotFound<MedVisitDetail>("visit");
        if (!MedicalRules.CanConsult(v.Status)) return AccessResult<MedVisitDetail>.Conflict("visit_closed", $"The visit is {v.Status.ToLowerInvariant()}.");
        if (b.ExpectedVersion is { } ver && ver != v.Version) return Stale<MedVisitDetail>();
        if (v.ClinicianUserId is { } doc && doc != caller.UserId && v.Status == "IN_CONSULTATION" && v.ClinicianEmail is { } who)
        {
            // Another clinician may take over, but it is recorded.
            _m.Audit(caller, v.FactoryId, "visit.consultation_taken_over", "visit", v.Id, v.WorkerId, v.Status, v.Status, $"{v.Reference} from {who}", traceId);
        }
        var from = v.Status;
        v.Status = "IN_CONSULTATION";
        v.ClinicianUserId = caller.UserId;
        v.ClinicianEmail = caller.Email;
        v.ConsultationStartedAt ??= DateTimeOffset.UtcNow;
        if (b.ClinicalNotes is not null) v.ClinicalNotes = Clip(Clean(b.ClinicalNotes), 4000);
        if (b.Diagnosis is not null) v.Diagnosis = Clip(Clean(b.Diagnosis), 1000);
        if (b.TreatmentPlan is not null) v.TreatmentPlan = Clip(Clean(b.TreatmentPlan), 4000);
        v.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, v.FactoryId, from == "IN_CONSULTATION" ? "visit.consultation_saved" : "visit.consultation_started", "visit", v.Id, v.WorkerId, from, v.Status, v.Reference, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedVisitDetail>(); }
        return AccessResult<MedVisitDetail>.Ok(await VisitDetailAsync(caller, v, ct));
    }

    public async Task<AccessResult<MedVisitDetail>> CompleteVisitAsync(AccessContext caller, Guid id, MedVisitComplete b, string? traceId, CancellationToken ct)
    {
        if (await VisitInScopeAsync(caller, id, ct) is not { } v) return NotFound<MedVisitDetail>("visit");
        if (!MedicalRules.CanComplete(v.Status)) return AccessResult<MedVisitDetail>.Conflict("visit_closed", $"The visit is {v.Status.ToLowerInvariant()}.");
        if (b.ExpectedVersion is { } ver && ver != v.Version) return Stale<MedVisitDetail>();
        var diagnosis = Clean(b.Diagnosis) ?? v.Diagnosis;
        if (diagnosis is null) return AccessResult<MedVisitDetail>.Invalid("diagnosis_required", "Enter the diagnosis (or the clinical impression) before completing the visit.");
        var outcome = MedicalRules.Norm(b.Outcome);
        if (!MedicalRules.Is(outcome, MedicalRules.VisitOutcomes)) return AccessResult<MedVisitDetail>.Invalid("outcome_required", "Choose the outcome: returned to work, rest at the centre, sent home, referred or other.");
        if (b.FollowUpDate is { } fd && fd < Today) return AccessResult<MedVisitDetail>.Invalid("follow_up_in_past", "The follow-up date can't be in the past.");
        var from = v.Status;
        v.Diagnosis = Clip(diagnosis, 1000);
        if (b.TreatmentPlan is not null) v.TreatmentPlan = Clip(Clean(b.TreatmentPlan), 4000);
        if (b.ClinicalNotes is not null) v.ClinicalNotes = Clip(Clean(b.ClinicalNotes), 4000);
        v.Outcome = outcome;
        v.Status = "COMPLETED";
        v.ClinicianUserId = caller.UserId;
        v.ClinicianEmail = caller.Email;
        v.ConsultationStartedAt ??= DateTimeOffset.UtcNow;
        v.CompletedAt = DateTimeOffset.UtcNow;
        v.UpdatedAt = v.CompletedAt.Value;
        _m.Audit(caller, v.FactoryId, "visit.completed", "visit", v.Id, v.WorkerId, from, v.Status, $"{v.Reference} · {outcome}", traceId);

        if (b.FollowUpDate is { } due)
        {
            var fu = new MedicalFollowUp
            {
                FactoryId = v.FactoryId, WorkerId = v.WorkerId, SourceType = "VISIT", SourceId = v.Id, DueDate = due,
                Reason = Clip(Clean(b.FollowUpReason) ?? $"Review after visit {v.Reference}", 500)!, CreatedByEmail = caller.Email,
            };
            Db.MedicalFollowUps.Add(fu);
            _m.Audit(caller, v.FactoryId, "follow_up.created", "follow_up", fu.Id, v.WorkerId, null, fu.Status, $"after {v.Reference}, due {due:yyyy-MM-dd}", traceId);
        }
        // The appointment and the follow-up this visit answered are done.
        if (v.AppointmentId is { } aid && await Db.MedicalAppointments.FirstOrDefaultAsync(a => a.Id == aid, ct) is { } appt && appt.Status is "CHECKED_IN" or "SCHEDULED")
        {
            _m.Audit(caller, v.FactoryId, "appointment.completed", "appointment", appt.Id, appt.WorkerId, appt.Status, "COMPLETED", v.Reference, traceId);
            appt.Status = "COMPLETED"; appt.UpdatedAt = DateTimeOffset.UtcNow;
        }
        if (v.FollowUpId is { } fid && await Db.MedicalFollowUps.FirstOrDefaultAsync(f => f.Id == fid, ct) is { } done && done.Status is "PENDING" or "SCHEDULED")
        {
            _m.Audit(caller, v.FactoryId, "follow_up.done", "follow_up", done.Id, done.WorkerId, done.Status, "DONE", v.Reference, traceId);
            done.Status = "DONE"; done.CompletedVisitId = v.Id; done.CompletedAt = DateTimeOffset.UtcNow; done.UpdatedAt = done.CompletedAt.Value;
        }
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedVisitDetail>(); }
        return AccessResult<MedVisitDetail>.Ok(await VisitDetailAsync(caller, v, ct));
    }

    public async Task<AccessResult<MedVisitDetail>> CancelVisitAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct)
    {
        if (await VisitInScopeAsync(caller, id, ct) is not { } v) return NotFound<MedVisitDetail>("visit");
        if (!MedicalRules.CanCancelVisit(v.Status))
            return AccessResult<MedVisitDetail>.Conflict("cannot_cancel", v.Status == "IN_CONSULTATION" ? "The consultation has started: the doctor completes the visit instead." : $"The visit is already {v.Status.ToLowerInvariant()}.");
        if (Clean(reason) is not { } why) return AccessResult<MedVisitDetail>.Invalid("reason_required", "Give the reason for cancelling (e.g. registered by mistake, worker left).");
        var from = v.Status;
        v.Status = "CANCELLED"; v.CancelReason = Clip(why, 500); v.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, v.FactoryId, "visit.cancelled", "visit", v.Id, v.WorkerId, from, v.Status, v.Reference, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedVisitDetail>.Ok(await VisitDetailAsync(caller, v, ct));
    }

    // ── Prescriptions ──────────────────────────────────────────────────────

    internal async Task<List<MedPrescriptionListItem>> PrescriptionItemsAsync(IQueryable<Prescription> q, CancellationToken ct)
    {
        var rows = await q.Select(x => new
        {
            x.Id, x.Reference, x.FactoryId, x.WorkerId, x.Status, Items = x.Items.Count, x.VisitId,
            VisitRef = Db.MedicalVisits.Where(v => v.Id == x.VisitId).Select(v => v.Reference).FirstOrDefault(),
            x.CreatedByEmail, x.PrescriberEmail, x.CreatedAt, x.FinalizedAt,
        }).ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        return rows.Select(r => new MedPrescriptionListItem(r.Id, r.Reference, r.FactoryId, map[r.WorkerId], r.Status, r.Items, r.VisitId, r.VisitRef,
            r.CreatedByEmail, r.PrescriberEmail, r.CreatedAt, r.FinalizedAt)).ToList();
    }

    public async Task<AccessResult<MedPage<MedPrescriptionListItem>>> PrescriptionsAsync(AccessContext caller, Guid? factoryId, string? status, Guid? workerId, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedPrescriptionListItem>>();
        var (p, size) = Paging(page, pageSize);
        var q = InScope(Db.Prescriptions.AsNoTracking(), caller, factoryId);
        if (MedicalRules.Norm(status) is { } st) q = st == "TO_DISPENSE" ? q.Where(x => x.Status == "FINALIZED" || x.Status == "PARTIALLY_DISPENSED") : q.Where(x => x.Status == st);
        if (workerId is { } w) q = q.Where(x => x.WorkerId == w);
        // Dispensers without clinical access never see drafts (they are not orders yet).
        if (!caller.Has(Permissions.MedicalRecordsView)) q = q.Where(x => x.Status != "DRAFT");
        var days = HistoryWindow.Of(from, to);
        if (days.From is { } since) q = q.Where(x => x.CreatedAt >= since);
        if (days.Before is { } before) q = q.Where(x => x.CreatedAt < before);
        var total = await q.CountAsync(ct);
        var items = await PrescriptionItemsAsync(q.OrderByDescending(x => x.CreatedAt).Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedPrescriptionListItem>>.Ok(new MedPage<MedPrescriptionListItem>(items, p, size, total));
    }

    internal async Task<MedPrescriptionDetail> PrescriptionDetailAsync(AccessContext caller, Prescription x, CancellationToken ct)
    {
        var items = x.Items.Count > 0 ? x.Items : await Db.PrescriptionItems.AsNoTracking().Where(i => i.PrescriptionId == x.Id).ToListAsync(ct);
        var medIds = items.Where(i => i.MedicineId is not null).Select(i => i.MedicineId!.Value).Distinct().ToList();
        var today = Today;
        var meds = await Db.Medicines.AsNoTracking().Where(m => medIds.Contains(m.Id)).Select(m => new { m.Id, m.Unit }).ToDictionaryAsync(m => m.Id, ct);
        var stock = await Db.MedicineBatches.AsNoTracking().Where(b => medIds.Contains(b.MedicineId) && b.ExpiryDate >= today)
            .GroupBy(b => b.MedicineId).Select(g => new { g.Key, Qty = g.Sum(b => b.QuantityOnHand) }).ToDictionaryAsync(g => g.Key, g => g.Qty, ct);
        var disp = await MedicalQueries.DispensationsAsync(_m, Db.MedicineDispensations.AsNoTracking().Where(d => d.PrescriptionId == x.Id).OrderBy(d => d.DispensedAt), false, ct);
        var visitRef = x.VisitId is { } vid ? await Db.MedicalVisits.AsNoTracking().Where(v => v.Id == vid).Select(v => v.Reference).FirstOrDefaultAsync(ct) : null;
        var allergies = caller.Has(Permissions.MedicalRecordsView) || caller.Has(Permissions.MedicalPharmacyDispense)
            ? await Db.MedicalProfiles.AsNoTracking().Where(m => m.WorkerId == x.WorkerId).Select(m => m.Allergies).FirstOrDefaultAsync(ct) : null;
        var can = new MedPrescriptionCapabilities(
            x.Status == "DRAFT" && (caller.Has(Permissions.MedicalRecordsManage) || caller.Has(Permissions.MedicalPrescribe)),
            x.Status == "DRAFT" && caller.Has(Permissions.MedicalPrescribe),
            x.Status is "DRAFT" or "FINALIZED" && caller.Has(Permissions.MedicalPrescribe),
            MedicalRules.CanDispense(x.Status) && caller.Has(Permissions.MedicalPharmacyDispense));
        return new MedPrescriptionDetail(x.Id, x.Reference, x.FactoryId, await _m.WorkerDtoAsync(x.WorkerId, ct), x.Status, x.Notes, x.VisitId, visitRef,
            x.CreatedByEmail, x.PrescriberEmail, x.CreatedAt, x.FinalizedAt, x.CancelledAt, x.CancelReason, allergies,
            items.OrderBy(i => i.Position).Select(i => new MedPrescriptionItemDto(i.Id, i.Position, i.MedicineId, i.MedicineName,
                i.MedicineId is { } mid && meds.TryGetValue(mid, out var m) ? m.Unit : null, i.Dose, i.Frequency, i.DurationDays, i.Quantity, i.Instructions, i.DispensedQuantity,
                i.MedicineId is { } sid ? stock.GetValueOrDefault(sid) : null)).ToList(),
            disp, x.Version, can);
    }

    private async Task<Prescription?> PrescriptionInScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var x = await Db.Prescriptions.Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (x is null || !caller.CanAccessFactory(x.FactoryId)) return null;
        if (x.Status == "DRAFT" && !caller.Has(Permissions.MedicalRecordsView)) return null;
        return x;
    }

    public async Task<AccessResult<MedPrescriptionDetail>> PrescriptionAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await PrescriptionInScopeAsync(caller, id, ct) is not { } x) return NotFound<MedPrescriptionDetail>("prescription");
        var d = await PrescriptionDetailAsync(caller, x, ct);
        await _m.AuditReadAsync(caller, x.FactoryId, "prescription.viewed", "prescription", x.Id, x.WorkerId, x.Reference, traceId, ct);
        return AccessResult<MedPrescriptionDetail>.Ok(d);
    }

    private async Task<(List<PrescriptionItem>? Items, string? Error)> BuildItemsAsync(Guid factoryId, IReadOnlyList<MedPrescriptionItemWrite>? writes, CancellationToken ct)
    {
        if (writes is null || writes.Count == 0) return (null, "Add at least one medicine.");
        if (writes.Count > 30) return (null, "A prescription holds at most 30 medicines.");
        var ids = writes.Where(w => w.MedicineId is not null).Select(w => w.MedicineId!.Value).Distinct().ToList();
        var meds = await Db.Medicines.AsNoTracking().Where(m => ids.Contains(m.Id) && m.FactoryId == factoryId).ToDictionaryAsync(m => m.Id, ct);
        var list = new List<PrescriptionItem>();
        for (var i = 0; i < writes.Count; i++)
        {
            var w = writes[i];
            var n = i + 1;
            Medicine? med = null;
            if (w.MedicineId is { } mid && !meds.TryGetValue(mid, out med)) return (null, $"Line {n}: that medicine is not in this factory's catalogue.");
            var name = med is not null ? $"{med.GenericName}{(med.Strength is null ? "" : " " + med.Strength)}{(med.BrandName is null ? "" : $" ({med.BrandName})")}" : Clean(w.MedicineName);
            if (name is null) return (null, $"Line {n}: choose a medicine or write its name.");
            if (Clean(w.Dose) is not { } dose) return (null, $"Line {n}: the dose is required (e.g. 500 mg, 1 tablet, 10 ml).");
            if (Clean(w.Frequency) is not { } freq) return (null, $"Line {n}: the frequency is required (e.g. 1+0+1, twice daily).");
            if (w.DurationDays is not { } days || days < 1 || days > 365) return (null, $"Line {n}: duration must be 1–365 days.");
            if (w.Quantity is not { } qty || qty <= 0 || qty > 10000) return (null, $"Line {n}: the quantity to dispense must be more than 0.");
            list.Add(new PrescriptionItem
            {
                Position = n, MedicineId = med?.Id, MedicineName = Clip(name, 200)!, Dose = Clip(dose, 60)!, Frequency = Clip(freq, 60)!, DurationDays = days,
                Quantity = qty, Instructions = Clip(Clean(w.Instructions), 500),
            });
        }
        return (list, null);
    }

    public async Task<AccessResult<MedPrescriptionDetail>> CreatePrescriptionAsync(AccessContext caller, MedPrescriptionWrite b, string? traceId, CancellationToken ct)
    {
        Guid workerId; Guid? visitId = null; Guid factoryId;
        if (b.VisitId is { } vid)
        {
            if (await VisitInScopeAsync(caller, vid, ct) is not { } v) return AccessResult<MedPrescriptionDetail>.Invalid("visit_not_found", "No such visit in your factory.");
            if (v.Status == "CANCELLED") return AccessResult<MedPrescriptionDetail>.Conflict("visit_cancelled", "The visit was cancelled.");
            workerId = v.WorkerId; visitId = v.Id; factoryId = v.FactoryId;
        }
        else
        {
            if (await _m.WorkerAsync(caller, b.WorkerId, ct) is not { } w) return AccessResult<MedPrescriptionDetail>.Invalid("worker_required", "Choose the worker or open the prescription from a visit.");
            workerId = w.Id; factoryId = w.FactoryId;
        }
        var (items, err) = await BuildItemsAsync(factoryId, b.Items, ct);
        if (items is null) return AccessResult<MedPrescriptionDetail>.Invalid("invalid_items", err!);
        var x = new Prescription
        {
            Reference = await _m.NextReferenceAsync("RX", ct), FactoryId = factoryId, WorkerId = workerId, VisitId = visitId, Notes = Clip(Clean(b.Notes), 2000),
            CreatedByUserId = caller.UserId, CreatedByEmail = caller.Email, Items = items,
        };
        Db.Prescriptions.Add(x);
        _m.Audit(caller, factoryId, "prescription.drafted", "prescription", x.Id, workerId, null, x.Status, $"{x.Reference} · {items.Count} medicine(s)", traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedPrescriptionDetail>.Created(await PrescriptionDetailAsync(caller, x, ct));
    }

    public async Task<AccessResult<MedPrescriptionDetail>> UpdatePrescriptionAsync(AccessContext caller, Guid id, MedPrescriptionWrite b, string? traceId, CancellationToken ct)
    {
        if (await PrescriptionInScopeAsync(caller, id, ct) is not { } x) return NotFound<MedPrescriptionDetail>("prescription");
        if (x.Status != "DRAFT") return AccessResult<MedPrescriptionDetail>.Conflict("not_draft", "Only a draft can be edited. A finalised prescription is cancelled and written again.");
        if (b.ExpectedVersion is { } v && v != x.Version) return Stale<MedPrescriptionDetail>();
        var (items, err) = await BuildItemsAsync(x.FactoryId, b.Items, ct);
        if (items is null) return AccessResult<MedPrescriptionDetail>.Invalid("invalid_items", err!);
        Db.PrescriptionItems.RemoveRange(x.Items);
        x.Items.Clear();
        foreach (var i in items) { i.PrescriptionId = x.Id; x.Items.Add(i); }
        x.Notes = Clip(Clean(b.Notes), 2000);
        x.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, x.FactoryId, "prescription.edited", "prescription", x.Id, x.WorkerId, x.Status, x.Status, $"{x.Reference} · {items.Count} medicine(s)", traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedPrescriptionDetail>(); }
        return AccessResult<MedPrescriptionDetail>.Ok(await PrescriptionDetailAsync(caller, x, ct));
    }

    public async Task<AccessResult<MedPrescriptionDetail>> FinalizePrescriptionAsync(AccessContext caller, Guid id, MedPrescriptionFinalize b, string? traceId, CancellationToken ct)
    {
        if (await PrescriptionInScopeAsync(caller, id, ct) is not { } x) return NotFound<MedPrescriptionDetail>("prescription");
        if (x.Status != "DRAFT") return AccessResult<MedPrescriptionDetail>.Conflict("not_draft", $"The prescription is already {x.Status.ToLowerInvariant().Replace('_', ' ')}.");
        if (b.ExpectedVersion is { } v && v != x.Version) return Stale<MedPrescriptionDetail>();
        if (x.Items.Count == 0) return AccessResult<MedPrescriptionDetail>.Invalid("no_items", "Add at least one medicine.");
        var allergies = await Db.MedicalProfiles.AsNoTracking().Where(m => m.WorkerId == x.WorkerId).Select(m => m.Allergies).FirstOrDefaultAsync(ct);
        var hits = MedicalRules.AllergyMatches(allergies, x.Items.Select(i => i.MedicineName));
        if (hits.Count > 0 && b.AcknowledgeAllergyWarning != true)
            return AccessResult<MedPrescriptionDetail>.Conflict("allergy_warning",
                $"The worker's recorded allergies mention: {string.Join(", ", hits)}. Check with the worker; to prescribe anyway, confirm the allergy warning.");
        x.Status = "FINALIZED";
        x.PrescriberUserId = caller.UserId;
        x.PrescriberEmail = caller.Email;
        x.FinalizedAt = DateTimeOffset.UtcNow;
        x.UpdatedAt = x.FinalizedAt.Value;
        _m.Audit(caller, x.FactoryId, "prescription.finalized", "prescription", x.Id, x.WorkerId, "DRAFT", x.Status,
            hits.Count > 0 ? $"{x.Reference} · allergy warning acknowledged" : x.Reference, traceId);
        if (x.Items.Any(i => i.MedicineId is not null))
            await _m.NotifyHoldersAsync(x.FactoryId, Permissions.MedicalPharmacyDispense, "medical.prescription_ready", "Prescription to dispense",
                $"{x.Reference} is ready to dispense.", "/app/medical/pharmacy?tab=queue", "medical_prescription", x.Id, caller.UserId, ct);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedPrescriptionDetail>(); }
        return AccessResult<MedPrescriptionDetail>.Ok(await PrescriptionDetailAsync(caller, x, ct));
    }

    public async Task<AccessResult<MedPrescriptionDetail>> CancelPrescriptionAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct)
    {
        if (await PrescriptionInScopeAsync(caller, id, ct) is not { } x) return NotFound<MedPrescriptionDetail>("prescription");
        if (x.Status is not ("DRAFT" or "FINALIZED"))
            return AccessResult<MedPrescriptionDetail>.Conflict("cannot_cancel", x.Status == "CANCELLED" ? "Already cancelled." : "Medicine has already been dispensed against it; it can't be cancelled.");
        if (Clean(reason) is not { } why) return AccessResult<MedPrescriptionDetail>.Invalid("reason_required", "Give the reason for cancelling.");
        var from = x.Status;
        x.Status = "CANCELLED"; x.CancelledAt = DateTimeOffset.UtcNow; x.CancelReason = Clip(why, 500); x.UpdatedAt = x.CancelledAt.Value;
        _m.Audit(caller, x.FactoryId, "prescription.cancelled", "prescription", x.Id, x.WorkerId, from, x.Status, x.Reference, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedPrescriptionDetail>.Ok(await PrescriptionDetailAsync(caller, x, ct));
    }

    // ── Appointments ───────────────────────────────────────────────────────

    internal async Task<List<MedAppointmentDto>> AppointmentItemsAsync(IQueryable<MedicalAppointment> q, CancellationToken ct, bool withReason = true)
    {
        var rows = await q.ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        return rows.Select(a => new MedAppointmentDto(a.Id, a.FactoryId, map[a.WorkerId], a.Kind, withReason ? a.Reason : null, a.Status, a.PreferredDate, a.ScheduledAt, a.DurationMinutes,
            a.ClinicianEmail, a.RequestedBySelf, a.RequestedByEmail, a.RescheduleCount, a.CancelReason, a.VisitId, a.FollowUpId, a.CreatedAt, a.Version)).ToList();
    }

    public async Task<AccessResult<MedPage<MedAppointmentDto>>> AppointmentsAsync(AccessContext caller, MedAppointmentQuery query, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, query.FactoryId)) return NoFactory<MedPage<MedAppointmentDto>>();
        var (p, size) = Paging(query.Page, query.PageSize);
        var q = InScope(Db.MedicalAppointments.AsNoTracking(), caller, query.FactoryId);
        if (MedicalRules.Norm(query.Status) is { } st) q = st == "OPEN" ? q.Where(a => a.Status == "REQUESTED" || a.Status == "SCHEDULED" || a.Status == "CHECKED_IN") : q.Where(a => a.Status == st);
        if (query.WorkerId is { } w) q = q.Where(a => a.WorkerId == w);
        if (query.From is { } from)
        {
            var t = DayStart(from);
            q = q.Where(a => a.ScheduledAt >= t || (a.ScheduledAt == null && (a.PreferredDate == null || a.PreferredDate >= from)));
        }
        if (query.To is { } to)
        {
            var t = DayStart(to.AddDays(1));
            q = q.Where(a => a.ScheduledAt < t || (a.ScheduledAt == null && (a.PreferredDate == null || a.PreferredDate <= to)));
        }
        var total = await q.CountAsync(ct);
        var items = await AppointmentItemsAsync(q.OrderBy(a => a.ScheduledAt == null ? 0 : 1).ThenBy(a => a.ScheduledAt).ThenBy(a => a.CreatedAt).Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedAppointmentDto>>.Ok(new MedPage<MedAppointmentDto>(items, p, size, total));
    }

    private async Task<(Guid? Id, string? Email, string? Error)> ClinicianAsync(Guid factoryId, Guid? userId, CancellationToken ct)
    {
        if (userId is not { } u) return (null, null, null);
        var holders = await _m.HoldersAsync(factoryId, Permissions.MedicalClinicalDecide, ct);
        if (!holders.Contains(u)) return (null, null, "That person is not a doctor or medical officer of this factory.");
        var email = await Db.Users.AsNoTracking().Where(x => x.Id == u).Select(x => x.Email).FirstAsync(ct);
        return (u, email, null);
    }

    private async Task<string?> ClashAsync(Guid factoryId, Guid? clinician, Guid workerId, DateTimeOffset at, int minutes, Guid? except, CancellationToken ct)
    {
        var from = at.AddHours(-4); var to = at.AddHours(4);
        var near = await Db.MedicalAppointments.AsNoTracking()
            .Where(a => a.FactoryId == factoryId && a.Id != except && (a.Status == "SCHEDULED" || a.Status == "CHECKED_IN") && a.ScheduledAt >= from && a.ScheduledAt <= to
                        && (a.WorkerId == workerId || (clinician != null && a.ClinicianUserId == clinician)))
            .Select(a => new { a.ScheduledAt, a.DurationMinutes, a.WorkerId }).ToListAsync(ct);
        var hit = near.FirstOrDefault(a => MedicalRules.Overlaps(at, minutes, a.ScheduledAt!.Value, a.DurationMinutes));
        if (hit is null) return null;
        return hit.WorkerId == workerId ? "The worker already has an appointment at that time." : "The doctor already has an appointment at that time.";
    }

    public async Task<AccessResult<MedAppointmentDto>> CreateAppointmentAsync(AccessContext caller, MedAppointmentCreate b, string? traceId, CancellationToken ct)
    {
        if (await _m.WorkerAsync(caller, b.WorkerId, ct) is not { } w) return AccessResult<MedAppointmentDto>.Invalid("worker_required", "Choose the worker.");
        var kind = MedicalRules.Norm(b.Kind) ?? "CONSULTATION";
        if (!MedicalRules.Is(kind, MedicalRules.AppointmentKinds)) return AccessResult<MedAppointmentDto>.Invalid("invalid_kind", "Kind must be consultation, follow-up, checkup or assistance.");
        if (Clean(b.Reason) is not { } reason) return AccessResult<MedAppointmentDto>.Invalid("reason_required", "Write a short reason for the appointment.");
        var settings = await _m.SettingsOrDefaultAsync(w.FactoryId, ct);
        var minutes = b.DurationMinutes ?? settings.AppointmentMinutes;
        if (minutes is < 5 or > 240) return AccessResult<MedAppointmentDto>.Invalid("invalid_duration", "Duration must be 5–240 minutes.");
        if (b.ScheduledAt is { } at && at < DateTimeOffset.UtcNow.AddMinutes(-5)) return AccessResult<MedAppointmentDto>.Invalid("in_past", "The appointment time is in the past.");
        if (b.PreferredDate is { } pd && pd < Today) return AccessResult<MedAppointmentDto>.Invalid("in_past", "The preferred date is in the past.");
        var (cid, cemail, cerr) = await ClinicianAsync(w.FactoryId, b.ClinicianUserId, ct);
        if (cerr is not null) return AccessResult<MedAppointmentDto>.Invalid("invalid_clinician", cerr);
        if (b.ScheduledAt is { } at2 && await ClashAsync(w.FactoryId, cid, w.Id, at2, minutes, null, ct) is { } clash) return AccessResult<MedAppointmentDto>.Conflict("time_clash", clash);
        MedicalFollowUp? fu = null;
        if (b.FollowUpId is { } fid)
        {
            fu = await Db.MedicalFollowUps.FirstOrDefaultAsync(f => f.Id == fid && f.WorkerId == w.Id, ct);
            if (fu is null) return AccessResult<MedAppointmentDto>.Invalid("follow_up_mismatch", "That follow-up belongs to another worker.");
            if (fu.Status is not ("PENDING" or "SCHEDULED")) return AccessResult<MedAppointmentDto>.Conflict("follow_up_closed", "That follow-up is already closed.");
        }
        var a = new MedicalAppointment
        {
            FactoryId = w.FactoryId, WorkerId = w.Id, Kind = fu is not null ? "FOLLOW_UP" : kind, Reason = Clip(reason, 500)!, PreferredDate = b.PreferredDate, ScheduledAt = b.ScheduledAt,
            DurationMinutes = minutes, ClinicianUserId = cid, ClinicianEmail = cemail, RequestedByUserId = caller.UserId, RequestedByEmail = caller.Email,
            Status = b.ScheduledAt is null ? "REQUESTED" : "SCHEDULED", FollowUpId = fu?.Id,
        };
        Db.MedicalAppointments.Add(a);
        if (fu is not null) { fu.Status = "SCHEDULED"; fu.AppointmentId = a.Id; fu.UpdatedAt = DateTimeOffset.UtcNow; }
        _m.Audit(caller, w.FactoryId, "appointment.created", "appointment", a.Id, w.Id, null, a.Status, $"{a.Kind}{(a.ScheduledAt is { } s ? $" at {s:yyyy-MM-dd HH:mm}" : "")}", traceId);
        if (a.Status == "SCHEDULED") await NotifyWorkerAsync(w, a, "Medical appointment booked", ct);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedAppointmentDto>.Created((await AppointmentItemsAsync(Db.MedicalAppointments.AsNoTracking().Where(x => x.Id == a.Id), ct))[0]);
    }

    private async Task NotifyWorkerAsync(WorkerProfile w, MedicalAppointment a, string title, CancellationToken ct)
    {
        if (w.UserId is not { } uid) return;
        var when = a.ScheduledAt is { } s ? TimeZoneInfo.ConvertTime(s, Zone).ToString("dd MMM yyyy, HH:mm") : "a time to be confirmed";
        _m.Notify(uid, w.FactoryId, "medical.appointment", title, $"Medical centre: {when}. / মেডিকেল সেন্টার: {when}", "/app/me/health", "medical_appointment", a.Id);
        await Task.CompletedTask;
    }

    private async Task<MedicalAppointment?> AppointmentInScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var a = await Db.MedicalAppointments.FirstOrDefaultAsync(x => x.Id == id, ct);
        return a is not null && caller.CanAccessFactory(a.FactoryId) ? a : null;
    }

    private async Task<MedAppointmentDto> AppointmentDtoAsync(Guid id, CancellationToken ct) =>
        (await AppointmentItemsAsync(Db.MedicalAppointments.AsNoTracking().Where(x => x.Id == id), ct))[0];

    public async Task<AccessResult<MedAppointmentDto>> ScheduleAppointmentAsync(AccessContext caller, Guid id, MedAppointmentSchedule b, string? traceId, CancellationToken ct)
    {
        if (await AppointmentInScopeAsync(caller, id, ct) is not { } a) return NotFound<MedAppointmentDto>("appointment");
        if (!MedicalRules.CanSchedule(a.Status)) return AccessResult<MedAppointmentDto>.Conflict("cannot_schedule", $"The appointment is {a.Status.ToLowerInvariant().Replace('_', ' ')}.");
        if (b.ExpectedVersion is { } v && v != a.Version) return Stale<MedAppointmentDto>();
        if (b.ScheduledAt is not { } at) return AccessResult<MedAppointmentDto>.Invalid("time_required", "Choose the date and time.");
        if (at < DateTimeOffset.UtcNow.AddMinutes(-5)) return AccessResult<MedAppointmentDto>.Invalid("in_past", "The appointment time is in the past.");
        var minutes = b.DurationMinutes ?? a.DurationMinutes;
        if (minutes is < 5 or > 240) return AccessResult<MedAppointmentDto>.Invalid("invalid_duration", "Duration must be 5–240 minutes.");
        var (cid, cemail, cerr) = await ClinicianAsync(a.FactoryId, b.ClinicianUserId ?? a.ClinicianUserId, ct);
        if (cerr is not null) return AccessResult<MedAppointmentDto>.Invalid("invalid_clinician", cerr);
        if (await ClashAsync(a.FactoryId, cid, a.WorkerId, at, minutes, a.Id, ct) is { } clash) return AccessResult<MedAppointmentDto>.Conflict("time_clash", clash);
        var from = a.Status;
        var rescheduling = a.Status == "SCHEDULED";
        if (rescheduling) a.RescheduleCount++;
        a.ScheduledAt = at; a.DurationMinutes = minutes; a.ClinicianUserId = cid; a.ClinicianEmail = cemail; a.Status = "SCHEDULED"; a.ReminderSentAt = null; a.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, a.FactoryId, rescheduling ? "appointment.rescheduled" : "appointment.scheduled", "appointment", a.Id, a.WorkerId, from, a.Status, $"{at:yyyy-MM-dd HH:mm}", traceId);
        if (await Db.Workers.AsNoTracking().FirstOrDefaultAsync(w => w.Id == a.WorkerId, ct) is { } worker)
            await NotifyWorkerAsync(worker, a, rescheduling ? "Medical appointment moved" : "Medical appointment confirmed", ct);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedAppointmentDto>(); }
        return AccessResult<MedAppointmentDto>.Ok(await AppointmentDtoAsync(a.Id, ct));
    }

    public async Task<AccessResult<MedAppointmentDto>> CancelAppointmentAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct)
    {
        if (await AppointmentInScopeAsync(caller, id, ct) is not { } a) return NotFound<MedAppointmentDto>("appointment");
        if (!MedicalRules.CanCancelAppointment(a.Status)) return AccessResult<MedAppointmentDto>.Conflict("cannot_cancel", $"The appointment is {a.Status.ToLowerInvariant().Replace('_', ' ')}.");
        if (Clean(reason) is not { } why) return AccessResult<MedAppointmentDto>.Invalid("reason_required", "Give the reason for cancelling.");
        var from = a.Status;
        a.Status = "CANCELLED"; a.CancelReason = Clip(why, 500); a.UpdatedAt = DateTimeOffset.UtcNow;
        await ReleaseFollowUpAsync(a, ct);
        _m.Audit(caller, a.FactoryId, "appointment.cancelled", "appointment", a.Id, a.WorkerId, from, a.Status, null, traceId);
        if (await Db.Workers.AsNoTracking().FirstOrDefaultAsync(w => w.Id == a.WorkerId, ct) is { UserId: { } uid } worker)
            _m.Notify(uid, worker.FactoryId, "medical.appointment", "Medical appointment cancelled", $"Reason: {a.CancelReason}", "/app/me/health", "medical_appointment", a.Id);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedAppointmentDto>.Ok(await AppointmentDtoAsync(a.Id, ct));
    }

    private async Task ReleaseFollowUpAsync(MedicalAppointment a, CancellationToken ct)
    {
        if (a.FollowUpId is { } fid && await Db.MedicalFollowUps.FirstOrDefaultAsync(f => f.Id == fid, ct) is { Status: "SCHEDULED" } fu)
        {
            fu.Status = "PENDING"; fu.AppointmentId = null; fu.UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    public async Task<AccessResult<MedAppointmentDto>> NoShowAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await AppointmentInScopeAsync(caller, id, ct) is not { } a) return NotFound<MedAppointmentDto>("appointment");
        if (a.Status != "SCHEDULED") return AccessResult<MedAppointmentDto>.Conflict("not_scheduled", "Only a scheduled appointment can be marked as missed.");
        if (a.ScheduledAt > DateTimeOffset.UtcNow) return AccessResult<MedAppointmentDto>.Conflict("not_yet", "The appointment time hasn't come yet.");
        a.Status = "NO_SHOW"; a.UpdatedAt = DateTimeOffset.UtcNow;
        await ReleaseFollowUpAsync(a, ct);
        _m.Audit(caller, a.FactoryId, "appointment.no_show", "appointment", a.Id, a.WorkerId, "SCHEDULED", a.Status, null, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedAppointmentDto>.Ok(await AppointmentDtoAsync(a.Id, ct));
    }

    public async Task<AccessResult<MedCheckInResult>> CheckInAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await AppointmentInScopeAsync(caller, id, ct) is not { } a) return NotFound<MedCheckInResult>("appointment");
        if (!MedicalRules.CanCheckIn(a.Status)) return AccessResult<MedCheckInResult>.Conflict("cannot_check_in", $"The appointment is {a.Status.ToLowerInvariant().Replace('_', ' ')}.");
        var w = await Db.Workers.AsNoTracking().FirstAsync(x => x.Id == a.WorkerId, ct);
        var type = a.Kind switch { "FOLLOW_UP" => "FOLLOW_UP", "CHECKUP" => "CHECKUP", _ => "APPOINTMENT" };
        var (v, err) = await NewVisitAsync(caller, w, type, a.Reason, a.Id, null, a.FollowUpId, traceId, ct);
        if (v is null) return err!.StartsWith("Registering", StringComparison.Ordinal) ? Denied<MedCheckInResult>(err) : AccessResult<MedCheckInResult>.Conflict("open_visit", err);
        var from = a.Status;
        a.Status = "CHECKED_IN"; a.VisitId = v.Id; a.ScheduledAt ??= DateTimeOffset.UtcNow; a.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, a.FactoryId, "appointment.checked_in", "appointment", a.Id, a.WorkerId, from, a.Status, v.Reference, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedCheckInResult>(); }
        return AccessResult<MedCheckInResult>.Ok(new MedCheckInResult(await AppointmentDtoAsync(a.Id, ct), v.Id, v.Reference));
    }

    // ── Follow-ups ─────────────────────────────────────────────────────────

    internal async Task<List<MedFollowUpDto>> FollowUpItemsAsync(IQueryable<MedicalFollowUp> q, CancellationToken ct)
    {
        var rows = await q.ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        var srcIds = rows.Where(r => r.SourceId is not null).Select(r => r.SourceId!.Value).Distinct().ToList();
        var refs = new Dictionary<Guid, string>();
        if (srcIds.Count > 0)
        {
            // The source's reference from whichever table holds it, in one query (UNION ALL; ids are unique across them).
            var names = await Db.MedicalVisits.AsNoTracking().Where(v => srcIds.Contains(v.Id)).Select(v => new { v.Id, Name = v.Reference })
                .Concat(Db.EmergencyIncidents.AsNoTracking().Where(v => srcIds.Contains(v.Id)).Select(v => new { v.Id, Name = v.Reference }))
                .Concat(Db.HospitalReferrals.AsNoTracking().Where(v => srcIds.Contains(v.Id)).Select(v => new { v.Id, Name = v.Reference }))
                .Concat(Db.OccupationalIncidents.AsNoTracking().Where(v => srcIds.Contains(v.Id)).Select(v => new { v.Id, Name = v.Reference }))
                .Concat(Db.CheckupRecords.AsNoTracking().Where(v => srcIds.Contains(v.Id)).Join(Db.CheckupCampaigns, r => r.CampaignId, c => c.Id, (r, c) => new { r.Id, Name = c.Title }))
                .ToListAsync(ct);
            foreach (var x in names) refs[x.Id] = x.Name;
        }
        var today = Today;
        return rows.Select(f => new MedFollowUpDto(f.Id, f.FactoryId, map[f.WorkerId], f.SourceType, f.SourceId, f.SourceId is { } s ? refs.GetValueOrDefault(s) : null, f.DueDate, f.Reason,
            f.Status, f.AppointmentId, f.CompletedVisitId, f.Note, f.Status is "PENDING" or "SCHEDULED" && f.DueDate < today, f.CreatedByEmail, f.CreatedAt, f.Version)).ToList();
    }

    public async Task<AccessResult<MedPage<MedFollowUpDto>>> FollowUpsAsync(AccessContext caller, MedFollowUpQuery query, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, query.FactoryId)) return NoFactory<MedPage<MedFollowUpDto>>();
        var (p, size) = Paging(query.Page, query.PageSize);
        var q = InScope(Db.MedicalFollowUps.AsNoTracking(), caller, query.FactoryId);
        if (MedicalRules.Norm(query.Status) is { } st) q = st == "OPEN" ? q.Where(f => f.Status == "PENDING" || f.Status == "SCHEDULED") : q.Where(f => f.Status == st);
        if (query.DueOnly) { var limit = Today.AddDays(3); q = q.Where(f => (f.Status == "PENDING" || f.Status == "SCHEDULED") && f.DueDate <= limit); }
        if (query.WorkerId is { } w) q = q.Where(f => f.WorkerId == w);
        if (query.From is { } first) q = q.Where(f => f.DueDate >= first);
        if (query.To is { } last) q = q.Where(f => f.DueDate <= last);
        var total = await q.CountAsync(ct);
        var items = await FollowUpItemsAsync(q.OrderBy(f => f.DueDate).Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedFollowUpDto>>.Ok(new MedPage<MedFollowUpDto>(items, p, size, total));
    }

    public async Task<AccessResult<MedFollowUpDto>> CreateFollowUpAsync(AccessContext caller, MedFollowUpCreate b, string? traceId, CancellationToken ct)
    {
        if (await _m.WorkerAsync(caller, b.WorkerId, ct) is not { } w) return AccessResult<MedFollowUpDto>.Invalid("worker_required", "Choose the worker.");
        if (b.DueDate is not { } due) return AccessResult<MedFollowUpDto>.Invalid("due_required", "Choose the due date.");
        if (due < Today) return AccessResult<MedFollowUpDto>.Invalid("in_past", "The due date can't be in the past.");
        if (Clean(b.Reason) is not { } reason) return AccessResult<MedFollowUpDto>.Invalid("reason_required", "Write what should be checked.");
        var source = MedicalRules.Norm(b.SourceType) ?? "OTHER";
        if (!MedicalRules.Is(source, MedicalRules.FollowUpSources)) return AccessResult<MedFollowUpDto>.Invalid("invalid_source", "Unknown source.");
        var f = new MedicalFollowUp { FactoryId = w.FactoryId, WorkerId = w.Id, DueDate = due, Reason = Clip(reason, 500)!, SourceType = source, SourceId = b.SourceId, CreatedByEmail = caller.Email };
        Db.MedicalFollowUps.Add(f);
        _m.Audit(caller, w.FactoryId, "follow_up.created", "follow_up", f.Id, w.Id, null, f.Status, $"due {due:yyyy-MM-dd}", traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedFollowUpDto>.Created((await FollowUpItemsAsync(Db.MedicalFollowUps.AsNoTracking().Where(x => x.Id == f.Id), ct))[0]);
    }

    public async Task<AccessResult<MedFollowUpDto>> SetFollowUpStatusAsync(AccessContext caller, Guid id, MedFollowUpStatus b, string? traceId, CancellationToken ct)
    {
        var f = await Db.MedicalFollowUps.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f is null || !caller.CanAccessFactory(f.FactoryId)) return NotFound<MedFollowUpDto>("follow-up");
        var to = MedicalRules.Norm(b.Status);
        if (to is not ("DONE" or "MISSED" or "CANCELLED" or "PENDING")) return AccessResult<MedFollowUpDto>.Invalid("invalid_status", "Status must be done, missed, cancelled or pending.");
        if (f.Status is "DONE" or "CANCELLED" && to != "PENDING") return AccessResult<MedFollowUpDto>.Conflict("closed", $"The follow-up is already {f.Status.ToLowerInvariant()}.");
        if (to is "MISSED" or "CANCELLED" && Clean(b.Note) is null) return AccessResult<MedFollowUpDto>.Invalid("note_required", "Add a note saying why.");
        var from = f.Status;
        f.Status = to; f.Note = Clip(Clean(b.Note), 500) ?? f.Note; f.UpdatedAt = DateTimeOffset.UtcNow;
        if (to == "DONE") f.CompletedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, f.FactoryId, "follow_up.status", "follow_up", f.Id, f.WorkerId, from, to, null, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedFollowUpDto>.Ok((await FollowUpItemsAsync(Db.MedicalFollowUps.AsNoTracking().Where(x => x.Id == f.Id), ct))[0]);
    }

    // ── Self-service ───────────────────────────────────────────────────────

    public async Task<AccessResult<MedSelfOverview>> SelfAsync(AccessContext caller, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var w = await _m.SelfWorkerAsync(caller, ct);
        var fallbackFactory = w?.FactoryId ?? (caller.FactoryIds.Count > 0 ? caller.FactoryIds.First() : (Guid?)null);
        var fallback = fallbackFactory is { } ff ? await _m.FallbackAsync(ff, ct) : new MedFallback(null, null, null, null, DefaultFallback);
        if (w is null)
            return AccessResult<MedSelfOverview>.Ok(new MedSelfOverview(null, fallbackFactory, Array.Empty<MedAppointmentDto>(), Array.Empty<MedSelfPrescription>(),
                Array.Empty<MedComplaintListItem>(), Array.Empty<MedFollowUpDto>(), Array.Empty<MedAwarenessContentDto>(), Array.Empty<MedAwarenessCampaignDto>(), fallback));
        // The page's sections are independent: side by side when lanes are available.
        var r = _m.StartReads(ct);
        MedicalCareService CareOn(MedicalCore m) => ReferenceEquals(m, _m) ? this : new MedicalCareService(m);
        var workerT = r.Run(m => m.WorkerDtoAsync(w.Id, ct));
        // Without dates the newest of each kind; with dates everything of that period.
        var days = HistoryWindow.Of(from, to);
        var (since, before, chosen) = (days.From ?? DateTimeOffset.MinValue, days.Before ?? DateTimeOffset.MaxValue, from is not null || to is not null);
        var (first, last) = (from ?? DateOnly.MinValue, to ?? DateOnly.MaxValue);
        int Most(int usual) => chosen ? 300 : usual;
        var apptsT = r.Run(m => CareOn(m).AppointmentItemsAsync(m.Db.MedicalAppointments.AsNoTracking().Where(a => a.WorkerId == w.Id && (a.ScheduledAt ?? a.CreatedAt) >= since && (a.ScheduledAt ?? a.CreatedAt) < before).OrderByDescending(a => a.CreatedAt).Take(Most(20)), ct));
        var rxT = r.Run(m => m.Db.Prescriptions.AsNoTracking().Include(x => x.Items).Where(x => x.WorkerId == w.Id && x.Status != "DRAFT" && x.Status != "CANCELLED" && (x.FinalizedAt ?? x.CreatedAt) >= since && (x.FinalizedAt ?? x.CreatedAt) < before)
            .OrderByDescending(x => x.FinalizedAt).Take(Most(10)).ToListAsync(ct));
        var complaintsT = r.Run(m => MedicalQueries.ComplaintItemsAsync(m, m.Db.HealthcareComplaints.AsNoTracking().Where(c => c.WorkerId == w.Id && !c.IsAnonymous && c.CreatedAt >= since && c.CreatedAt < before).OrderByDescending(c => c.CreatedAt).Take(Most(20)), ct));
        var followT = r.Run(m => CareOn(m).FollowUpItemsAsync(m.Db.MedicalFollowUps.AsNoTracking().Where(f => f.WorkerId == w.Id && (f.Status == "PENDING" || f.Status == "SCHEDULED")).OrderBy(f => f.DueDate), ct));
        var contentT = r.Run(m => m.Db.AwarenessContent.AsNoTracking().Where(c => c.FactoryId == w.FactoryId && c.IsPublished).OrderByDescending(c => c.UpdatedAt).Take(30).ToListAsync(ct));
        var today = Today;
        var sessionsT = r.Run(m => MedicalQueries.AwarenessCampaignItemsAsync(m, m.Db.AwarenessCampaigns.AsNoTracking()
            .Where(c => c.FactoryId == w.FactoryId && c.Status != "CANCELLED" && (c.SessionDate >= today || m.Db.AwarenessParticipation.Any(p => p.CampaignId == c.Id && p.WorkerId == w.Id)) && c.SessionDate >= first && c.SessionDate <= last)
            .OrderByDescending(c => c.SessionDate).Take(Most(10)), ct));
        await Task.WhenAll(workerT, apptsT, rxT, complaintsT, followT, contentT, sessionsT);
        var worker = workerT.Result; var appts = apptsT.Result; var rx = rxT.Result; var complaints = complaintsT.Result;
        var follow = followT.Result; var content = contentT.Result; var sessions = sessionsT.Result;
        return AccessResult<MedSelfOverview>.Ok(new MedSelfOverview(worker, w.FactoryId, appts,
            rx.Select(x => new MedSelfPrescription(x.Id, x.Reference, x.Status, x.FinalizedAt, x.PrescriberEmail,
                x.Items.OrderBy(i => i.Position).Select(i => new MedSelfPrescriptionItem(i.MedicineName, i.Dose, i.Frequency, i.DurationDays, i.Instructions)).ToList())).ToList(),
            complaints, follow, content.Select(MedicalQueries.ToDto).ToList(), sessions, fallback));
    }

    public async Task<AccessResult<MedAppointmentDto>> SelfRequestAppointmentAsync(AccessContext caller, MedSelfAppointment b, string? traceId, CancellationToken ct)
    {
        if (await _m.SelfWorkerAsync(caller, ct) is not { } w) return AccessResult<MedAppointmentDto>.Forbidden("no_worker_profile", "Your account is not linked to a worker profile. Ask HR to link it.");
        var kind = MedicalRules.Norm(b.Kind) ?? "CONSULTATION";
        if (kind is not ("CONSULTATION" or "ASSISTANCE" or "FOLLOW_UP")) return AccessResult<MedAppointmentDto>.Invalid("invalid_kind", "Choose consultation, follow-up or assistance.");
        if (Clean(b.Reason) is not { } reason) return AccessResult<MedAppointmentDto>.Invalid("reason_required", "Write a short reason (কারণ লিখুন).");
        if (b.PreferredDate is { } pd && (pd < Today || pd > Today.AddDays(60))) return AccessResult<MedAppointmentDto>.Invalid("invalid_date", "Choose a date within the next 60 days.");
        var open = await Db.MedicalAppointments.CountAsync(a => a.WorkerId == w.Id && a.Status == "REQUESTED", ct);
        if (open >= 3) return AccessResult<MedAppointmentDto>.Conflict("too_many_requests", "You already have 3 requests waiting. The medical centre will contact you.");
        var a = new MedicalAppointment
        {
            FactoryId = w.FactoryId, WorkerId = w.Id, Kind = kind, Reason = Clip(reason, 500)!, PreferredDate = b.PreferredDate, Status = "REQUESTED",
            RequestedBySelf = true, RequestedByUserId = caller.UserId, RequestedByEmail = caller.Email,
            DurationMinutes = (await _m.SettingsOrDefaultAsync(w.FactoryId, ct)).AppointmentMinutes,
        };
        Db.MedicalAppointments.Add(a);
        _m.Audit(caller, w.FactoryId, "appointment.requested", "appointment", a.Id, w.Id, null, a.Status, "requested by the worker", traceId);
        await _m.NotifyHoldersAsync(w.FactoryId, Permissions.MedicalAppointmentsManage, "medical.appointment_request", "New appointment request",
            $"{w.WorkerCode} asked for a {kind.ToLowerInvariant()} appointment.", "/app/medical/appointments?status=REQUESTED", "medical_appointment", a.Id, caller.UserId, ct);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedAppointmentDto>.Created(await AppointmentDtoAsync(a.Id, ct));
    }

    public async Task<AccessResult<MedAppointmentDto>> SelfCancelAppointmentAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await _m.SelfWorkerAsync(caller, ct) is not { } w) return AccessResult<MedAppointmentDto>.Forbidden("no_worker_profile", "Your account is not linked to a worker profile.");
        var a = await Db.MedicalAppointments.FirstOrDefaultAsync(x => x.Id == id && x.WorkerId == w.Id, ct);
        if (a is null) return NotFound<MedAppointmentDto>("appointment");
        if (!MedicalRules.CanCancelAppointment(a.Status)) return AccessResult<MedAppointmentDto>.Conflict("cannot_cancel", "This appointment can't be cancelled any more.");
        var from = a.Status;
        a.Status = "CANCELLED"; a.CancelReason = "Cancelled by the worker"; a.UpdatedAt = DateTimeOffset.UtcNow;
        await ReleaseFollowUpAsync(a, ct);
        _m.Audit(caller, a.FactoryId, "appointment.cancelled", "appointment", a.Id, a.WorkerId, from, a.Status, "by the worker", traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedAppointmentDto>.Ok(await AppointmentDtoAsync(a.Id, ct));
    }
}
