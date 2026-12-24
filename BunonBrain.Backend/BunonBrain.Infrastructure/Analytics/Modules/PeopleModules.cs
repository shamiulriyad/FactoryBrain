using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Dtos.Analytics;
using BunonBrain.Application.Medical;
using BunonBrain.Application.Production;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Attendance;
using BunonBrain.Infrastructure.Medical;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Analytics.ModuleContext;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>Headcount, attendance and overtime.</summary>
internal sealed class PeopleModule : IAnalyticsModule
{
    private readonly ProductionOptions _options;
    public PeopleModule(ProductionOptions options) { _options = options; }

    public ModuleDefinition Definition { get; } = new("people", "People & attendance", "People & safety",
        "How many people work here, how reliably they are present, and where lateness and overtime build up.",
        new[] { Permissions.WorkersView, Permissions.AttendanceView }, new[] { ModuleFilters.Department, ModuleFilters.Line },
        new[] { new ModuleRecordKind("workers", "Workers", Permissions.WorkersView), new ModuleRecordKind("attendance", "Attendance days", Permissions.AttendanceView), new ModuleRecordKind("overtime", "Overtime requests", Permissions.OvertimeView) }, "/app/workers");

    private static IQueryable<WorkerProfile> Workers(BunonBrainDbContext db, ModuleContext c)
    {
        var q = new AttendanceSupport(db).Workers(c.Caller);
        if (c.FactoryId is { } f) q = q.Where(w => w.FactoryId == f);
        if (c.LineId is { } l) q = q.Where(w => w.LineId == l);
        if (c.Filter.DepartmentId is { } d) q = q.Where(w => w.DepartmentId == d);
        return q;
    }

    private static bool SeesOvertime(ModuleContext c) => c.Caller.HasAny(Permissions.OvertimeView, Permissions.AttendanceView);

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (attendance, workers) = (c.Caller.Has(Permissions.AttendanceView), c.Caller.Has(Permissions.WorkersView));
        var prev = c.Prev is { } p ? c.Base.For(p.From, p.To) : null;
        var r = c.Round();
        // Scheduled, present and late follow the attendance rules (shifts, holidays, leave) of the workforce page.
        var nowT = r.Run(db => attendance || SeesOvertime(c) ? new WorkforceAnalyticsService(db, _options).BuildAsync(c.On(db), ct, c.Headline, recordedDaysOnly: true) : Task.FromResult<WorkforceAnalyticsDto>(null!));
        var oldT = r.Run(db => prev is not null && (attendance || SeesOvertime(c)) ? new WorkforceAnalyticsService(db, _options).BuildAsync(prev.On(db), ct, true) : Task.FromResult<WorkforceAnalyticsDto>(null!));
        var peopleT = r.Run(async db => !workers ? new() : await Workers(db, c).OrderByDescending(w => w.JoinedOn).Select(w => new { w.Id, w.Status, w.JoinedOn, w.EmploymentType, w.Designation, Department = db.Departments.Where(d => d.Id == w.DepartmentId).Select(d => d.Name).FirstOrDefault() })
            .Take(RowCap).ToListAsync(ct));
        var leaversT = r.Run(async db =>
        {
            if (!workers) return new List<DateOnly>();
            var ids = Workers(db, c).Select(w => w.Id);
            var (a, b, x, y) = c.Bounds();
            return (await db.WorkerStatusHistory.AsNoTracking().Where(h => ids.Contains(h.WorkerId) && h.FromStatus == "Active" && h.ToStatus != "Active" && ((h.ChangedAt >= a && h.ChangedAt < b) || (h.ChangedAt >= x && h.ChangedAt < y)))
                .Select(h => h.ChangedAt).ToListAsync(ct)).Select(c.Local).ToList();
        });
        var lineDaysT = r.Run(async db => !attendance || c.Headline ? new() : await c.On(db).Sessions().Where(s => s.CheckInAt != null && s.LineId != null).GroupBy(s => new { s.LineId, s.WorkDate })
            .Select(g => new { g.Key.LineId, g.Key.WorkDate, Present = g.Count(), Late = g.Count(x => x.IsLate) }).ToListAsync(ct));
        var recentT = r.Run(async db => !attendance || c.Headline ? new() : (await c.Base.For(c.Today.AddDays(-120), c.Today).On(db).Sessions().Where(s => s.CheckInAt != null).GroupBy(s => s.WorkDate)
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => new ForecastActual(x.Key, x.N)).ToList());
        var linesT = r.Run(db => BunonBrain.Infrastructure.Production.ProductionScope.Lines(db, c.Caller, c.FactoryId).Select(l => new { l.Id, l.Name }).ToDictionaryAsync(l => l.Id, l => l.Name, ct));
        await Task.WhenAll(nowT, oldT, peopleT, leaversT, lineDaysT, recentT, linesT);

