using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Monitoring;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Analytics.ModuleContext;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>Monitoring alerts, camera events and device connections.</summary>
internal sealed class MonitoringModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("monitoring", "Monitoring & alerts", "Control",
        "Which alerts come up, when, how fast people respond, and whether the devices are online.",
        new[] { Permissions.MonitoringView }, new[] { ModuleFilters.Line, ModuleFilters.Source },
        new[] { new ModuleRecordKind("alerts", "Alerts") }, "/app/monitoring/alerts");

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (a, b, p, q) = c.Bounds();
        var offset = c.Base.Zone.GetUtcOffset(a).TotalMinutes;
        var r = c.Round();
        var alertsT = r.Run(db => c.On(db).Alerts().Where(x => (x.FirstOccurredAt >= a && x.FirstOccurredAt < b) || (x.FirstOccurredAt >= p && x.FirstOccurredAt < q)).OrderByDescending(x => x.FirstOccurredAt)
            .Select(x => new { x.FirstOccurredAt, x.AlertType, x.Severity, x.Status, x.OccurrenceCount, x.AcknowledgedAt, x.ResolvedAt, x.LineId, Line = db.ProductionLines.Where(l => l.Id == x.LineId).Select(l => l.Name).FirstOrDefault() }).Take(RowCap).ToListAsync(ct));
        var openT = r.Run(db => c.On(db).Alerts().CountAsync(x => AlertStatuses.Active.Contains(x.Status), ct));
        // Events can be many: the database groups them by local day and type.
        var eventsT = r.Run(async db => c.Headline ? new() : (await c.On(db).Events().Select(x => new { T = x.OccurredAt.AddMinutes(offset), x.EventType }).GroupBy(x => new { x.T.Year, x.T.Month, x.T.Day, x.EventType })
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (Day: new DateOnly(x.Key.Year, x.Key.Month, x.Key.Day), x.Key.EventType, N: (double)x.N)).ToList());
        var devicesT = r.Run(db => c.On(db).Devices().GroupBy(d => new { d.Category, d.ConnectionStatus }).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct));
        await Task.WhenAll(alertsT, openT, eventsT, devicesT);

        var all = c.Capped(alertsT.Result, "alerts").Select(x => (x, Day: c.Local(x.FirstOccurredAt))).ToList();
        var now = all.Where(x => c.InPeriod(x.Day)).Select(x => x.x).ToList();
        var old = all.Where(x => c.InPrev(x.Day)).Select(x => x.x).ToList();
        var devices = devicesT.Result;
        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("monitoring.alerts", "Alerts raised", now.Count, "alerts", "Alerts first raised in the period.", c.Before(old.Count, old.Count > 0), ModuleKpi.Down, note: $"{now.Sum(x => (double)x.OccurrenceCount):N0} occurrences with repeats"),
            ModuleKpi.Of("monitoring.open", "Open alerts", openT.Result, "alerts", "Alerts still open, acknowledged or escalated, now.", better: ModuleKpi.Down),
            Duration("monitoring.ack", "Time to acknowledge", "Median time from the first occurrence to the acknowledgement.", now.Where(x => x.AcknowledgedAt is not null).Select(x => x.AcknowledgedAt!.Value - x.FirstOccurredAt), old.Where(x => x.AcknowledgedAt is not null).Select(x => x.AcknowledgedAt!.Value - x.FirstOccurredAt),
                $"{now.Count(x => x.AcknowledgedAt is not null)} of {now.Count} acknowledged"),
            Duration("monitoring.resolve", "Time to resolve", "Median time from the first occurrence to the resolution.", now.Where(x => x.ResolvedAt is not null).Select(x => x.ResolvedAt!.Value - x.FirstOccurredAt), old.Where(x => x.ResolvedAt is not null).Select(x => x.ResolvedAt!.Value - x.FirstOccurredAt),
                $"{now.Count(x => x.ResolvedAt is not null)} of {now.Count} resolved"),
            ModuleKpi.Ratio("monitoring.online", "Devices online", devices.Where(d => d.Key.ConnectionStatus == "Online").Sum(d => d.N), devices.Sum(d => d.N), "Devices with connection status Online ÷ all devices in use × 100, now.", better: ModuleKpi.Up,
                note: devices.Count == 0 ? "No devices of this source." : $"{devices.Where(d => d.Key.ConnectionStatus == "Unknown").Sum(d => d.N)} never connected"),
        };
        var trend = c.Breakdown("monitoring-alerts", "Alerts over time", "alerts", "Alerts by the day they were first raised and their severity.", now.Select(x => (c.Local(x.FirstOccurredAt), x.Severity, 1.0)), Words);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });
        var states = devices.Select(d => d.Key.ConnectionStatus).Distinct().Select(s => new ModuleSeries(s, Words(s))).ToList();
        var charts = new List<ModuleChart>
        {
            trend,
            Pareto("monitoring-types", "Most frequent alerts", "alerts", "Alerts of the period by type, with the running share.", Tally(now.Select(x => x.AlertType))),
            c.WeekHours("monitoring-hours", "When alerts happen", "alerts", "Alerts by weekday and hour of factory time.", now.Select(x => (c.Local(x.FirstOccurredAt).DayOfWeek, c.LocalHour(x.FirstOccurredAt), 1.0))),
            Bars("monitoring-lines", "Alerts by line", "alerts", "Alerts per line.", now.GroupBy(x => x.LineId).Select(g => (g.Key ?? "", g.First().Line ?? g.Key ?? "No line", (double)g.Count()))),
            Donut("monitoring-status", "Alerts by status", "alerts", "Alerts of the period by their status now.", Tally(now.Select(x => x.Status))),
            c.Breakdown("monitoring-events", "Monitoring events", "events", "Events received from cameras and devices by day and type. An event is an observation; only some raise an alert.", eventsT.Result, Words),
            StackedBy("monitoring-devices", "Devices by connection", "devices", "Devices in use per category and their connection status now.", states,
                devices.GroupBy(d => d.Key.Category).OrderByDescending(g => g.Sum(x => x.N)).Select(g => (g.Key, Words(g.Key), (IReadOnlyDictionary<string, double?>)states.ToDictionary(s => s.Key, s => (double?)g.Where(x => x.Key.ConnectionStatus == s.Key).Sum(x => x.N))))),
        };
        var limits = new List<string> { "Real and simulated records are never mixed: the source filter chooses one." };
        if (now.Count > 0 && now.All(x => x.AcknowledgedAt is null)) limits.Add("Nobody acknowledged an alert in this period, so response times can't be calculated.");
        return new ModuleResult(kpis, charts, null, null, limits);
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind != "alerts") return null;
        var (a, b, _, _) = c.Bounds();
        var q = c.Base.Alerts().Where(x => x.FirstOccurredAt >= a && x.FirstOccurredAt < b);
        var total = await q.CountAsync(c.Ct);
        var rows = await q.OrderByDescending(x => x.FirstOccurredAt).ThenBy(x => x.Id).Skip((page - 1) * size).Take(size)
            .Select(x => new { x.Number, x.FirstOccurredAt, x.AlertType, x.Severity, x.Title, x.OccurrenceCount, x.Status, x.AcknowledgedAt, x.ResolvedAt }).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Alerts", new[] { "Number", "First raised", "Type", "Severity", "Title", "Times", "Status", "Acknowledged", "Resolved" },
            rows.Select(x => new ModuleRecord(Cells(x.Number, x.FirstOccurredAt, Words(x.AlertType), Words(x.Severity), x.Title, x.OccurrenceCount, Words(x.Status), x.AcknowledgedAt, x.ResolvedAt), "/app/monitoring/alerts")).ToList(), page, size, total);
    }
}

