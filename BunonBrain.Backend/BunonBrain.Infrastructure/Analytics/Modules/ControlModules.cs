using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Documents;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Iot;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Analytics.ModuleContext;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>Breakdowns, repair cost and preventive maintenance from the approved maintenance documents.</summary>
internal sealed class MaintenanceModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("maintenance", "Maintenance & machines", "Operations",
        "Which machines fail and why, what repairs cost, and which preventive tasks are overdue.",
        new[] { Permissions.DocCatMaintenance, Permissions.DevicesView }, Array.Empty<string>(),
        new[] { new ModuleRecordKind("work", "Maintenance records", Permissions.DocCatMaintenance) }, "/app/monitoring/machines");

    private static DateOnly? On(Doc d) => DocJson.Date(d.Data["maintenanceDate"]);
    private static bool Breakdown(Doc d) => DocJson.Str(d.Data["maintenanceType"]) == "BREAKDOWN";
    private static double Down(Doc d) => (double)(DocJson.Dec(d.Data["downtimeMinutes"]) ?? 0);
    private static double Cost(Doc d) => (double)(DocJson.Dec(d.Data["partsCost"]) ?? 0);

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var docsAllowed = c.HasDocs(Permissions.DocCatMaintenance);
        var r = c.Round();
        var workT = r.Run(async db => docsAllowed ? await c.DocsAsync(db, MaintenanceRegister.RecordType) : new List<Doc>());
        var pmT = r.Run(async db =>
        {
            var list = new List<MaintenanceRegister.PmEntry>();
            // The register reads whole factories: not for a caller limited to lines.
            if (!docsAllowed || c.Caller.IsLineScoped) return list;
            foreach (var f in await c.FactoriesAsync(db)) list.AddRange(await MaintenanceRegister.CurrentAsync(db, f, c.Today, ct));
            return list;
        });
        var machinesT = r.Run(async db =>
        {
            var q = IotQueries.MachinesInScope(db, c.Caller).Where(m => m.IsActive);
            if (c.FactoryId is { } f) q = q.Where(m => m.FactoryId == f);
            return await q.GroupBy(m => m.MachineType).Select(g => new { g.Key, N = g.Count(), Assigned = g.Count(m => m.WorkstationId != null) }).ToListAsync(ct);
        });
        await Task.WhenAll(workT, pmT, machinesT);

        var approved = workT.Result.Where(d => d.Approved && On(d) is not null).ToList();
        var now = approved.Where(d => c.InPeriod(On(d))).ToList();
        var old = approved.Where(d => c.InPrev(On(d))).ToList();
        var waiting = Waiting(workT.Result, "maintenance records");
        var down = now.Where(Breakdown).ToList();
        var downOld = old.Where(Breakdown).ToList();
        var pm = pmT.Result;
        var overdue = pm.Where(p => p.DaysLeft < 0).ToList();
        var machines = machinesT.Result.Sum(m => m.N);
        // Mean time between failures needs repeated failures of the same machine.
        var mtbf = approved.Where(Breakdown).GroupBy(d => (d.FactoryId, Code: DocJson.Str(d.Data["machineCode"]) ?? "")).Where(g => g.Key.Code != "" && g.Count() >= 3)
            .Select(g => (g.Key.Code, N: g.Count(), Days: (double)(g.Max(d => On(d)!.Value.DayNumber) - g.Min(d => On(d)!.Value.DayNumber)) / (g.Count() - 1))).ToList();

        var kpis = new List<ModuleKpi>();
        if (docsAllowed)
        {
            kpis.Add(ModuleKpi.Of("maintenance.breakdowns", "Breakdowns", approved.Count == 0 ? null : down.Count, "breakdowns", "Approved maintenance records of type Breakdown dated in the period.", c.Before(downOld.Count, old.Count > 0), ModuleKpi.Down, note: waiting));
            kpis.Add(ModuleKpi.Of("maintenance.downtime", "Machine downtime", approved.Count == 0 ? null : now.Sum(Down), "minutes", "Downtime minutes entered on the period's approved maintenance records.", c.Before(old.Sum(Down), old.Count > 0), ModuleKpi.Down));
            kpis.Add(ModuleKpi.Of("maintenance.repair", "Downtime per breakdown", down.Count == 0 ? null : Math.Round(down.Average(Down), 1), "minutes", "Average downtime minutes of the period's breakdowns.", downOld.Count == 0 ? null : Math.Round(downOld.Average(Down), 1), ModuleKpi.Down, MetricKinds.Derived));
            kpis.Add(ModuleKpi.Of("maintenance.cost", "Parts cost", approved.Count == 0 ? null : now.Sum(Cost), "as entered", "Parts cost on the period's approved maintenance records. The form has no currency field.", c.Before(old.Sum(Cost), old.Count > 0), ModuleKpi.Down));
            kpis.Add(ModuleKpi.Ratio("maintenance.pm", "Preventive tasks on schedule", pm.Count - overdue.Count, pm.Count, "Preventive tasks in force that aren't overdue ÷ all preventive tasks in force × 100, now.", better: ModuleKpi.Up, note: pm.Count == 0 ? "No approved preventive maintenance plan." : $"{overdue.Count} overdue"));
        }
        if (machines > 0)
            kpis.Add(ModuleKpi.Of("maintenance.machines", "Active machines", machines, "machines", "Active machines in scope, now.", note: $"{machinesT.Result.Sum(m => m.Assigned)} placed at a workstation"));
        var trend = c.Breakdown("maintenance-trend", "Maintenance work over time", "records", "Approved maintenance records by date and type.", now.Select(d => (On(d)!.Value, DocJson.Str(d.Data["maintenanceType"]) ?? "", 1.0)), Words, note: waiting);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var charts = new List<ModuleChart>();
        if (docsAllowed)
        {
            string Cause(Doc d) => DocJson.Str(d.Data["breakdownCause"]) ?? "";
            string Machine(Doc d) => DocJson.Str(d.Data["machineCode"]) ?? "Not recorded";
            charts.Add(trend);
            charts.Add(Pareto("maintenance-causes", "Downtime by cause", "minutes", "Downtime minutes of the period's breakdowns by the cause entered, with the running share.", down.GroupBy(Cause).Select(g => (g.Key, Words(g.Key), g.Sum(Down)))));
            charts.Add(Bars("maintenance-machines", "Downtime by machine", "minutes", "Downtime minutes per machine.", now.GroupBy(Machine).Select(g => (g.Key, g.Key, g.Sum(Down)))));
            charts.Add(Bars("maintenance-cost", "Parts cost by machine type", "as entered", "Parts cost of the period's records per machine type.", now.GroupBy(d => DocJson.Str(d.Data["machineType"]) ?? "Not recorded").Select(g => (g.Key, g.Key, g.Sum(Cost)))));
            charts.Add(Donut("maintenance-pm", "Preventive tasks now", "tasks", "Preventive tasks in force by their state today.", Tally(pm.Select(p => p.Status))));
        }
        if (machines > 0) charts.Add(Bars("maintenance-types", "Machines by type", "machines", "Active machines per type.", machinesT.Result.GroupBy(m => m.Key ?? "Not recorded").Select(m => (m.Key, m.Key, (double)m.Sum(x => x.N)))));
        var tables = new List<ModuleTable>();
        if (pm.Count > 0)
            tables.Add(new("pm", "Preventive tasks, most urgent first", new[] { "Machine", "Task", "Every", "Last done", "Next due", "Days left", "State" }, pm.OrderBy(p => p.DaysLeft).Take(100).Select(p => Cells(p.MachineCode, p.Task, Words(p.Frequency), p.LastDone, p.NextDue, p.DaysLeft, Words(p.Status))).ToList()));
        if (mtbf.Count > 0)
            tables.Add(new("mtbf", "Mean time between failures", new[] { "Machine", "Breakdowns", "Average days between" }, mtbf.OrderBy(m => m.Days).Select(m => Cells(m.Code, m.N, Math.Round(m.Days, 1))).ToList(), "Machines with at least 3 approved breakdown records, over all time."));
        var limits = new List<string> { "Only approved maintenance records count." };
        if (mtbf.Count == 0) limits.Add("Mean time between failures needs at least 3 breakdown records of the same machine; no machine has that yet.");
        limits.Add("Running hours from machine sensors are on the Machines page and need connected devices.");
        return new ModuleResult(kpis, charts, tables, null, limits);
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind != "work" || !c.HasDocs(Permissions.DocCatMaintenance)) return null;
        var docs = (await c.DocsAsync(c.Db, MaintenanceRegister.RecordType)).Where(d => c.InPeriod(On(d))).OrderByDescending(On).ToList();
        return Page(kind, "Maintenance records", new[] { "Date", "Machine", "Type", "Work", "Problem", "Downtime min", "Parts cost", "Status" },
            docs.Select(d => new ModuleRecord(Cells(On(d), DocJson.Str(d.Data["machineCode"]), DocJson.Str(d.Data["machineType"]), Words(DocJson.Str(d.Data["maintenanceType"])), DocJson.Str(d.Data["problem"]), Down(d), Cost(d), Words(d.Status)), $"/app/documents/{d.Id}")).ToList(), page, size);
    }
}

