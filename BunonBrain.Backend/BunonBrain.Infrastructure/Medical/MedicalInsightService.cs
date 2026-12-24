using BunonBrain.Application.History;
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

    /// <summary>The medical services a part reads with, on one context.</summary>
    private sealed record Part(MedicalCore M, MedicalCareService Care, MedicalEmergencyService Emergency, MedicalPharmacyService Pharmacy,
        MedicalCheckupService Checkups)
    {
        public Persistence.BunonBrainDbContext Db => M.Db;
    }

    /// <summary>This service's own helpers on the request's core; new ones on a lane's core.</summary>
    private Part PartOn(MedicalCore m)
    {
        if (ReferenceEquals(m, _m)) return new Part(_m, _care, _emergency, _pharmacy, _checkups);
        var care = new MedicalCareService(m);
        return new Part(m, care, new MedicalEmergencyService(m, care), new MedicalPharmacyService(m, care), new MedicalCheckupService(m));
    }

    /// <summary>Read-only parts of one answer, side by side when lanes are available (see <see cref="MedicalCore.Reads"/>).</summary>
    private sealed class Reads
    {
        private readonly MedicalInsightService _s;
        private readonly MedicalCore.Reads _r;

        public Reads(MedicalInsightService s, CancellationToken ct) { _s = s; _r = s._m.StartReads(ct); }

        public Task<T> Run<T>(Func<Part, Task<T>> work) => _r.Run(m => work(_s.PartOn(m)));
    }

    private Task RunPartsAsync(IReadOnlyList<Func<Part, Task>> parts, CancellationToken ct)
    {
        var r = new Reads(this, ct);
        return Task.WhenAll(parts.Select(part => r.Run(async p => { await part(p); return true; })));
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

        var emRespond = caller.Has(Permissions.MedicalEmergencyRespond);
        int visitsToday = 0, visitsMonth = 0, consultToday = 0, pendingAppts = 0, apptsToday = 0, followDue = 0, activeEm = 0, emMonth = 0;
        int upcomingCheckups = 0, openReferrals = 0, openComplaints = 0, openOcc = 0;
        List<MedDayCount> byDay = new();
        List<MedCount> byOutcome = new(), refByStatus = new();
        MedStockAlerts? stock = null;
        IReadOnlyList<MedEmergencyListItem>? emList = null;
        IReadOnlyList<MedAppointmentDto>? todays = null;
        IReadOnlyList<MedFollowUpDto>? due = null;
        IReadOnlyList<MedCampaignDto>? campaigns = null;
        IReadOnlyList<MedActivity>? activity = null;
        MedFallback? fallback = null;
        var activeStatuses = MedicalRules.ActiveEmergencyStatuses;

        var parts = new List<Func<Part, Task>>
        {
            // Every headline count in one query (each a subquery on the factory's row); the ones this caller
            // may not see are left at 0 below, as before.
            async p =>
            {
                var db = p.Db;
                var n = await db.Factories.AsNoTracking().Where(x => x.Id == f).Select(x => new
                {
                    VisitsToday = db.MedicalVisits.Count(v => v.FactoryId == f && v.Status != "CANCELLED" && v.ArrivedAt >= dayStart),
                    VisitsMonth = db.MedicalVisits.Count(v => v.FactoryId == f && v.Status != "CANCELLED" && v.ArrivedAt >= monthStart),
                    ConsultToday = db.MedicalVisits.Count(v => v.FactoryId == f && v.Status != "CANCELLED" && v.ConsultationStartedAt >= dayStart),
                    PendingAppts = db.MedicalAppointments.Count(a => a.FactoryId == f && a.Status == "REQUESTED"),
                    ApptsToday = db.MedicalAppointments.Count(a => a.FactoryId == f && a.ScheduledAt >= dayStart && a.ScheduledAt < tomorrow && (a.Status == "SCHEDULED" || a.Status == "CHECKED_IN")),
                    FollowDue = db.MedicalFollowUps.Count(u => u.FactoryId == f && (u.Status == "PENDING" || u.Status == "SCHEDULED") && u.DueDate <= today),
                    ActiveEm = db.EmergencyIncidents.Count(e => e.FactoryId == f && activeStatuses.Contains(e.Status)),
                    EmMonth = db.EmergencyIncidents.Count(e => e.FactoryId == f && e.ReportedAt >= monthStart && e.Status != "CANCELLED"),
                    Checkups = db.CheckupCampaigns.Count(c => c.FactoryId == f && (c.Status == "PLANNED" || c.Status == "IN_PROGRESS")),
                    Referrals = db.HospitalReferrals.Count(r => r.FactoryId == f && r.Status != "CLOSED" && r.Status != "CANCELLED"),
                    Complaints = db.HealthcareComplaints.Count(c => c.FactoryId == f && c.Status != "RESOLVED" && c.Status != "CLOSED"),
                    Occ = db.OccupationalIncidents.Count(o => o.FactoryId == f && o.Status != "CLOSED"),
                }).FirstOrDefaultAsync(ct);
                if (n is null) return;
                if (aggregate) { visitsToday = n.VisitsToday; visitsMonth = n.VisitsMonth; consultToday = n.ConsultToday; }
                if (appointments || aggregate) { pendingAppts = n.PendingAppts; apptsToday = n.ApptsToday; followDue = n.FollowDue; }
                activeEm = n.ActiveEm;
                if (aggregate || emRespond) emMonth = n.EmMonth;
                if (aggregate || caller.Has(Permissions.MedicalCheckupsManage)) upcomingCheckups = n.Checkups;
                if (aggregate || caller.Has(Permissions.MedicalReferralsManage)) openReferrals = n.Referrals;
                if (aggregate || caller.Has(Permissions.MedicalComplaintsManage)) openComplaints = n.Complaints;
                if (aggregate || caller.Has(Permissions.MedicalOccupationalManage)) openOcc = n.Occ;
            },
            async p => fallback = await p.M.FallbackAsync(f, ct),
        };
        if (aggregate)
        {
            parts.Add(async p =>
            {
                var days = await p.Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == f && v.Status != "CANCELLED" && v.ArrivedAt >= weekAgo).Select(v => v.ArrivedAt).ToListAsync(ct);
                byDay = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).Select(d => new MedDayCount(d, days.Count(t => LocalDate(t) == d))).ToList();
            });
            parts.Add(async p => byOutcome = Counts((await p.Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == f && v.Status != "CANCELLED" && v.CompletedAt >= monthStart && v.Outcome != null)
                .GroupBy(v => v.Outcome!).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N))));
            parts.Add(async p => refByStatus = Counts((await p.Db.HospitalReferrals.AsNoTracking().Where(r => r.FactoryId == f && r.CreatedAt >= monthStart).GroupBy(r => r.Status)
                .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N))));
        }
        if (caller.Has(Permissions.MedicalPharmacyView))
            parts.Add(async p => stock = (await p.Pharmacy.AlertsAsync(caller, f, ct)).Value);
        if (emRespond)
            parts.Add(async p => emList = (await p.Emergency.EmergenciesAsync(caller, f, null, true, 1, 20, null, null, CancellationToken.None)).Value?.Items);
        if (appointments)
        {
            parts.Add(async p => todays = await p.Care.AppointmentItemsAsync(p.Db.MedicalAppointments.AsNoTracking()
                .Where(a => a.FactoryId == f && ((a.ScheduledAt >= dayStart && a.ScheduledAt < tomorrow && a.Status != "CANCELLED") || a.Status == "REQUESTED"))
                .OrderBy(a => a.ScheduledAt == null).ThenBy(a => a.ScheduledAt).ThenBy(a => a.CreatedAt).Take(30), ct, withReason: clinical));
            parts.Add(async p => due = await p.Care.FollowUpItemsAsync(p.Db.MedicalFollowUps.AsNoTracking()
                .Where(x => x.FactoryId == f && (x.Status == "PENDING" || x.Status == "SCHEDULED") && x.DueDate <= today.AddDays(3))
                .OrderBy(x => x.DueDate).Take(20), ct));
        }
        if (caller.Has(Permissions.MedicalCheckupsManage))
            parts.Add(async p => campaigns = (await p.Checkups.CampaignsAsync(caller, f, null, null, null, ct)).Value?.Where(c => c.Status is "PLANNED" or "IN_PROGRESS").Take(5).ToList());
        if (caller.Has(Permissions.MedicalAuditView))
            parts.Add(async p => activity = await p.Db.MedicalAuditLog.AsNoTracking().Where(a => a.FactoryId == f && !a.Action.EndsWith(".viewed") && a.Action != "document.downloaded")
                .OrderByDescending(a => a.OccurredAt).Take(15)
                .Select(a => new MedActivity(a.OccurredAt, a.Action, a.EntityType, a.EntityId, a.Detail, a.ActorEmail, a.ToState)).ToListAsync(ct));
        await RunPartsAsync(parts, ct);
        var low = stock?.LowStock.Count ?? 0;
        var expiring = stock?.Expiring.Count ?? 0;

        return AccessResult<MedDashboard>.Ok(new MedDashboard(f, today, visitsToday, visitsMonth, consultToday, pendingAppts, apptsToday, activeEm, emMonth, followDue, low, expiring,
            upcomingCheckups, openReferrals, openComplaints, openOcc, byDay, byOutcome, refByStatus, emList, todays, due, stock, campaigns, activity, fallback!));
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

        // Each part is independent: they run side by side when lanes are available.
        var r = new Reads(this, ct);
        var visitsT = r.Run(p => p.Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == f && v.ArrivedAt >= start && v.ArrivedAt < end && v.Status != "CANCELLED")
            .Select(v => new { v.VisitType, v.Outcome, v.ArrivedAt, Dept = p.Db.Workers.Where(w => w.Id == v.WorkerId).Select(w => p.Db.Departments.Where(x => x.Id == w.DepartmentId).Select(x => x.Name).FirstOrDefault()).FirstOrDefault() })
            .ToListAsync(ct));
        var apptsT = r.Run(p => p.Db.MedicalAppointments.AsNoTracking().Where(a => a.FactoryId == f && a.CreatedAt >= start && a.CreatedAt < end).GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct));
        var emT = r.Run(p => p.Db.EmergencyIncidents.AsNoTracking().Where(e => e.FactoryId == f && e.ReportedAt >= start && e.ReportedAt < end && e.Status != "CANCELLED")
            .Select(e => new { e.EmergencyType, e.Severity, e.ReportedAt, e.AcknowledgedAt }).ToListAsync(ct));
        var medsT = r.Run(p => (from x in p.Db.MedicineDispensations.AsNoTracking().Where(x => x.FactoryId == f && x.DispensedAt >= start && x.DispensedAt < end)
                                join m in p.Db.Medicines.AsNoTracking() on x.MedicineId equals m.Id
                                group x by m.GenericName into g
                                select new { g.Key, Workers = g.Select(y => y.WorkerId).Distinct().Count() }).ToListAsync(ct));
        var lowStockT = r.Run(async p => (await p.Pharmacy.AlertsAsync(caller, f, ct)).Value);
        var checkupsT = r.Run(p => p.Db.CheckupRecords.AsNoTracking().Where(x => x.FactoryId == f && x.ScheduledOn >= from && x.ScheduledOn <= to)
            .Select(x => new { x.Status, x.Result }).ToListAsync(ct));
        var refsT = r.Run(p => p.Db.HospitalReferrals.AsNoTracking().Where(x => x.FactoryId == f && x.CreatedAt >= start && x.CreatedAt < end).Select(x => new { x.Status, x.Urgency }).ToListAsync(ct));
        var occT = r.Run(p => p.Db.OccupationalIncidents.AsNoTracking().Where(o => o.FactoryId == f && o.OccurredAt >= start && o.OccurredAt < end)
            .Select(o => new { o.Kind, Dept = p.Db.Departments.Where(x => x.Id == o.DepartmentId).Select(x => x.Name).FirstOrDefault() }).ToListAsync(ct));
        var complaintsT = r.Run(p => p.Db.HealthcareComplaints.AsNoTracking().Where(c => c.FactoryId == f && c.CreatedAt >= start && c.CreatedAt < end).GroupBy(c => c.Kind).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct));
        // Sessions held and their attendance in one query (the sessions as a subquery instead of a fetched id list).
        var awarenessT = r.Run(p =>
        {
            var held = p.Db.AwarenessCampaigns.Where(c => c.FactoryId == f && c.SessionDate >= from && c.SessionDate <= to && c.Status == "HELD");
            return p.Db.Factories.AsNoTracking().Where(x => x.Id == f)
                .Select(x => new { Sessions = held.Count(), Attendance = p.Db.AwarenessParticipation.Count(a => held.Any(c => c.Id == a.CampaignId) && a.Attended) })
                .FirstOrDefaultAsync(ct);
        });
        await Task.WhenAll(visitsT, apptsT, emT, medsT, lowStockT, checkupsT, refsT, occT, complaintsT, awarenessT);
        var visits = visitsT.Result; var appts = apptsT.Result; var em = emT.Result; var meds = medsT.Result; var lowStock = lowStockT.Result;
        var checkups = checkupsT.Result; var refs = refsT.Result; var occ = occT.Result; var complaints = complaintsT.Result;
        var byDay = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(i => from.AddDays(i)).Select(day => new MedDayCount(day, visits.Count(v => LocalDate(v.ArrivedAt) == day))).ToList();
        var ack = em.Where(e => e.AcknowledgedAt is not null).Select(e => (e.AcknowledgedAt!.Value - e.ReportedAt).TotalMinutes).ToList();
        var sessions = awarenessT.Result?.Sessions ?? 0;
        var attendance = awarenessT.Result?.Attendance ?? 0;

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
            complaints.Sum(c => c.N), Counts(complaints.Select(c => (c.Key, c.N))), sessions, attendance));
    }

    // ── Access log ─────────────────────────────────────────────────────────

    public async Task<AccessResult<MedPage<MedAuditEntry>>> AuditAsync(AccessContext caller, Guid? factoryId, Guid? workerId, string? action, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedAuditEntry>>();
        var (p, size) = Paging(page, pageSize);
        var q = InScope(Db.MedicalAuditLog.AsNoTracking(), caller, factoryId);
        if (workerId is { } w) q = q.Where(a => a.WorkerId == w);
        if (Clean(action) is { } act) q = q.Where(a => a.Action.StartsWith(act.ToLowerInvariant()));
        var days = HistoryWindow.Of(from, to);
        if (days.From is { } since) q = q.Where(x => x.OccurredAt >= since);
        if (days.Before is { } before) q = q.Where(x => x.OccurredAt < before);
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