        var people = c.Capped(peopleT.Result, "workers");
        var active = people.Where(w => w.Status == "Active").ToList();
        var joined = people.Where(w => w.JoinedOn is not null).Select(w => w.JoinedOn!.Value).ToList();
        var (leftNow, leftOld) = (leaversT.Result.Count(c.InPeriod), leaversT.Result.Count(c.InPrev));
        var days = attendance ? nowT.Result.Daily.ToList() : new List<AttendanceDayRow>();
        var oldDays = attendance && oldT.Result is { } o ? o.Daily.ToList() : new List<AttendanceDayRow>();
        double Sum(IEnumerable<AttendanceDayRow> d, Func<AttendanceDayRow, int> f) => d.Sum(x => (double)f(x));

        var kpis = new List<ModuleKpi>();
        if (workers)
        {
            kpis.Add(ModuleKpi.Of("people.headcount", "Active workers", people.Count == 0 ? null : active.Count, "workers", "Worker profiles with status Active, now."));
        }
        var trendDays = days.Where(d => d.ScheduledStarted > 0 && d.ScheduledPresent > 0).ToList();
        if (attendance)
        {
            kpis.Add(ModuleKpi.Ratio("people.attendance", "Attendance", Sum(trendDays, d => d.ScheduledPresent), Sum(trendDays, d => d.ScheduledStarted), "Scheduled workers who checked in ÷ workers whose shift had started × 100, over days with attendance records; holidays and approved leave left out.",
                Sum(oldDays.Where(d => d.ScheduledPresent > 0), d => d.ScheduledPresent), Sum(oldDays.Where(d => d.ScheduledPresent > 0), d => d.ScheduledStarted), ModuleKpi.Up,
                days.Count(d => d.ScheduledStarted > 0 && d.ScheduledPresent == 0) is > 0 and var none ? $"{none} scheduled days have no attendance record at all and are left out." : null));
            kpis.Add(ModuleKpi.Ratio("people.late", "Late arrivals", Sum(days, d => d.Late), Sum(days, d => d.Present), "Late check-ins ÷ all check-ins × 100 (after the shift's grace time).", Sum(oldDays, d => d.Late), Sum(oldDays, d => d.Present), ModuleKpi.Down));
        }
        if (SeesOvertime(c))
            kpis.Add(ModuleKpi.Of("people.overtime", "Approved overtime", nowT.Result.Overtime.Requests == 0 ? null : Math.Round(nowT.Result.Overtime.ApprovedMinutes / 60.0, 1), "hours", "Approved overtime minutes of the period ÷ 60.",
                oldT.Result is { } ot && ot.Overtime.Requests > 0 ? Math.Round(ot.Overtime.ApprovedMinutes / 60.0, 1) : null, note: $"{nowT.Result.Overtime.Requests} requests, {nowT.Result.Overtime.Pending} pending"));

        if (workers)
        {
            kpis.Add(ModuleKpi.Of("people.joined", "Joined", people.Count == 0 ? null : joined.Count(c.InPeriod), "workers", "Workers whose joining date is in the period.", c.Before(joined.Count(c.InPrev), true)));
            kpis.Add(ModuleKpi.Of("people.left", "Left", people.Count == 0 ? null : leftNow, "workers", "Workers whose status changed from Active to another status in the period.", c.Before(leftOld, true), ModuleKpi.Down));
        }