/// <summary>Licences, audits, training and drills.</summary>
internal sealed class ComplianceModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("compliance", "Compliance & safety", "People & safety",
        "Which licences run out, what auditors found and whether it was fixed, and who was trained.",
        new[] { Permissions.DocCatCompliance }, Array.Empty<string>(),
        new[] { new ModuleRecordKind("licences", "Licences"), new ModuleRecordKind("events", "Audits, trainings, drills and inspections") }, "/app/documents");

    private static readonly (string Type, string Date, string Name)[] Kinds =
    {
        ("compliance.audit", "auditDate", "Audit"), ("compliance.training", "trainingDate", "Training"), ("compliance.fire_drill", "drillDate", "Fire drill"), ("compliance.safety", "inspectionDate", "Safety inspection"),
    };
    private static DateOnly? On(Doc d) => DocJson.Date(d.Data[Kinds.First(k => k.Type == d.TypeCode).Date]);
    private static string NameOf(Doc d) => Kinds.First(k => k.Type == d.TypeCode).Name;

    private static async Task<List<LicenseRegister.Entry>> LicencesAsync(BunonBrainDbContext db, ModuleContext c)
    {
        var list = new List<LicenseRegister.Entry>();
        if (!c.HasDocs(Permissions.DocCatCompliance) || c.Caller.IsLineScoped) return list;
        foreach (var f in await c.FactoriesAsync(db)) list.AddRange(await LicenseRegister.CurrentAsync(db, f, c.Today, c.Ct));
        return list;
    }

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var r = c.Round();
        var docsT = r.Run(db => c.DocsAsync(db, Kinds.Select(k => k.Type).ToArray()));
        var licencesT = r.Run(db => LicencesAsync(db, c));
        await Task.WhenAll(docsT, licencesT);
        var licences = licencesT.Result;
        // Audits and inspections count once recorded: a finding is open whether or not its report is signed.
        var all = docsT.Result.Where(d => d.Live && On(d) is not null).ToList();
        var now = all.Where(d => c.InPeriod(On(d))).ToList();
        var old = all.Where(d => c.InPrev(On(d))).ToList();
        List<Doc> Of(List<Doc> l, string type) => l.Where(d => d.TypeCode == type).ToList();
        var findings = Of(all, "compliance.audit").SelectMany(d => DocJson.Rows(d.Data, "findings").OfType<System.Text.Json.Nodes.JsonObject>()
            .Select(f => (Doc: d, Severity: DocJson.Str(f["severity"]) ?? "", Status: DocJson.Str(f["status"]) ?? "OPEN", Due: DocJson.Date(f["dueDate"]), Text: DocJson.Str(f["finding"]), Owner: DocJson.Str(f["owner"]), Area: DocJson.Str(f["area"])))).ToList();
        var open = findings.Where(f => f.Status is not ("CLOSED" or "DONE")).ToList();
        var late = open.Where(f => f.Due < c.Today).ToList();
        double Attendees(List<Doc> l) => l.Sum(d => (double)(DocJson.Dec(d.Data["attendeeCount"]) ?? 0));
        double TrainingHours(List<Doc> l) => l.Sum(d => (double)((DocJson.Dec(d.Data["attendeeCount"]) ?? 0) * (DocJson.Dec(d.Data["durationHours"]) ?? 0)));
        var (training, trainingOld) = (Of(now, "compliance.training"), Of(old, "compliance.training"));
        var soon = licences.Count(l => l.Status is "DUE SOON" or "EXPIRED");

        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Ratio("compliance.licences", "Licences valid", licences.Count(l => l.DaysLeft is null or >= 0), licences.Count, "Current licences that haven't expired ÷ all current licences × 100, now.", better: ModuleKpi.Up, note: licences.Count == 0 ? null : $"{soon} expired or due within 30 days"),
            ModuleKpi.Of("compliance.findings", "Open audit findings", findings.Count == 0 ? null : open.Count, "findings", "Findings of all recorded audits that aren't closed, now.", better: ModuleKpi.Down, note: findings.Count == 0 ? null : $"{late.Count} past their due date"),
            ModuleKpi.Of("compliance.trained", "People trained", training.Count == 0 && trainingOld.Count == 0 ? null : Attendees(training), "attendances", "Attendees of the period's trainings; a person in two trainings counts twice.", c.Before(Attendees(trainingOld), trainingOld.Count > 0), ModuleKpi.Up),
            ModuleKpi.Of("compliance.training_hours", "Training hours", training.Count == 0 && trainingOld.Count == 0 ? null : TrainingHours(training), "hours", "Attendees × duration of the period's trainings.", c.Before(TrainingHours(trainingOld), trainingOld.Count > 0), ModuleKpi.Up),
        };
        var drills = Of(all, "compliance.fire_drill").OrderByDescending(On).ToList();
        if (drills.FirstOrDefault() is { } drill)
            kpis.Add(ModuleKpi.Of("compliance.evacuation", "Last evacuation time", (double?)DocJson.Dec(drill.Data["evacuationMinutes"]), "minutes", "Evacuation time of the latest recorded fire drill.",
                drills.Count > 1 ? (double?)DocJson.Dec(drills[1].Data["evacuationMinutes"]) : null, ModuleKpi.Down, note: $"On {On(drill):d MMM yyyy}; target {DocJson.Dec(drill.Data["targetMinutes"])} minutes. The change is against the drill before."));
        var trend = c.Breakdown("compliance-events", "Audits, trainings, drills and inspections", "events", "Recorded compliance events by their date.", now.Select(d => (On(d)!.Value, NameOf(d), 1.0)), x => x);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var checks = Of(now, "compliance.safety").SelectMany(d => DocJson.Rows(d.Data, "checklist").OfType<System.Text.Json.Nodes.JsonObject>()).Select(x => (Item: DocJson.Str(x["item"]) ?? "Not recorded", Result: DocJson.Str(x["result"]) ?? "")).ToList();
        var charts = new List<ModuleChart>
        {
            Bars("compliance-expiry", "Days left on licences", "days", "Days until each current licence expires; negative means expired. Soonest first.", licences.Where(l => l.DaysLeft is not null).OrderBy(l => l.DaysLeft).Select(l => (l.Reference, l.Name, (double)l.DaysLeft!.Value)), sort: false),
            Donut("compliance-status", "Licence state", "licences", "Current licences by their state today.", Tally(licences.Select(l => l.Status))),
            trend,
            Donut("compliance-severity", "Open findings by severity", "findings", "Audit findings that aren't closed, by severity.", Tally(open.Select(f => f.Severity))),
            Bars("compliance-training", "Training attendance by topic", "attendances", "Attendees of the period's trainings by title.", training.GroupBy(d => DocJson.Str(d.Data["title"]) ?? "Not recorded").Select(g => (g.Key, g.Key, Attendees(g.ToList())))),
            Bars("compliance-safety", "Safety checks not OK", "checks", "Checklist items marked not OK in the period's safety inspections.", checks.Where(x => x.Result is not ("OK" or "NA" or "N/A" or "")).GroupBy(x => x.Item).Select(g => (g.Key, g.Key, (double)g.Count())), note: checks.Count == 0 ? null : $"{checks.Count} checks made."),
        };
        var tables = new List<ModuleTable>
        {
            new("licences", "Licences by expiry", new[] { "Licence", "Type", "Responsible", "Expires", "Days left", "State" }, licences.OrderBy(l => l.DaysLeft ?? int.MaxValue).Take(100).Select(l => Cells(l.Name, Words(l.LicenseType), l.Responsible, l.ExpiresOn, l.DaysLeft, Words(l.Status))).ToList()),
            new("findings", "Open audit findings", new[] { "Finding", "Area", "Severity", "Owner", "Due", "Days overdue" }, open.OrderBy(f => f.Due ?? DateOnly.MaxValue).Take(100).Select(f => Cells(f.Text, f.Area, Words(f.Severity), f.Owner, f.Due, f.Due is { } d ? Math.Max(0, c.Today.DayNumber - d.DayNumber) : null)).ToList()),
        };
        return new ModuleResult(kpis, charts, tables, null, new[]
        {
            "Licences count once their document is approved; audits, trainings, drills and inspections count as soon as they are recorded.",
            "Closing dates of audit findings aren't recorded, so the time to close can't be measured.",
        });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind == "licences")
            return Page(kind, "Licences", new[] { "Licence", "Type", "Number", "Authority", "Issued", "Expires", "Days left", "State" },
                (await LicencesAsync(c.Db, c)).Select(l => new ModuleRecord(Cells(l.Name, Words(l.LicenseType), l.LicenseNo, l.Authority, l.IssuedOn, l.ExpiresOn, l.DaysLeft, Words(l.Status)), $"/app/documents/{l.DocumentId}")).ToList(), page, size);
        if (kind != "events") return null;
        var docs = (await c.DocsAsync(c.Db, Kinds.Select(k => k.Type).ToArray())).Where(d => c.InPeriod(On(d))).OrderByDescending(On).ToList();
        return Page(kind, "Audits, trainings, drills and inspections", new[] { "Date", "Kind", "About", "Document", "Status" },
            docs.Select(d => new ModuleRecord(Cells(On(d), NameOf(d), DocJson.Str(d.Data["title"]) ?? DocJson.Str(d.Data["scope"]) ?? DocJson.Str(d.Data["area"]) ?? DocJson.Str(d.Data["building"]), d.Reference, Words(d.Status)), $"/app/documents/{d.Id}")).ToList(), page, size);
    }
}