/// <summary>Suggestions, approvals and the use of the AI features that already exist. Counts and times only; nothing here calls an AI.</summary>
internal sealed class AutomationModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("automation", "Approvals & AI usage", "Control",
        "What the agents suggest, how fast people decide, and how reliably the AI features run.",
        new[] { Permissions.ApprovalsView, Permissions.ExcelAiView, Permissions.DocumentsControl }, Array.Empty<string>(),
        new[] { new ModuleRecordKind("approvals", "Approvals", Permissions.ApprovalsView) }, "/app/approvals");

    private static IQueryable<ApprovalRequest> Approvals(BunonBrainDbContext db, ModuleContext c)
    {
        var q = OpsScope.Approvals(db, c.Caller);
        return c.FactoryId is { } f ? q.Where(a => a.FactoryId == f) : q;
    }

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (a, b, p, q) = c.Bounds();
        var (ua, ub, up, uq) = c.BoundsUtc();
        var caller = c.Caller;
        var (approvals, excel, usage, insights) = (caller.Has(Permissions.ApprovalsView), caller.Has(Permissions.ExcelAiView), caller.Has(Permissions.DocumentsControl), caller.Has(Permissions.KnowledgeView));
        var ids = caller.FactoryIds.ToList();
        var r = c.Round();
        var approvalsT = r.Run(async db => !approvals ? new() : await Approvals(db, c).Where(x => (x.CreatedAt >= ua && x.CreatedAt < ub) || (x.CreatedAt >= up && x.CreatedAt < uq))
            .OrderByDescending(x => x.CreatedAt).Select(x => new { x.CreatedAt, x.DecidedAt, x.Stage, x.RiskTier }).Take(RowCap).ToListAsync(ct));
        var pendingT = r.Run(async db => !approvals ? 0 : await Approvals(db, c).CountAsync(x => x.Stage == Stage.PendingApproval, ct));
        var insightsT = r.Run(async db =>
        {
            if (!insights) return new();
            var i = OpsScope.Insights(db, caller);
            if (c.FactoryId is { } f) i = i.Where(x => x.FactoryId == f);
            return await i.Where(x => (x.CreatedAt >= ua && x.CreatedAt < ub) || (x.CreatedAt >= up && x.CreatedAt < uq)).OrderByDescending(x => x.CreatedAt).Select(x => new { x.CreatedAt, x.AgentLabel, x.Stage }).Take(RowCap).ToListAsync(ct);
        });
        var runsT = r.Run(async db =>
        {
            if (!excel) return new();
            var x = db.ExcelAiRuns.AsNoTracking().Where(v => (v.StartedAt >= a && v.StartedAt < b) || (v.StartedAt >= p && v.StartedAt < q));
            if (c.FactoryId is { } f) x = x.Where(v => v.FactoryId == f);
            if (!caller.IsPlatform) x = x.Where(v => ids.Contains(v.FactoryId));
            // Another person's runs need the permission the Excel AI page asks for.
            if (!caller.Has(Permissions.ExcelAiViewAllSessions)) { var me = caller.UserId; x = x.Where(v => v.UserId == me); }
            return await x.OrderByDescending(v => v.StartedAt).Select(v => new { v.StartedAt, v.EndedAt, v.Status, v.ErrorCode }).Take(RowCap).ToListAsync(ct);
        });
        var usageT = r.Run(async db =>
        {
            if (!usage) return new();
            var x = db.AiApiUsage.AsNoTracking().Where(v => (v.OccurredAt >= a && v.OccurredAt < b) || (v.OccurredAt >= p && v.OccurredAt < q));
            if (c.FactoryId is { } f) x = x.Where(v => v.FactoryId == f);
            if (!caller.IsPlatform) x = x.Where(v => v.FactoryId != null && ids.Contains(v.FactoryId.Value));
            return await x.OrderByDescending(v => v.OccurredAt).Select(v => new { v.OccurredAt, v.Purpose, v.Outcome, v.DurationMs, Tokens = (long)(v.InputTokens ?? 0) + (v.OutputTokens ?? 0) }).Take(RowCap).ToListAsync(ct);
        });
        await Task.WhenAll(approvalsT, pendingT, insightsT, runsT, usageT);

        var ap = c.Capped(approvalsT.Result, "approval requests").Select(x => (x, Day: c.Local(x.CreatedAt))).ToList();
        var apNow = ap.Where(x => c.InPeriod(x.Day)).Select(x => x.x).ToList();
        var apOld = ap.Where(x => c.InPrev(x.Day)).Select(x => x.x).ToList();
        var ins = c.Capped(insightsT.Result, "insights").Select(x => (x, Day: c.Local(x.CreatedAt))).ToList();
        var insNow = ins.Where(x => c.InPeriod(x.Day)).ToList();
        var runs = c.Capped(runsT.Result, "Excel AI runs").Where(x => c.InPeriod(c.Local(x.StartedAt))).ToList();
        var runsOld = runsT.Result.Where(x => c.InPrev(c.Local(x.StartedAt))).ToList();
        var calls = c.Capped(usageT.Result, "AI calls");
        var callsNow = calls.Where(x => c.InPeriod(c.Local(x.OccurredAt))).ToList();
        var callsOld = calls.Where(x => c.InPrev(c.Local(x.OccurredAt))).ToList();
        bool Refused(Stage s) => s == Stage.Rejected;

        var kpis = new List<ModuleKpi>();
        if (approvals)
        {
            kpis.Add(ModuleKpi.Of("automation.requests", "Approval requests", apNow.Count, "requests", "Approval requests created in the period.", c.Before(apOld.Count, apOld.Count > 0), note: $"{pendingT.Result} waiting now"));
            kpis.Add(Duration("automation.decision", "Decision time", "Median time from the request to its decision.", apNow.Where(x => x.DecidedAt is not null).Select(x => x.DecidedAt!.Value - x.CreatedAt), apOld.Where(x => x.DecidedAt is not null).Select(x => x.DecidedAt!.Value - x.CreatedAt)));
            kpis.Add(ModuleKpi.Ratio("automation.approved", "Approved", apNow.Count(x => x.DecidedAt is not null && !Refused(x.Stage)), apNow.Count(x => x.DecidedAt is not null), "Approved ÷ decided requests created in the period × 100.",
                apOld.Count(x => x.DecidedAt is not null && !Refused(x.Stage)), apOld.Count(x => x.DecidedAt is not null)));
        }
        if (insights) kpis.Add(ModuleKpi.Of("automation.insights", "Suggestions", insNow.Count, "suggestions", "Suggestions the agents recorded in the period.", c.Before(ins.Count - insNow.Count, ins.Count > insNow.Count)));
        if (excel)
            kpis.Add(ModuleKpi.Ratio("automation.excel", "Excel AI runs that succeeded", runs.Count(x => x.Status == "SUCCEEDED"), runs.Count, "Succeeded ÷ all Excel AI runs started in the period × 100.", runsOld.Count(x => x.Status == "SUCCEEDED"), runsOld.Count, ModuleKpi.Up,
                caller.Has(Permissions.ExcelAiViewAllSessions) ? null : "Your own runs only."));
        if (usage)
        {
            kpis.Add(ModuleKpi.Of("automation.calls", "AI service calls", callsNow.Count, "calls", "Logged calls of the existing AI features (documents, camera, Excel AI) in the period.", c.Before(callsOld.Count, callsOld.Count > 0), note: $"{callsNow.Sum(x => x.Tokens):N0} tokens"));
            kpis.Add(ModuleKpi.Ratio("automation.failed", "Failed AI calls", callsNow.Count(x => x.Outcome != "ok"), callsNow.Count, "Calls whose outcome isn't ok ÷ all logged calls × 100.", callsOld.Count(x => x.Outcome != "ok"), callsOld.Count, ModuleKpi.Down));
        }
        var trend = approvals ? c.Trend("automation-requests", "Approval requests over time", "requests", "Approval requests by the day they were created.", "Requests", ap.GroupBy(x => x.Day).ToDictionary(g => g.Key, g => (double)g.Count()), type: ChartTypes.Column)
            : usage ? c.Trend("automation-calls-trend", "AI service calls over time", "calls", "Logged AI calls by day.", "Calls", calls.GroupBy(x => c.Local(x.OccurredAt)).ToDictionary(g => g.Key, g => (double)g.Count()), type: ChartTypes.Column)
            : c.Trend("automation-excel-trend", "Excel AI runs over time", "runs", "Excel AI runs by the day they started.", "Runs", runsT.Result.GroupBy(x => c.Local(x.StartedAt)).ToDictionary(g => g.Key, g => (double)g.Count()), type: ChartTypes.Column);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var charts = new List<ModuleChart> { trend };
        if (approvals)
        {
            charts.Add(Donut("automation-stages", "Where requests stand", "requests", "Requests of the period by their stage now.", Tally(apNow.Select(x => x.Stage.ToString()))));
            charts.Add(Donut("automation-risk", "Requests by risk", "requests", "Requests of the period by risk tier.", Tally(apNow.Select(x => x.RiskTier.ToString()))));
        }
        if (insights) charts.Add(Bars("automation-agents", "Suggestions by agent", "suggestions", "Suggestions of the period per agent.", Names(insNow.Select(x => x.x.AgentLabel))));
        if (usage && callsNow.Count > 0)
        {
            charts.Add(c.Breakdown("automation-calls", "AI calls by feature", "calls", "Logged AI calls by day and feature.", callsNow.Select(x => (c.Local(x.OccurredAt), x.Purpose, 1.0)), k => Words(k.Replace('.', '_'))));
            charts.Add(Donut("automation-outcomes", "How AI calls end", "calls", "Logged AI calls by outcome.", Tally(callsNow.Select(x => x.Outcome))));
            charts.Add(Bars("automation-duration", "Waiting time per AI call", "seconds", "Median duration of successful calls per feature.", callsNow.Where(x => x.Outcome == "ok").GroupBy(x => x.Purpose).Select(g => (g.Key, Words(g.Key.Replace('.', '_')), (ModuleMath.Median(g.Select(x => x.DurationMs / 1000.0)) ?? 0)))));
        }
        if (excel && runs.Count > 0) charts.Add(Donut("automation-excel", "Excel AI runs", "runs", "Excel AI runs of the period by status.", Tally(runs.Select(x => x.Status))));
        return new ModuleResult(kpis, charts, null, null, new[] { "Cost isn't shown: the usage log keeps tokens, not prices.", "Whether a suggestion helped isn't recorded, only whether it was approved." });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind != "approvals" || !c.Caller.Has(Permissions.ApprovalsView)) return null;
        var (a, b, _, _) = c.BoundsUtc();
        var q = Approvals(c.Db, c).Where(x => x.CreatedAt >= a && x.CreatedAt < b);
        var total = await q.CountAsync(c.Ct);
        var rows = await q.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).Select(x => new { x.CreatedAt, x.Title, x.RiskTier, x.Stage, x.DecidedAt, x.DecisionReason }).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Approvals", new[] { "Requested", "Title", "Risk", "Stage", "Decided", "Reason" },
            rows.Select(x => new ModuleRecord(Cells(x.CreatedAt, x.Title, x.RiskTier.ToString(), Words(x.Stage.ToString()), x.DecidedAt, x.DecisionReason), "/app/approvals")).ToList(), page, size, total);
    }
}

