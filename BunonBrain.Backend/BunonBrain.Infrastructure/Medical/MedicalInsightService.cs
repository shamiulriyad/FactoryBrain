using System.Globalization;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Documents;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Documents;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Medical.MedicalCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// Medical dashboard (each section only for the permissions that may see it),
/// anonymised reports (small groups suppressed), the medical access log,
/// per-factory settings, and AI drafting help. The AI only drafts text for a
/// person to check (a visit summary for the record, an awareness message); it
/// never diagnoses, prescribes, or decides fitness, leave or employment, and it
/// is sent no names or worker codes.
/// </summary>
public sealed class MedicalInsightService : IMedicalInsightService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly MedicalCore _m;
    private readonly MedicalCareService _care;
    private readonly MedicalEmergencyService _emergency;
    private readonly MedicalPharmacyService _pharmacy;
    private readonly MedicalCheckupService _checkups;
    private readonly DocumentAiClient _ai;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalInsightService(MedicalCore core, MedicalCareService care, MedicalEmergencyService emergency, MedicalPharmacyService pharmacy,
        MedicalCheckupService checkups, DocumentAiClient ai)
    {
        _m = core; _care = care; _emergency = emergency; _pharmacy = pharmacy; _checkups = checkups; _ai = ai;
    }

    private static List<MedCount> Counts(IEnumerable<(string Key, int Count)> groups) => MedicalRules.Suppress(groups).Select(x => new MedCount(x.Key, x.Count)).ToList();

    // ── Dashboard ──────────────────────────────────────────────────────────

    public async Task<AccessResult<MedDashboard>> DashboardAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        if (await _m.ViewFactoryAsync(caller, factoryId, ct) is not { } f) return NoFactory<MedDashboard>();
        var today = Today;
        var dayStart = DayStart(today);
        var monthStart = DayStart(new DateOnly(today.Year, today.Month, 1));
        var tomorrow = DayStart(today.AddDays(1));
        var weekAgo = DayStart(today.AddDays(-13));
        var clinical = caller.Has(Permissions.MedicalRecordsView);
        var aggregate = clinical || caller.Has(Permissions.MedicalReportsAggregate);
        var appointments = caller.Has(Permissions.MedicalAppointmentsManage) || clinical;

        var visits = Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == f && v.Status != "CANCELLED");
        int visitsToday = 0, visitsMonth = 0, consultToday = 0, pendingAppts = 0, apptsToday = 0, followDue = 0;
        List<MedDayCount> byDay = new();
        List<MedCount> byOutcome = new(), refByStatus = new();
        if (aggregate)
        {
            visitsToday = await visits.CountAsync(v => v.ArrivedAt >= dayStart, ct);
            visitsMonth = await visits.CountAsync(v => v.ArrivedAt >= monthStart, ct);
            consultToday = await visits.CountAsync(v => v.ConsultationStartedAt >= dayStart, ct);
            var days = await visits.Where(v => v.ArrivedAt >= weekAgo).Select(v => v.ArrivedAt).ToListAsync(ct);
            byDay = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).Select(d => new MedDayCount(d, days.Count(t => LocalDate(t) == d))).ToList();
            byOutcome = Counts((await visits.Where(v => v.CompletedAt >= monthStart && v.Outcome != null).GroupBy(v => v.Outcome!).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct))
                .Select(x => (x.Key, x.N)));
            refByStatus = Counts((await Db.HospitalReferrals.AsNoTracking().Where(r => r.FactoryId == f && r.CreatedAt >= monthStart).GroupBy(r => r.Status)
                .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N)));
        }
        var appts = Db.MedicalAppointments.AsNoTracking().Where(a => a.FactoryId == f);
        if (appointments || aggregate)
        {
            pendingAppts = await appts.CountAsync(a => a.Status == "REQUESTED", ct);
            apptsToday = await appts.CountAsync(a => a.ScheduledAt >= dayStart && a.ScheduledAt < tomorrow && (a.Status == "SCHEDULED" || a.Status == "CHECKED_IN"), ct);
            followDue = await Db.MedicalFollowUps.AsNoTracking().CountAsync(x => x.FactoryId == f && (x.Status == "PENDING" || x.Status == "SCHEDULED") && x.DueDate <= today, ct);
        }
        var em = Db.EmergencyIncidents.AsNoTracking().Where(e => e.FactoryId == f);
        var activeEm = await em.CountAsync(e => MedicalRules.ActiveEmergencyStatuses.Contains(e.Status), ct);
        var emMonth = aggregate || caller.Has(Permissions.MedicalEmergencyRespond) ? await em.CountAsync(e => e.ReportedAt >= monthStart && e.Status != "CANCELLED", ct) : 0;

        MedStockAlerts? stock = null;
        int low = 0, expiring = 0;
        if (caller.Has(Permissions.MedicalPharmacyView))
        {
            var r = await _pharmacy.AlertsAsync(caller, f, ct);
            stock = r.Value;
            low = stock?.LowStock.Count ?? 0;
            expiring = stock?.Expiring.Count ?? 0;
        }
        var upcomingCheckups = aggregate || caller.Has(Permissions.MedicalCheckupsManage)
            ? await Db.CheckupCampaigns.AsNoTracking().CountAsync(c => c.FactoryId == f && (c.Status == "PLANNED" || c.Status == "IN_PROGRESS"), ct) : 0;
        var openReferrals = aggregate || caller.Has(Permissions.MedicalReferralsManage)
            ? await Db.HospitalReferrals.AsNoTracking().CountAsync(r => r.FactoryId == f && r.Status != "CLOSED" && r.Status != "CANCELLED", ct) : 0;
        var openComplaints = aggregate || caller.Has(Permissions.MedicalComplaintsManage)
            ? await Db.HealthcareComplaints.AsNoTracking().CountAsync(c => c.FactoryId == f && c.Status != "RESOLVED" && c.Status != "CLOSED", ct) : 0;
        var openOcc = aggregate || caller.Has(Permissions.MedicalOccupationalManage)
            ? await Db.OccupationalIncidents.AsNoTracking().CountAsync(o => o.FactoryId == f && o.Status != "CLOSED", ct) : 0;

        IReadOnlyList<MedEmergencyListItem>? emList = null;
        if (caller.Has(Permissions.MedicalEmergencyRespond))
            emList = (await _emergency.EmergenciesAsync(caller, f, null, true, 1, 20, CancellationToken.None)).Value?.Items;
        IReadOnlyList<MedAppointmentDto>? todays = null;
        IReadOnlyList<MedFollowUpDto>? due = null;
        if (appointments)
        {
            todays = await _care.AppointmentItemsAsync(appts.Where(a => (a.ScheduledAt >= dayStart && a.ScheduledAt < tomorrow && a.Status != "CANCELLED") || a.Status == "REQUESTED")
                .OrderBy(a => a.ScheduledAt == null).ThenBy(a => a.ScheduledAt).ThenBy(a => a.CreatedAt).Take(30), ct, withReason: clinical);
            due = await _care.FollowUpItemsAsync(Db.MedicalFollowUps.AsNoTracking().Where(x => x.FactoryId == f && (x.Status == "PENDING" || x.Status == "SCHEDULED") && x.DueDate <= today.AddDays(3))
                .OrderBy(x => x.DueDate).Take(20), ct);
        }
        IReadOnlyList<MedCampaignDto>? campaigns = null;
        if (caller.Has(Permissions.MedicalCheckupsManage))
            campaigns = (await _checkups.CampaignsAsync(caller, f, null, ct)).Value?.Where(c => c.Status is "PLANNED" or "IN_PROGRESS").Take(5).ToList();
        IReadOnlyList<MedActivity>? activity = null;
        if (caller.Has(Permissions.MedicalAuditView))
            activity = await Db.MedicalAuditLog.AsNoTracking().Where(a => a.FactoryId == f && !a.Action.EndsWith(".viewed") && a.Action != "document.downloaded")
                .OrderByDescending(a => a.OccurredAt).Take(15)
                .Select(a => new MedActivity(a.OccurredAt, a.Action, a.EntityType, a.EntityId, a.Detail, a.ActorEmail, a.ToState)).ToListAsync(ct);

        return AccessResult<MedDashboard>.Ok(new MedDashboard(f, today, visitsToday, visitsMonth, consultToday, pendingAppts, apptsToday, activeEm, emMonth, followDue, low, expiring,
            upcomingCheckups, openReferrals, openComplaints, openOcc, byDay, byOutcome, refByStatus, emList, todays, due, stock, campaigns, activity, await _m.FallbackAsync(f, ct)));
    }

    // ── Reports ────────────────────────────────────────────────────────────

    public async Task<AccessResult<MedReport>> ReportAsync(AccessContext caller, Guid? factoryId, string? period, DateOnly? date, CancellationToken ct)
    {
        if (await _m.ViewFactoryAsync(caller, factoryId, ct) is not { } f) return NoFactory<MedReport>();
        var p = MedicalRules.Norm(period) ?? "MONTH";
        var d = date ?? Today;
        DateOnly from, to;
        switch (p)
        {
            case "WEEK": from = d.AddDays(-(((int)d.DayOfWeek + 1) % 7)); to = from.AddDays(6); break; // Saturday–Friday working week
            case "MONTH": from = new DateOnly(d.Year, d.Month, 1); to = from.AddMonths(1).AddDays(-1); break;
            case "QUARTER": from = new DateOnly(d.Year, (d.Month - 1) / 3 * 3 + 1, 1); to = from.AddMonths(3).AddDays(-1); break;
            case "YEAR": from = new DateOnly(d.Year, 1, 1); to = new DateOnly(d.Year, 12, 31); break;
            default: return AccessResult<MedReport>.Invalid("invalid_period", "Period is week, month, quarter or year.");
        }
        var start = DayStart(from);
        var end = DayStart(to.AddDays(1));

        var visits = await Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == f && v.ArrivedAt >= start && v.ArrivedAt < end && v.Status != "CANCELLED")
            .Select(v => new { v.VisitType, v.Outcome, v.ArrivedAt, Dept = Db.Workers.Where(w => w.Id == v.WorkerId).Select(w => Db.Departments.Where(x => x.Id == w.DepartmentId).Select(x => x.Name).FirstOrDefault()).FirstOrDefault() })
            .ToListAsync(ct);
        var byDay = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(i => from.AddDays(i)).Select(day => new MedDayCount(day, visits.Count(v => LocalDate(v.ArrivedAt) == day))).ToList();
        var appts = await Db.MedicalAppointments.AsNoTracking().Where(a => a.FactoryId == f && a.CreatedAt >= start && a.CreatedAt < end).GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var em = await Db.EmergencyIncidents.AsNoTracking().Where(e => e.FactoryId == f && e.ReportedAt >= start && e.ReportedAt < end && e.Status != "CANCELLED")
            .Select(e => new { e.EmergencyType, e.Severity, e.ReportedAt, e.AcknowledgedAt }).ToListAsync(ct);
        var ack = em.Where(e => e.AcknowledgedAt is not null).Select(e => (e.AcknowledgedAt!.Value - e.ReportedAt).TotalMinutes).ToList();
        var meds = await (from x in Db.MedicineDispensations.AsNoTracking().Where(x => x.FactoryId == f && x.DispensedAt >= start && x.DispensedAt < end)
                          join m in Db.Medicines.AsNoTracking() on x.MedicineId equals m.Id
                          group x by m.GenericName into g
                          select new { g.Key, Workers = g.Select(y => y.WorkerId).Distinct().Count() }).ToListAsync(ct);
        var today = Today;
        var lowStock = (await _pharmacy.AlertsAsync(caller, f, ct)).Value;
        var checkups = await Db.CheckupRecords.AsNoTracking().Where(r => r.FactoryId == f && r.ScheduledOn >= from && r.ScheduledOn <= to)
            .Select(r => new { r.Status, r.Result }).ToListAsync(ct);
        var refs = await Db.HospitalReferrals.AsNoTracking().Where(r => r.FactoryId == f && r.CreatedAt >= start && r.CreatedAt < end).Select(r => new { r.Status, r.Urgency }).ToListAsync(ct);
        var occ = await Db.OccupationalIncidents.AsNoTracking().Where(o => o.FactoryId == f && o.OccurredAt >= start && o.OccurredAt < end)
            .Select(o => new { o.Kind, Dept = Db.Departments.Where(x => x.Id == o.DepartmentId).Select(x => x.Name).FirstOrDefault() }).ToListAsync(ct);
        var complaints = await Db.HealthcareComplaints.AsNoTracking().Where(c => c.FactoryId == f && c.CreatedAt >= start && c.CreatedAt < end).GroupBy(c => c.Kind).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var sessions = await Db.AwarenessCampaigns.AsNoTracking().Where(c => c.FactoryId == f && c.SessionDate >= from && c.SessionDate <= to && c.Status == "HELD").Select(c => c.Id).ToListAsync(ct);
        var attendance = await Db.AwarenessParticipation.AsNoTracking().CountAsync(x => sessions.Contains(x.CampaignId) && x.Attended, ct);

        return AccessResult<MedReport>.Ok(new MedReport(f, p, from, to, MedicalRules.SuppressBelow,
            visits.Count, Counts(visits.GroupBy(v => v.VisitType).Select(g => (g.Key, g.Count()))), Counts(visits.Where(v => v.Outcome != null).GroupBy(v => v.Outcome!).Select(g => (g.Key, g.Count()))),
            byDay, Counts(visits.GroupBy(v => v.Dept ?? "Unassigned").Select(g => (g.Key, g.Count()))),
            appts.Sum(a => a.N), Counts(appts.Select(a => (a.Key, a.N))),
            em.Count, Counts(em.GroupBy(e => e.EmergencyType).Select(g => (g.Key, g.Count()))), Counts(em.GroupBy(e => e.Severity ?? "UNCLASSIFIED").Select(g => (g.Key, g.Count()))),
            ack.Count == 0 ? null : Math.Round(ack.Average(), 1),
            Counts(meds.Select(m => (m.Key, m.Workers))), lowStock?.LowStock.Count ?? 0, lowStock?.Expired.Count ?? 0,
            checkups.Count, checkups.Count(c => c.Status is "MEASURED" or "REVIEWED"), checkups.Count(c => c.Status == "ABSENT"),
            Counts(checkups.Where(c => c.Result != null).GroupBy(c => c.Result!).Select(g => (g.Key, g.Count()))),
            refs.Count, Counts(refs.GroupBy(r => r.Status).Select(g => (g.Key, g.Count()))), Counts(refs.GroupBy(r => r.Urgency).Select(g => (g.Key, g.Count()))),
            occ.Count, Counts(occ.GroupBy(o => o.Kind).Select(g => (g.Key, g.Count()))), Counts(occ.GroupBy(o => o.Dept ?? "Unassigned").Select(g => (g.Key, g.Count()))),
            complaints.Sum(c => c.N), Counts(complaints.Select(c => (c.Key, c.N))), sessions.Count, attendance));
    }

    // ── Access log ─────────────────────────────────────────────────────────

    public async Task<AccessResult<MedPage<MedAuditEntry>>> AuditAsync(AccessContext caller, Guid? factoryId, Guid? workerId, string? action, int page, int pageSize, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedAuditEntry>>();
        var (p, size) = Paging(page, pageSize);
        var q = InScope(Db.MedicalAuditLog.AsNoTracking(), caller, factoryId);
        if (workerId is { } w) q = q.Where(a => a.WorkerId == w);
        if (Clean(action) is { } act) q = q.Where(a => a.Action.StartsWith(act.ToLowerInvariant()));
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        var items = rows.Select(a => new MedAuditEntry(a.Id, a.OccurredAt, a.ActorEmail, a.ActorRole, a.Action, a.EntityType, a.EntityId,
            a.WorkerId is { } wid ? map.GetValueOrDefault(wid) : null, a.FromState, a.ToState, a.Detail)).ToList();
        return AccessResult<MedPage<MedAuditEntry>>.Ok(new MedPage<MedAuditEntry>(items, p, size, total));
    }

    // ── Settings ───────────────────────────────────────────────────────────

    private static string? Hm(TimeOnly? t) => t?.ToString("HH:mm", Inv);

    private static MedSettingsDto ToDto(MedicalSettings s, bool stored) =>
        new(s.FactoryId, Hm(s.ClinicOpensAt), Hm(s.ClinicClosesAt), s.AppointmentMinutes, s.ExpiryAlertDays, s.AmbulancePhone, s.MedicalCentrePhone, s.NearestHospitalId,
            s.EmergencyFallback, stored ? s.UpdatedAt : null, s.UpdatedByEmail, s.Version);

    public async Task<AccessResult<MedSettingsDto>> SettingsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        if (await _m.ViewFactoryAsync(caller, factoryId, ct) is not { } f) return NoFactory<MedSettingsDto>();
        var s = await Db.MedicalSettings.AsNoTracking().FirstOrDefaultAsync(x => x.FactoryId == f, ct);
        return AccessResult<MedSettingsDto>.Ok(ToDto(s ?? new MedicalSettings { FactoryId = f }, s is not null));
    }

    public async Task<AccessResult<MedSettingsDto>> SaveSettingsAsync(AccessContext caller, MedSettingsWrite b, string? traceId, CancellationToken ct)
    {
        if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is not { } f) return NoFactory<MedSettingsDto>();
        var s = await Db.MedicalSettings.FirstOrDefaultAsync(x => x.FactoryId == f, ct);
        var isNew = s is null;
        if (s is not null && b.ExpectedVersion is { } v && v != s.Version) return Stale<MedSettingsDto>();
        s ??= new MedicalSettings { FactoryId = f };
        static bool TryTime(string? v, out TimeOnly? t)
        {
            t = null;
            if (string.IsNullOrWhiteSpace(v)) return true;
            if (TimeOnly.TryParseExact(v.Trim(), "HH:mm", Inv, DateTimeStyles.None, out var x)) { t = x; return true; }
            return false;
        }
        if (!TryTime(b.ClinicOpensAt, out var opens) || !TryTime(b.ClinicClosesAt, out var closes)) return AccessResult<MedSettingsDto>.Invalid("invalid_time", "Clinic hours are HH:mm (24-hour).");
        if (opens is { } o && closes is { } c && c <= o) return AccessResult<MedSettingsDto>.Invalid("invalid_time", "The clinic closes after it opens.");
        if (b.AppointmentMinutes is { } am && am is < 5 or > 120) return AccessResult<MedSettingsDto>.Invalid("invalid_slot", "Appointment length is 5–120 minutes.");
        if (b.ExpiryAlertDays is { } ed && ed is < 7 or > 365) return AccessResult<MedSettingsDto>.Invalid("invalid_expiry_days", "Expiry alert is 7–365 days ahead.");
        if (b.NearestHospitalId is { } hid && !await Db.Hospitals.AnyAsync(h => h.Id == hid && h.FactoryId == f, ct))
            return AccessResult<MedSettingsDto>.Invalid("invalid_hospital", "Choose a hospital from this factory's directory.");
        s.ClinicOpensAt = opens; s.ClinicClosesAt = closes;
        if (b.AppointmentMinutes is { } a) s.AppointmentMinutes = a;
        if (b.ExpiryAlertDays is { } e) s.ExpiryAlertDays = e;
        s.AmbulancePhone = Clip(Clean(b.AmbulancePhone), 40);
        s.MedicalCentrePhone = Clip(Clean(b.MedicalCentrePhone), 40);
        s.NearestHospitalId = b.NearestHospitalId;
        s.EmergencyFallback = Clip(Clean(b.EmergencyFallback), 4000);
        s.UpdatedAt = DateTimeOffset.UtcNow; s.UpdatedByEmail = caller.Email;
        if (isNew) Db.MedicalSettings.Add(s);
        _m.Audit(caller, f, "settings.updated", "settings", f, null, null, null, null, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedSettingsDto>(); }
        catch (DbUpdateException ex) when (IsUnique(ex)) { return Stale<MedSettingsDto>(); }
        return AccessResult<MedSettingsDto>.Ok(ToDto(s, true));
    }

    // ── AI drafting (administrative only) ──────────────────────────────────

    public MedAiStatus AiStatus()
    {
        var s = _ai.Status();
        return new MedAiStatus(s.Configured, s.Provider, s.Model, s.Reason);
    }

    private const string Guardrails =
        "You help the staff of a garment-factory medical centre with WRITING only. You must never diagnose, never suggest or change a diagnosis, " +
        "never recommend, name or dose any medicine, never judge whether someone is fit to work, should get leave, or should keep their job, " +
        "and never add clinical facts that are not in the input. If the input lacks something, leave it out; do not guess. " +
        "Reply with a single JSON object and nothing else.";

    private const string VisitSummaryPrompt = Guardrails +
        " Task: rewrite the clinician's own visit notes (given as JSON) into a short, clear, well-ordered visit summary for the medical record, " +
        "keeping every clinical statement exactly as the clinician wrote it (you may fix spelling and order, not meaning). Sections: Presenting complaint; Findings; " +
        "Assessment (only as written by the clinician); Plan (only as written); Follow-up. " +
        "JSON: {\"title\": string, \"body\": string (plain text, sections separated by blank lines), \"checkBeforeUse\": [string] (up to 5 things the clinician must verify)}.";

    private const string AwarenessPrompt = Guardrails +
        " Task: write a short health-awareness message for garment workers in Bangladesh, in simple Bangla first, then the same in simple English. " +
        "Practical everyday advice only (hygiene, hydration, posture, rest, when to visit the medical centre). No medicine names, no doses, no diagnoses. " +
        "Under 180 words per language. JSON: {\"title\": string (Bangla), \"body\": string (Bangla text, a blank line, then English text), \"checkBeforeUse\": [string]}.";

    private static (string Title, string Body, List<string> Checks)? Parse(JsonObject json)
    {
        var title = DocJson.Str(json["title"]);
        var body = DocJson.Str(json["body"]);
        if (title is null || body is null) return null;
        var checks = (json["checkBeforeUse"] as JsonArray ?? new JsonArray()).Select(DocJson.Str).Where(x => x is not null).Select(x => Clip(x, 300)!).Take(5).ToList();
        return (Clip(title, 200)!, Clip(body, 6000)!, checks);
    }

    public async Task<AccessResult<MedAiDraft>> DraftVisitSummaryAsync(AccessContext caller, MedAiVisitSummaryRequest b, string? traceId, CancellationToken ct)
    {
        var v = b.VisitId is { } id ? await Db.MedicalVisits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) : null;
        if (v is null || !caller.CanAccessFactory(v.FactoryId)) return NotFound<MedAiDraft>("visit");
        if (v.Status is "REGISTERED" or "CANCELLED") return AccessResult<MedAiDraft>.Conflict("no_notes", "Record the assessment and consultation before asking for a summary.");
        var status = _ai.Status();
        if (!status.Configured) return AccessResult<MedAiDraft>.Invalid(DocumentExtractionException.NotConfigured, status.Reason ?? "AI is not configured (Settings → AI).");
        var a = await Db.ClinicalAssessments.AsNoTracking().Where(x => x.VisitId == v.Id).OrderBy(x => x.RecordedAt).ToListAsync(ct);
        var lang = MedicalRules.Norm(b.Language) == "BANGLA" ? "Bangla" : "English";
        // No name, worker code, age or department: the provider sees only the clinician's notes and vitals.
        var input = new JsonObject
        {
            ["language"] = lang,
            ["visitType"] = v.VisitType,
            ["chiefComplaint"] = v.ChiefComplaint,
            ["clinicalNotes"] = v.ClinicalNotes,
            ["diagnosisAsWrittenByClinician"] = v.Diagnosis,
            ["treatmentPlanAsWritten"] = v.TreatmentPlan,
            ["outcome"] = v.Outcome,
            ["assessments"] = new JsonArray(a.Select(x => (JsonNode?)new JsonObject
            {
                ["temperatureC"] = x.TemperatureC, ["pulse"] = x.PulseBpm, ["bp"] = x.SystolicBp is null ? null : $"{x.SystolicBp}/{x.DiastolicBp}",
                ["spo2"] = x.SpO2, ["painScore"] = x.PainScore, ["triage"] = x.Triage, ["notes"] = x.Notes,
            }).ToArray()),
        };
        try
        {
            var r = await _ai.CallAsync("medical.visit_summary", VisitSummaryPrompt, input.ToJsonString(), null, 900, new AiCallContext(v.FactoryId, "medical_visit", null, caller.UserId), ct);
            if (Parse(r.Json) is not { } d) return AccessResult<MedAiDraft>.Conflict(DocumentExtractionException.InvalidOutput, "The AI returned no usable text.");
            _m.Audit(caller, v.FactoryId, "ai.visit_summary_drafted", "visit", v.Id, v.WorkerId, null, null, $"{v.Reference} · {r.Provider}", traceId);
            await Db.SaveChangesAsync(ct);
            var checks = d.Checks.Prepend("AI draft: check every statement against your own notes before saving it to the record.").ToList();
            return AccessResult<MedAiDraft>.Ok(new MedAiDraft(d.Title, d.Body, checks, r.Provider, r.Model, true));
        }
        catch (DocumentExtractionException ex) { return AccessResult<MedAiDraft>.Conflict(ex.Code, ex.Message); }
    }

    public async Task<AccessResult<MedAiDraft>> DraftAwarenessAsync(AccessContext caller, MedAiAwarenessRequest b, string? traceId, CancellationToken ct)
    {
        if (Clean(b.Topic) is not { } topic) return AccessResult<MedAiDraft>.Invalid("topic_required", "Give the topic (e.g. drinking water in hot weather).");
        if (topic.Length > 300) return AccessResult<MedAiDraft>.Invalid("topic_too_long", "Keep the topic under 300 characters.");
        var status = _ai.Status();
        if (!status.Configured) return AccessResult<MedAiDraft>.Invalid(DocumentExtractionException.NotConfigured, status.Reason ?? "AI is not configured (Settings → AI).");
        var f = await _m.ViewFactoryAsync(caller, null, ct);
        var input = new JsonObject { ["topic"] = topic, ["category"] = MedicalRules.Norm(b.Category), ["audience"] = Clip(Clean(b.Audience), 200) ?? "sewing-floor workers, mostly women" };
        try
        {
            var r = await _ai.CallAsync("medical.awareness_draft", AwarenessPrompt, input.ToJsonString(), null, 1200, new AiCallContext(f, "medical_awareness", null, caller.UserId), ct);
            if (Parse(r.Json) is not { } d) return AccessResult<MedAiDraft>.Conflict(DocumentExtractionException.InvalidOutput, "The AI returned no usable text.");
            var checks = d.Checks.Prepend("AI draft: a medical officer checks the advice before it is published.").ToList();
            return AccessResult<MedAiDraft>.Ok(new MedAiDraft(d.Title, d.Body, checks, r.Provider, r.Model, true));
        }
        catch (DocumentExtractionException ex) { return AccessResult<MedAiDraft>.Conflict(ex.Code, ex.Message); }
    }
}