/// <summary>How documents flow: created, decided, waiting, generated by the schedule.</summary>
internal sealed class DocumentsModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("documents", "Documents & approvals flow", "Control",
        "How much paperwork moves, how fast it is decided, what is stuck, and what the schedule produced.",
        new[] { Permissions.DocumentsView }, Array.Empty<string>(), new[] { new ModuleRecordKind("documents", "Documents") }, "/app/documents");

    private static IQueryable<FactoryDocument> Docs(BunonBrainDbContext db, ModuleContext c)
    {
        var q = DocScope.Visible(db, c.Caller);
        return c.FactoryId is { } f ? q.Where(d => d.FactoryId == f) : q;
    }

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (a, b, p, q) = c.Bounds();
        var r = c.Round();
        var docsT = r.Run(db => Docs(db, c).Where(d => (d.CreatedAt >= a && d.CreatedAt < b) || (d.CreatedAt >= p && d.CreatedAt < q)).OrderByDescending(d => d.CreatedAt)
            .Select(d => new { d.TypeCode, d.Category, d.Status, d.Source, d.CreatedAt, d.SubmittedAt, d.DecidedAt, d.ErrorCount, d.MissingCount }).Take(RowCap).ToListAsync(ct));
        var pendingT = r.Run(db => Docs(db, c).Where(d => DocumentStatuses.Pending.Contains(d.Status) && d.SubmittedAt != null).OrderBy(d => d.SubmittedAt)
            .Select(d => new { d.Reference, d.Title, d.TypeCode, d.Category, d.Status, SubmittedAt = d.SubmittedAt!.Value, Due = db.DocumentTypeSettings.Where(s => s.FactoryId == d.FactoryId && s.TypeCode == d.TypeCode).Select(s => (int?)s.DecisionDueHours).FirstOrDefault() ?? 24 }).Take(RowCap).ToListAsync(ct));
        var runsT = r.Run(async db =>
        {
            if (c.Headline || c.Caller.IsLineScoped || !c.Caller.HasAny(Permissions.DocumentsControl, Permissions.DocumentsMonitor)) return new List<(string Type, string Status, int N)>();
            var runs = db.DocumentScheduleRuns.AsNoTracking().Where(x => x.LastAttemptAt >= a && x.LastAttemptAt < b);
            if (c.FactoryId is { } f) runs = runs.Where(x => x.FactoryId == f);
            else if (!c.Caller.IsPlatform) { var ids = c.Caller.FactoryIds.ToList(); runs = runs.Where(x => ids.Contains(x.FactoryId)); }
            return (await runs.GroupBy(x => new { x.TypeCode, x.Status }).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (Type: x.Key.TypeCode, x.Key.Status, x.N)).ToList();
        });
        var inboxT = r.Run(async db =>
        {
            if (c.Headline || !c.Caller.Has(Permissions.InboxView)) return new List<(string Status, int N)>();
            var mail = db.InboxMessages.AsNoTracking().Where(x => x.ReceivedAt >= a && x.ReceivedAt < b);
            if (c.FactoryId is { } f) mail = mail.Where(x => x.FactoryId == f);
            else if (!c.Caller.IsPlatform) { var ids = c.Caller.FactoryIds.ToList(); mail = mail.Where(x => ids.Contains(x.FactoryId)); }
            return (await mail.GroupBy(x => x.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (Status: x.Key, x.N)).ToList();
        });
        await Task.WhenAll(docsT, pendingT, runsT, inboxT);

        string TypeName(string code) => DocumentCatalog.Get(code)?.Name ?? Words(code[(code.IndexOf('.') + 1)..]);
        var all = c.Capped(docsT.Result, "documents").Select(d => (d, Day: c.Local(d.CreatedAt))).ToList();
        var now = all.Where(x => c.InPeriod(x.Day)).Select(x => x.d).ToList();
        var old = all.Where(x => c.InPrev(x.Day)).Select(x => x.d).ToList();
        var pending = c.Capped(pendingT.Result, "waiting documents");
        var overdue = pending.Where(d => (c.Now - d.SubmittedAt).TotalHours > d.Due).ToList();
        var decided = now.Where(d => d.DecidedAt is not null && d.SubmittedAt is not null).ToList();
        var decidedOld = old.Where(d => d.DecidedAt is not null && d.SubmittedAt is not null).ToList();
        var rejected = now.Count(d => d.Status == DocumentStatuses.Rejected);

        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("documents.created", "Documents created", now.Count, "documents", "Documents you may see, created in the period.", c.Before(old.Count, old.Count > 0)),
            ModuleKpi.Ratio("documents.approved", "Approved so far", now.Count(d => IsApproved(d.Status, d.DecidedAt)), now.Count(d => d.SubmittedAt is not null), "Approved ÷ submitted documents created in the period × 100.",
                old.Count(d => IsApproved(d.Status, d.DecidedAt)), old.Count(d => d.SubmittedAt is not null), ModuleKpi.Up),
            Duration("documents.decision", "Decision time", "Median time from submission to approval or rejection, for documents created in the period.",
                decided.Select(d => d.DecidedAt!.Value - d.SubmittedAt!.Value), decidedOld.Select(d => d.DecidedAt!.Value - d.SubmittedAt!.Value), $"{decided.Count} decided"),
            ModuleKpi.Of("documents.pending", "Waiting for a decision", pending.Count, "documents", "Submitted or under review, now.", better: ModuleKpi.Down),
            ModuleKpi.Of("documents.overdue", "Past the decision deadline", overdue.Count, "documents", "Waiting longer than the document type's decision deadline (24 hours unless changed), now.", better: ModuleKpi.Down),
            ModuleKpi.Ratio("documents.rejected", "Rejected", rejected, now.Count(d => d.DecidedAt is not null), "Rejected ÷ decided documents created in the period × 100.", old.Count(d => d.Status == DocumentStatuses.Rejected), old.Count(d => d.DecidedAt is not null), ModuleKpi.Down),
        };
        var trend = c.Trend("documents-created", "Documents over time", "documents", "Documents by the day they were created.", "Created", all.GroupBy(x => x.Day).ToDictionary(g => g.Key, g => (double)g.Count()));
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        // In minutes when every category decides within two hours, or all bars would read zero.
        ModuleChart Speed()
        {
            var medians = decided.GroupBy(d => d.Category).Select(g => (g.Key, Label: $"{Words(g.Key)} ({g.Count()})",
                Minutes: ModuleMath.Median(g.Select(d => (d.DecidedAt!.Value - d.SubmittedAt!.Value).TotalMinutes).Where(m => m >= 0)) ?? 0)).ToList();
            var minutes = medians.All(m => m.Minutes < 120);
            return Bars("documents-speed", "Decision time by category", minutes ? "minutes" : "hours", "Median time from submission to decision per category, for documents created in the period.",
                medians.Select(m => (m.Key, m.Label, minutes ? m.Minutes : m.Minutes / 60)));
        }
        var statuses = DocumentStatuses.All.Where(s => now.Any(d => d.Status == s)).Select(s => new ModuleSeries(s, Words(s))).ToList();
        var waits = new (string Label, Func<double, bool> In)[] { ("Under 1 day", h => h < 24), ("1–3 days", h => h is >= 24 and < 72), ("3–7 days", h => h is >= 72 and < 168), ("1–4 weeks", h => h is >= 168 and < 672), ("Over 4 weeks", h => h >= 672) };
        var charts = new List<ModuleChart>
        {
            trend,
            StackedBy("documents-status", "Status by category", "documents", "Documents created in the period by category and their status now.", statuses,
                now.GroupBy(d => d.Category).OrderByDescending(g => g.Count()).Select(g => (g.Key, Words(g.Key), (IReadOnlyDictionary<string, double?>)statuses.ToDictionary(s => s.Key, s => (double?)g.Count(d => d.Status == s.Key))))),
            Bars("documents-waiting", "How long documents have waited", "documents", "Documents waiting for a decision now, by the time since they were submitted.", waits.Select(w => (w.Label, w.Label, (double)pending.Count(d => w.In((c.Now - d.SubmittedAt).TotalHours)))), type: ChartTypes.Column, sort: false),
            Bars("documents-types", "Most created types", "documents", "Documents created in the period per type.", now.GroupBy(d => d.TypeCode).Select(g => (g.Key, TypeName(g.Key), (double)g.Count()))),
            Donut("documents-source", "How documents start", "documents", "Typed in, uploaded or generated by the system.", Tally(now.Select(d => d.Source))),
            Speed(),
        };
        if (runsT.Result.Count > 0)
        {
            var outcomes = runsT.Result.GroupBy(x => x.Status).OrderByDescending(g => g.Sum(x => x.N)).Select(g => new ModuleSeries(g.Key, Words(g.Key))).ToList();
            charts.Add(StackedBy("documents-schedule", "What the schedule produced", "runs", "Scheduled document runs in the period by type and outcome. No data means the source module had no records for that day.", outcomes,
                runsT.Result.GroupBy(x => x.Type).OrderByDescending(g => g.Sum(x => x.N)).Select(g => (g.Key, TypeName(g.Key), (IReadOnlyDictionary<string, double?>)outcomes.ToDictionary(s => s.Key, s => (double?)g.Where(x => x.Status == s.Key).Sum(x => x.N))))));
        }
        if (inboxT.Result.Count > 0) charts.Add(Donut("documents-inbox", "Inbox messages", "messages", "Mail received in the period by status.", inboxT.Result.Select(x => (x.Status, Words(x.Status), (double)x.N))));
        var table = new ModuleTable("pending", "Waiting longest", new[] { "Document", "Title", "Type", "Submitted", "Hours waiting", "Deadline hours", "Overdue" },
            pending.Take(50).Select(d => { var h = Math.Round((c.Now - d.SubmittedAt).TotalHours); return Cells(d.Reference, d.Title, TypeName(d.TypeCode), d.SubmittedAt, h, d.Due, h > d.Due ? "Yes" : "No"); }).ToList());
        return new ModuleResult(kpis, charts, new[] { table }, null, new[] { "Only the document categories your role may open are counted." });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind != "documents") return null;
        var (a, b, _, _) = c.Bounds();
        var q = Docs(c.Db, c).Where(d => d.CreatedAt >= a && d.CreatedAt < b);
        var total = await q.CountAsync(c.Ct);
        var rows = await q.OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id).Skip((page - 1) * size).Take(size).Select(d => new { d.Id, d.Reference, d.Title, d.Category, d.Status, d.CreatedAt, d.SubmittedAt, d.DecidedAt }).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Documents", new[] { "Reference", "Title", "Category", "Status", "Created", "Submitted", "Decided" },
            rows.Select(d => new ModuleRecord(Cells(d.Reference, d.Title, Words(d.Category), Words(d.Status), d.CreatedAt, d.SubmittedAt, d.DecidedAt), $"/app/documents/{d.Id}")).ToList(), page, size, total);
    }
}