/// <summary>What people and the system did, from the audit log.</summary>
internal sealed class AuditModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("audit", "Activity & audit", "Control",
        "How much the system is used, for what, by which roles and at what hours.",
        new[] { Permissions.AuditView }, Array.Empty<string>(), new[] { new ModuleRecordKind("entries", "Audit entries") }, "/app/audit");

    private static IQueryable<AuditLogEntry> Entries(BunonBrainDbContext db, ModuleContext c)
    {
        var q = db.AuditLog.AsNoTracking();
        if (!c.Caller.IsPlatform) { var mine = c.Caller.FactoryIds.Select(f => (Guid?)f).ToList(); q = q.Where(e => e.FactoryId != null && mine.Contains(e.FactoryId)); }
        return c.FactoryId is { } f2 ? q.Where(e => e.FactoryId == f2) : q;
    }

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (a, b, p, q) = c.BoundsUtc();
        var offset = c.Base.Zone.GetUtcOffset(new DateTimeOffset(DateTime.SpecifyKind(a, DateTimeKind.Utc))).TotalMinutes;
        var r = c.Round();
        // The log grows without end, so the database does the counting.
        var daysT = r.Run(async db => (await Entries(db, c).Where(e => (e.OccurredAt >= a && e.OccurredAt < b) || (e.OccurredAt >= p && e.OccurredAt < q)).Select(e => new { T = e.OccurredAt.AddMinutes(offset), e.EntityType })
            .GroupBy(e => new { e.T.Year, e.T.Month, e.T.Day, e.EntityType }).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (Day: new DateOnly(x.Key.Year, x.Key.Month, x.Key.Day), x.Key.EntityType, N: (double)x.N)).ToList());
        var peopleT = r.Run(db => Entries(db, c).Where(e => e.OccurredAt >= a && e.OccurredAt < b && e.ActorUserId != null).Select(e => e.ActorUserId).Distinct().CountAsync(ct));
        var peopleOldT = r.Run(db => Entries(db, c).Where(e => e.OccurredAt >= p && e.OccurredAt < q && e.ActorUserId != null).Select(e => e.ActorUserId).Distinct().CountAsync(ct));
        var hoursT = r.Run(async db => c.Headline ? new() : (await Entries(db, c).Where(e => e.OccurredAt >= a && e.OccurredAt < b && e.ActorUserId != null).Select(e => new { T = e.OccurredAt.AddMinutes(offset) })
            .GroupBy(e => new { e.T.Year, e.T.Month, e.T.Day, e.T.Hour }).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (new DateOnly(x.Key.Year, x.Key.Month, x.Key.Day).DayOfWeek, x.Key.Hour, (double)x.N)).ToList());
        var actionsT = r.Run(async db => c.Headline ? new() : (await Entries(db, c).Where(e => e.OccurredAt >= a && e.OccurredAt < b).GroupBy(e => e.Action).Select(g => new { g.Key, N = g.Count() }).OrderByDescending(x => x.N).Take(30).ToListAsync(ct)).Select(x => (x.Key, (double)x.N)).ToList());
        var rolesT = r.Run(async db => c.Headline ? new() : (await Entries(db, c).Where(e => e.OccurredAt >= a && e.OccurredAt < b).GroupBy(e => e.ActorRole).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, (double)x.N)).ToList());
        await Task.WhenAll(daysT, peopleT, peopleOldT, hoursT, actionsT, rolesT);

        var days = daysT.Result;
        double now = days.Where(d => c.InPeriod(d.Day)).Sum(d => d.N), old = days.Where(d => c.InPrev(d.Day)).Sum(d => d.N);
        var used = days.Where(d => c.InPeriod(d.Day)).Select(d => d.Day).Distinct().Count();
        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("audit.actions", "Recorded actions", now, "actions", "Audit log entries of the period.", c.Before(old, old > 0)),
            ModuleKpi.Of("audit.people", "People active", peopleT.Result, "people", "Different accounts with at least one entry in the period.", c.Before(peopleOldT.Result, peopleOldT.Result > 0)),
            ModuleKpi.Of("audit.per_day", "Actions per active day", used == 0 ? null : Math.Round(now / used, 1), "actions", "Entries ÷ days with at least one entry.", kind: MetricKinds.Derived, note: $"{used} active days"),
        };
        var trend = c.Trend("audit-days", "Activity over time", "actions", "Audit log entries by day.", "Actions", days.GroupBy(d => d.Day).ToDictionary(g => g.Key, g => g.Sum(x => x.N)));
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });
        var charts = new List<ModuleChart>
        {
            trend,
            c.Breakdown("audit-areas", "What was worked on", "actions", "Entries by day and the kind of record they concern.", days, Words),
            c.WeekHours("audit-hours", "When people work in the system", "actions", "Entries made by people, by weekday and hour of factory time.", hoursT.Result),
            Bars("audit-actions", "Most frequent actions", "actions", "Entries per action.", actionsT.Result.Select(x => (x.Key, Words(x.Key.Replace('.', '_')), x.Item2))),
            Bars("audit-roles", "Activity by role", "actions", "Entries per role at the time of the action; System is the software itself.", rolesT.Result.Select(x => (x.Key, Words(x.Key), x.Item2))),
        };
        return new ModuleResult(kpis, charts, null, null, new[] { "Counts actions, not effort: many entries come from bulk entry and don't mean someone worked more.", "Reading a page isn't logged, only changes and sign-ins." });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind != "entries") return null;
        var (a, b, _, _) = c.BoundsUtc();
        var q = Entries(c.Db, c).Where(e => e.OccurredAt >= a && e.OccurredAt < b);
        var total = await q.CountAsync(c.Ct);
        var rows = await q.OrderByDescending(e => e.Id).Skip((page - 1) * size).Take(size).Select(e => new { e.OccurredAt, e.ActorEmail, e.ActorRole, e.Action, e.EntityType, e.Reason }).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Audit entries", new[] { "When", "Who", "Role", "Action", "Record", "Detail" },
            rows.Select(e => new ModuleRecord(Cells(new DateTimeOffset(DateTime.SpecifyKind(e.OccurredAt, DateTimeKind.Utc)), e.ActorEmail, e.ActorRole, e.Action, Words(e.EntityType), e.Reason), "/app/audit")).ToList(), page, size, total);
    }
}