        var present = days.Concat(oldDays).Where(d => d.Present > 0).GroupBy(d => d.Date).ToDictionary(g => g.Key, g => (double)g.First().Present);
        var trend = attendance
            ? c.Trend("people-present", c.Grain == Grains.Day ? "Workers present per day" : "Worker days present", c.Grain == Grains.Day ? "workers" : "worker days", "Workers who checked in. A gap means no attendance was recorded, not that nobody came.", "Present", present, zero: false, average: true)
            : c.Count("people-joined", "Workers joining", "workers", "Workers by joining date.", "Joined", joined);
        if (attendance) c.Uneven(present.Keys.Count(c.InPeriod), present.Keys.Count(c.InPrev), "attendance records");
        if (attendance) c.Stopped(present.Keys, "attendance record", "Those days are left out, not counted as absence.");
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var charts = new List<ModuleChart> { trend };
        var tables = new List<ModuleTable>();
        if (attendance)
        {
            charts.Add(c.Breakdown("people-rate", "Scheduled workers: present or absent", "worker days", "Workers whose shift had started, by whether they checked in, on days with attendance records.",
                trendDays.SelectMany(d => new[] { (d.Date, "present", (double)d.ScheduledPresent), (d.Date, "absent", (double)(d.ScheduledStarted - d.ScheduledPresent)) }), k => k == "present" ? "Present" : "Absent"));
            var lineDays = lineDaysT.Result;
            var cells = lineDays.GroupBy(x => (x.LineId, Day: ((int)x.WorkDate.DayOfWeek).ToString())).ToDictionary(g => g.Key, g => AnalyticsMath.Pct(g.Sum(x => x.Late), g.Sum(x => x.Present)));
            charts.Add(Heat("people-late", "Late arrivals by line and weekday", "%", "Late check-ins ÷ check-ins per line and weekday × 100. An empty cell has no check-ins.",
                lineDays.Select(x => x.LineId!).Distinct().Select(x => (x, linesT.Result.GetValueOrDefault(x, x))).OrderBy(x => x.Item2).ToList(), Weekdays, (l, d) => cells.GetValueOrDefault((l, d))));
            var groups = nowT.Result.ByDepartment.Where(g => g.ScheduledStarted > 0).ToList();
            charts.Add(Bars("people-departments-rate", "Attendance by department", "%", "Scheduled workers who checked in ÷ workers whose shift had started × 100, per department, over days with attendance records.", groups.Where(g => g.RatePct is not null).Select(g => (g.Key, g.Label, g.RatePct!.Value)), ModuleFilters.Department));
            tables.Add(new("lines", "Attendance by line", new[] { "Line", "Workers", "Scheduled days", "Present days", "Attendance %", "Late", "Left early" },
                nowT.Result.ByLine.Select(g => Cells(g.Label, g.Workers, g.ScheduledStarted, g.ScheduledPresent, g.RatePct, g.Late, g.EarlyDeparture)).ToList()));
        }
        if (SeesOvertime(c) && nowT.Result.OvertimeDaily.Count > 0)
            charts.Add(c.Breakdown("people-overtime", "Overtime: approved and worked", "hours", "Approved and actually worked overtime hours by work date. Compare the two; don't add them.",
                nowT.Result.OvertimeDaily.SelectMany(d => new[] { (d.Date, "approved", d.ApprovedMinutes / 60.0), (d.Date, "actual", d.ActualMinutes / 60.0) }), k => k == "approved" ? "Approved" : "Worked", ChartTypes.Line));
        if (workers)
        {
            double Years(DateOnly d) => (c.Today.DayNumber - d.DayNumber) / 365.25;
            var bands = new (string Label, Func<double, bool> In)[] { ("Under 6 months", y => y < 0.5), ("6–12 months", y => y is >= 0.5 and < 1), ("1–2 years", y => y is >= 1 and < 2), ("2–5 years", y => y is >= 2 and < 5), ("Over 5 years", y => y >= 5) };
            charts.Add(Bars("people-departments", "Active workers by department", "workers", "Active workers per department.", Names(active.Select(w => w.Department))));
            charts.Add(Bars("people-designations", "Active workers by designation", "workers", "Active workers per designation.", Names(active.Select(w => w.Designation))));
            charts.Add(Bars("people-tenure", "How long people have worked here", "workers", "Active workers by the time since their joining date.", bands.Select(b => (b.Label, b.Label, (double)active.Count(w => w.JoinedOn is { } d && b.In(Years(d))))), type: ChartTypes.Column, sort: false));
            charts.Add(Donut("people-employment", "Employment type", "workers", "Active workers by employment type.", Tally(active.Select(w => w.EmploymentType))));
        }
        var forecast = attendance ? ForecastRules.Build("Workers present in the coming working days", "workers", recentT.Result, c.Today) : null;
        var limits = new List<string>();
        if (workers && leftNow + leftOld == 0) limits.Add("No worker has a recorded change from Active to another status in these days, so turnover reads zero. It is only as good as the status changes entered.");
        if (attendance) limits.Add("Days without any attendance record aren't counted as absence.");
        return new ModuleResult(kpis, charts, tables, forecast, limits);
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        var db = c.Db;
        if (kind == "workers" && c.Caller.Has(Permissions.WorkersView))
        {
            var q = Workers(db, c);
            var total = await q.CountAsync(c.Ct);
            var rows = await q.OrderBy(w => w.WorkerCode).ThenBy(w => w.Id).Skip((page - 1) * size).Take(size)
                .Select(w => new { w.Id, w.WorkerCode, w.FullName, w.Designation, Department = db.Departments.Where(d => d.Id == w.DepartmentId).Select(d => d.Name).FirstOrDefault(), Line = db.ProductionLines.Where(l => l.Id == w.LineId).Select(l => l.Name).FirstOrDefault(), w.JoinedOn, w.Status }).ToListAsync(c.Ct);
            return new ModuleRecordsDto(kind, "Workers", new[] { "Code", "Name", "Designation", "Department", "Line", "Joined", "Status" },
                rows.Select(w => new ModuleRecord(Cells(w.WorkerCode, w.FullName, w.Designation, w.Department, w.Line, w.JoinedOn, w.Status), $"/app/workers/{w.Id}")).ToList(), page, size, total);
        }
        if (kind == "attendance" && c.Caller.Has(Permissions.AttendanceView))
        {
            var q = c.Base.Sessions();
            var total = await q.CountAsync(c.Ct);
            var rows = await q.OrderByDescending(s => s.WorkDate).ThenBy(s => s.Id).Skip((page - 1) * size).Take(size)
                .Select(s => new { s.WorkDate, Worker = db.Workers.Where(w => w.Id == s.WorkerId).Select(w => new { w.WorkerCode, w.FullName }).FirstOrDefault(), Line = db.ProductionLines.Where(l => l.Id == s.LineId).Select(l => l.Name).FirstOrDefault(),
                    s.CheckInAt, s.CheckOutAt, s.LateMinutes, s.NetWorkingMinutes, s.Status }).ToListAsync(c.Ct);
            return new ModuleRecordsDto(kind, "Attendance days", new[] { "Date", "Worker", "Name", "Line", "Check-in", "Check-out", "Late min", "Net minutes", "Status" },
                rows.Select(s => new ModuleRecord(Cells(s.WorkDate, s.Worker?.WorkerCode, s.Worker?.FullName, s.Line, s.CheckInAt, s.CheckOutAt, s.LateMinutes, s.NetWorkingMinutes, s.Status), "/app/attendance/records")).ToList(), page, size, total);
        }
        if (kind != "overtime" || !SeesOvertime(c)) return null;
        var o = c.Base.Overtime();
        var count = await o.CountAsync(c.Ct);
        var items = await o.OrderByDescending(x => x.WorkDate).ThenBy(x => x.Id).Skip((page - 1) * size).Take(size)
            .Select(x => new { x.WorkDate, Worker = db.Workers.Where(w => w.Id == x.WorkerId).Select(w => new { w.WorkerCode, w.FullName }).FirstOrDefault(), x.RequestedMinutes, x.ApprovedMinutes, x.ActualMinutes, x.Status }).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Overtime requests", new[] { "Date", "Worker", "Name", "Requested min", "Approved min", "Worked min", "Status" },
            items.Select(x => new ModuleRecord(Cells(x.WorkDate, x.Worker?.WorkerCode, x.Worker?.FullName, x.RequestedMinutes, x.ApprovedMinutes, x.ActualMinutes, Words(x.Status)), "/app/attendance/overtime")).ToList(), page, size, count);
    }
}