/// <summary>Measures of different modules on the same days, side by side. A link between them is never called a cause.</summary>
internal sealed class RelationsModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("relations", "Cross-module relationships", "Overview",
        "Which measures move together across production, attendance, overtime and downtime.",
        new[] { Permissions.ProductionView }, new[] { ModuleFilters.Line }, Array.Empty<ModuleRecordKind>(), null);

    private const int MinPairs = 10;

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (from, to) = (c.From, c.To);
        var (attendance, overtime) = (c.Caller.Has(Permissions.AttendanceView), c.Caller.HasAny(Permissions.OvertimeView, Permissions.AttendanceView));
        var r = c.Round();
        var outputT = r.Run(db => OutputModule.Events(db, c).Where(e => e.ProductionDate >= @from && e.ProductionDate <= to).GroupBy(e => new { e.ProductionDate, e.LineId })
            .Select(g => new { g.Key.ProductionDate, g.Key.LineId, Good = g.Sum(x => x.Quantity), Rework = g.Sum(x => x.ReworkQuantity), Reject = g.Sum(x => x.RejectQuantity), Down = g.Sum(x => x.DowntimeMinutes ?? 0) }).ToListAsync(ct));
        var presentT = r.Run(async db => !attendance ? new() : await c.On(db).Sessions().Where(s => s.CheckInAt != null && s.LineId != null).GroupBy(s => new { s.WorkDate, s.LineId })
            .Select(g => new { g.Key.WorkDate, g.Key.LineId, Present = g.Count(), Late = g.Count(x => x.IsLate) }).ToListAsync(ct));
        var overtimeT = r.Run(async db => !overtime ? new() : await c.On(db).Overtime().Where(o => o.ActualMinutes != null || o.ApprovedMinutes != null).GroupBy(o => o.WorkDate)
            .Select(g => new { g.Key, Minutes = g.Sum(x => x.ActualMinutes ?? x.ApprovedMinutes ?? 0) }).ToListAsync(ct));
        var namesT = r.Run(db => BunonBrain.Infrastructure.Production.ProductionScope.Lines(db, c.Caller, c.FactoryId).Select(l => new { l.Id, l.Name }).ToDictionaryAsync(l => l.Id, l => l.Name, ct));
        await Task.WhenAll(outputT, presentT, overtimeT, namesT);

        // Two factories on one chart would compare factories, not days.
        var several = c.FactoryId is null && c.LineId is null && (c.Caller.IsPlatform || c.Caller.FactoryIds.Count > 1);
        var output = outputT.Result;
        // Only lines that recorded output count as present, or people of idle lines would blur the picture.
        var lineDays = output.Select(o => (o.ProductionDate, o.LineId)).ToHashSet();
        var days = output.GroupBy(o => o.ProductionDate).OrderBy(g => g.Key).Select(g => (Day: g.Key, Good: g.Sum(x => (double)x.Good), Rework: g.Sum(x => (double)x.Rework), Reject: g.Sum(x => (double)x.Reject), Down: g.Sum(x => (double)x.Down))).ToList();
        var present = presentT.Result.Where(p => lineDays.Contains((p.WorkDate, p.LineId!))).GroupBy(p => p.WorkDate).ToDictionary(g => g.Key, g => (Present: g.Sum(x => (double)x.Present), Late: g.Sum(x => (double)x.Late)));
        var ot = overtimeT.Result.ToDictionary(x => x.Key, x => x.Minutes / 60.0);

        var pairs = new List<(string Id, string Title, string X, string Y, string Unit, List<(DateOnly Day, double X, double Y)> Points)>();
        double Rate(double part, double whole) => whole <= 0 ? 0 : Math.Round(part / whole * 100, 2);
        if (attendance)
        {
            pairs.Add(("present-output", "Workers present and output", "Workers present on producing lines", "Good output", "pieces", days.Where(d => present.ContainsKey(d.Day)).Select(d => (d.Day, present[d.Day].Present, d.Good)).ToList()));
            pairs.Add(("late-output", "Late arrivals and output per worker", "Late arrivals %", "Pieces per worker present", "pieces", days.Where(d => present.TryGetValue(d.Day, out var p) && p.Present > 0).Select(d => (d.Day, Rate(present[d.Day].Late, present[d.Day].Present), Math.Round(d.Good / present[d.Day].Present, 2))).ToList()));
        }
        pairs.Add(("downtime-output", "Downtime and output", "Recorded downtime (minutes)", "Good output", "pieces", days.Select(d => (d.Day, d.Down, d.Good)).ToList()));
        pairs.Add(("output-rework", "Output and rework", "Good output", "Rework %", "%", days.Select(d => (d.Day, d.Good, Rate(d.Rework, d.Good + d.Rework + d.Reject))).ToList()));
        if (overtime && ot.Count > 0) pairs.Add(("overtime-rework", "Overtime and rework", "Overtime hours", "Rework %", "%", days.Where(d => ot.ContainsKey(d.Day)).Select(d => (d.Day, Math.Round(ot[d.Day], 1), Rate(d.Rework, d.Good + d.Rework + d.Reject))).ToList()));

        var kpis = pairs.Select(p =>
        {
            var k = several ? null : ModuleMath.Correlation(p.Points.Select(x => (x.X, x.Y)).ToList(), MinPairs);
            return ModuleKpi.Of($"relations.{p.Id}", p.Title, k, "r", $"Pearson correlation of the daily values: +1 always rise together, −1 always opposite, 0 no straight-line link. Needs {MinPairs} days.", kind: MetricKinds.Derived,
                note: several ? "Choose one factory to compare its days." : $"{ModuleMath.Association(k)} ({p.Points.Count} days)");
        }).ToList();
        ModuleChart Scatter((string Id, string Title, string X, string Y, string Unit, List<(DateOnly Day, double X, double Y)> Points) p) =>
            new($"relations-{p.Id}", p.Title, ChartTypes.Scatter, p.Unit, new[] { new ModuleSeries("x", p.X), new ModuleSeries("y", p.Y) },
                several ? Array.Empty<ModulePoint>() : p.Points.Select(x => new ModulePoint(x.Day.ToString("yyyy-MM-dd"), Grains.Label(x.Day, Grains.Day), new Dictionary<string, double?> { ["x"] = x.X, ["y"] = x.Y })).ToList(),
                "One dot is one day with records of both measures.", "Moving together doesn't show that one causes the other.");
        if (c.Headline) return new ModuleResult(kpis, new[] { Scatter(pairs[0]) });

        var byLine = output.GroupBy(o => o.LineId).Select(g =>
        {
            var mine = presentT.Result.Where(p => p.LineId == g.Key && lineDays.Contains((p.WorkDate, p.LineId!))).ToList();
            double good = g.Sum(x => (double)x.Good), rework = g.Sum(x => (double)x.Rework), reject = g.Sum(x => (double)x.Reject), workers = mine.Sum(x => (double)x.Present);
            var matched = g.Where(o => mine.Any(m => m.WorkDate == o.ProductionDate)).Sum(o => (double)o.Good);
            return (Good: good, Row: Cells(namesT.Result.GetValueOrDefault(g.Key, g.Key), good, workers > 0 ? Math.Round(matched / workers, 1) : null, AnalyticsMath.Pct(mine.Sum(x => x.Late), workers), AnalyticsMath.Pct(rework, good + rework + reject), g.Sum(x => (double)x.Down), g.Select(x => x.ProductionDate).Distinct().Count()));
        }).OrderByDescending(x => x.Good).Select(x => x.Row).ToList();
        return new ModuleResult(kpis, pairs.Select(Scatter).ToList(),
            new[] { new ModuleTable("lines", "Lines across modules", new[] { "Line", "Good output", "Pieces per worker present", "Late %", "Rework %", "Downtime min", "Days" }, byLine, attendance ? null : "Attendance columns need the attendance permission.") }, null, new[]
            {
                "A correlation says two measures moved together on the same days. It doesn't say why, and a third factor (style, line balance, season) can drive both.",
                "Orders, quality findings and maintenance documents have too few dated records yet to compare day by day.",
            });
    }

    public Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size) => Task.FromResult<ModuleRecordsDto?>(null);
}