/// <summary>
/// Clinic activity as anonymous totals. Groups under <see cref="MedicalRules.SuppressBelow"/> are folded away, there
/// is no department or line filter to narrow a group with, and there is no list of records.
/// </summary>
internal sealed class MedicalModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("medical", "Medical centre", "People & safety",
        "How busy the medical centre is and how quickly it responds. Totals only, never a person.",
        new[] { Permissions.MedicalReportsAggregate }, Array.Empty<string>(), Array.Empty<ModuleRecordKind>(), "/app/medical");

    private static IEnumerable<(string Key, string Label, double Value)> Safe(IEnumerable<string?> keys) =>
        MedicalRules.Suppress(keys.GroupBy(k => string.IsNullOrWhiteSpace(k) ? "Not recorded" : k).Select(g => (g.Key, g.Count()))).Select(g => (g.Key, g.Key.StartsWith("Other (") ? g.Key : Words(g.Key), (double)g.Count));

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (a, b, p, q) = c.Bounds();
        var (from, to) = (c.From, c.To);
        var (pf, pt) = c.PrevOrNever;
        var r = c.Round();
        var visitsT = r.Run(db => MedicalCore.InScope(db.MedicalVisits.AsNoTracking(), c.Caller, c.FactoryId).Where(v => v.Status != "CANCELLED" && ((v.ArrivedAt >= a && v.ArrivedAt < b) || (v.ArrivedAt >= p && v.ArrivedAt < q)))
            .OrderByDescending(v => v.ArrivedAt).Select(v => new { v.ArrivedAt, v.VisitType, v.Outcome, v.ConsultationStartedAt }).Take(RowCap).ToListAsync(ct));
        var emergenciesT = r.Run(db => MedicalCore.InScope(db.EmergencyIncidents.AsNoTracking(), c.Caller, c.FactoryId).Where(e => e.Status != "CANCELLED" && ((e.ReportedAt >= a && e.ReportedAt < b) || (e.ReportedAt >= p && e.ReportedAt < q)))
            .OrderByDescending(e => e.ReportedAt).Select(e => new { e.ReportedAt, e.AcknowledgedAt, e.EmergencyType }).Take(RowCap).ToListAsync(ct));
        var occupationalT = r.Run(db => MedicalCore.InScope(db.OccupationalIncidents.AsNoTracking(), c.Caller, c.FactoryId).Where(o => (o.OccurredAt >= a && o.OccurredAt < b) || (o.OccurredAt >= p && o.OccurredAt < q))
            .OrderByDescending(o => o.OccurredAt).Select(o => new { o.OccurredAt, o.Kind, o.LostDays }).Take(RowCap).ToListAsync(ct));
        var checkupsT = r.Run(db => MedicalCore.InScope(db.CheckupRecords.AsNoTracking(), c.Caller, c.FactoryId).Where(x => (x.ScheduledOn >= @from && x.ScheduledOn <= to) || (x.ScheduledOn >= pf && x.ScheduledOn <= pt))
            .OrderByDescending(x => x.ScheduledOn).Select(x => new { x.ScheduledOn, x.Status }).Take(RowCap).ToListAsync(ct));
        var referralsT = r.Run(db => MedicalCore.InScope(db.HospitalReferrals.AsNoTracking(), c.Caller, c.FactoryId).Where(x => (x.CreatedAt >= a && x.CreatedAt < b) || (x.CreatedAt >= p && x.CreatedAt < q)).Select(x => x.CreatedAt).ToListAsync(ct));
        var stockT = r.Run(async db =>
        {
            var day = c.Today;
            var soon = day.AddDays(60);
            var meds = MedicalCore.InScope(db.Medicines.AsNoTracking(), c.Caller, c.FactoryId).Where(m => m.IsActive);
            var low = await meds.CountAsync(m => (db.MedicineBatches.Where(x => x.MedicineId == m.Id && x.ExpiryDate >= day).Sum(x => (decimal?)x.QuantityOnHand) ?? 0) <= m.MinimumStock, ct);
            var expiring = await MedicalCore.InScope(db.MedicineBatches.AsNoTracking(), c.Caller, c.FactoryId).CountAsync(x => x.QuantityOnHand > 0 && x.ExpiryDate <= soon, ct);
            return (Any: await meds.AnyAsync(ct), Low: low, Expiring: expiring);
        });
        await Task.WhenAll(visitsT, emergenciesT, occupationalT, checkupsT, referralsT, stockT);

        var visits = c.Capped(visitsT.Result, "visits").Select(v => (v, Day: c.Local(v.ArrivedAt))).ToList();
        var now = visits.Where(x => c.InPeriod(x.Day)).Select(x => x.v).ToList();
        var old = visits.Where(x => c.InPrev(x.Day)).Select(x => x.v).ToList();
        var em = c.Capped(emergenciesT.Result, "emergencies");
        var emNow = em.Where(e => c.InPeriod(c.Local(e.ReportedAt))).ToList();
        var emOld = em.Where(e => c.InPrev(c.Local(e.ReportedAt))).ToList();
        var occ = c.Capped(occupationalT.Result, "incidents").Where(o => c.InPeriod(c.Local(o.OccurredAt))).ToList();
        var occOld = occupationalT.Result.Count(o => c.InPrev(c.Local(o.OccurredAt)));
        var checks = c.Capped(checkupsT.Result, "check-ups").Where(x => c.InPeriod(x.ScheduledOn)).ToList();
        var checksOld = checkupsT.Result.Where(x => c.InPrev(x.ScheduledOn)).ToList();
        // A median over one or two people would be that person's own time.
        double? Minutes(IEnumerable<TimeSpan> spans) { var l = spans.Where(s => s >= TimeSpan.Zero).Select(s => s.TotalMinutes).ToList(); return l.Count < MedicalRules.SuppressBelow ? null : ModuleMath.Median(l); }
        var few = $"Shown from {MedicalRules.SuppressBelow} cases.";

        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("medical.visits", "Clinic visits", now.Count, "visits", "Visits registered in the period, without cancelled ones.", c.Before(old.Count, old.Count > 0)),
            ModuleKpi.Of("medical.waiting", "Time to consultation", Minutes(now.Where(v => v.ConsultationStartedAt is not null).Select(v => v.ConsultationStartedAt!.Value - v.ArrivedAt)), "minutes", "Median time from arrival to the start of the consultation.",
                Minutes(old.Where(v => v.ConsultationStartedAt is not null).Select(v => v.ConsultationStartedAt!.Value - v.ArrivedAt)), ModuleKpi.Down, MetricKinds.Derived, few),
            ModuleKpi.Of("medical.emergencies", "Emergencies", emNow.Count, "emergencies", "Emergencies reported in the period, without cancelled ones.", c.Before(emOld.Count, emOld.Count > 0), ModuleKpi.Down),
            ModuleKpi.Of("medical.response", "Emergency response", Minutes(emNow.Where(e => e.AcknowledgedAt is not null).Select(e => e.AcknowledgedAt!.Value - e.ReportedAt)), "minutes", "Median time from the report of an emergency to its acknowledgement.",
                Minutes(emOld.Where(e => e.AcknowledgedAt is not null).Select(e => e.AcknowledgedAt!.Value - e.ReportedAt)), ModuleKpi.Down, MetricKinds.Derived, few),
            ModuleKpi.Of("medical.occupational", "Work-related incidents", occ.Count, "incidents", "Occupational health incidents that happened in the period.", c.Before(occOld, occOld > 0), ModuleKpi.Down),
            ModuleKpi.Ratio("medical.checkups", "Check-ups done", checks.Count(x => x.Status is "MEASURED" or "REVIEWED"), checks.Count, "Check-ups measured or reviewed ÷ check-ups scheduled in the period × 100.", checksOld.Count(x => x.Status is "MEASURED" or "REVIEWED"), checksOld.Count, ModuleKpi.Up),
            ModuleKpi.Of("medical.referrals", "Hospital referrals", referralsT.Result.Count(t => c.InPeriod(c.Local(t))), "referrals", "Referrals created in the period.", c.Before(referralsT.Result.Count(t => c.InPrev(c.Local(t))), referralsT.Result.Any(t => c.InPrev(c.Local(t))))),
            ModuleKpi.Of("medical.stock", "Medicines at or below minimum", stockT.Result.Any ? stockT.Result.Low : null, "medicines", "Active medicines whose unexpired stock is at or below their minimum, now.", better: ModuleKpi.Down, note: $"{stockT.Result.Expiring} batches expired or expiring in 60 days"),
        };
        var trend = c.Trend("medical-visits", "Clinic visits over time", "visits", "Visits by the day of arrival, without cancelled ones.", "Visits", visits.GroupBy(x => x.Day).ToDictionary(g => g.Key, g => (double)g.Count()), type: ChartTypes.Column);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });
        var note = $"Groups under {MedicalRules.SuppressBelow} are folded together or left out, so nobody can be singled out.";
        var charts = new List<ModuleChart>
        {
            trend,
            Donut("medical-types", "Why people come", "visits", "Visits by type.", Safe(now.Select(v => v.VisitType)), note),
            Bars("medical-outcomes", "How visits end", "visits", "Completed visits by outcome.", Safe(now.Where(v => v.Outcome != null).Select(v => v.Outcome)), note: note),
            Bars("medical-emergencies", "Emergencies by type", "emergencies", "Emergencies of the period by type.", Safe(emNow.Select(e => e.EmergencyType)), note: note),
            Bars("medical-occupational", "Work-related incidents by kind", "incidents", "Occupational incidents of the period by kind.", Safe(occ.Select(o => o.Kind)), note: note),
        };
        return new ModuleResult(kpis, charts, null, null, new[]
        {
            "Only anonymous totals are shown; there is no list of visits, diagnoses or people, and no department or line filter.",
            note,
        });
    }

    public Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size) => Task.FromResult<ModuleRecordsDto?>(null);
}
