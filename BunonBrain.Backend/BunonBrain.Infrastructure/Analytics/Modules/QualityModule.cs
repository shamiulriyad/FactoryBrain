using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Documents;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// Quality inspections and their findings. Findings the camera model proposed and
/// nobody reviewed stay labelled as such: they are not confirmed defects.
/// </summary>
internal sealed class QualityModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("quality", "Quality", "Operations",
        "How many inspections are done and reviewed, which defects lead, and where on the picture they sit.",
        new[] { Permissions.QcView }, new[] { ModuleFilters.Line },
        new[] { new ModuleRecordKind("inspections", "Inspections"), new ModuleRecordKind("findings", "Findings") }, "/app/qc");

    /// <summary>The same reach as the quality page (the caller's factories); a caller limited to lines sees only their lines here.</summary>
    private static IQueryable<QcInspection> Inspections(BunonBrainDbContext db, ModuleContext c)
    {
        var q = db.QcInspections.AsNoTracking();
        if (!c.Caller.IsPlatform) { var ids = c.Caller.FactoryIds.ToList(); q = q.Where(i => ids.Contains(i.FactoryId)); }
        if (c.Caller.IsLineScoped) { var lines = c.Caller.LineIds.ToList(); q = q.Where(i => i.LineId != null && lines.Contains(i.LineId)); }
        if (c.FactoryId is { } f) q = q.Where(i => i.FactoryId == f);
        if (c.LineId is { } l) q = q.Where(i => i.LineId == l);
        return q;
    }

    private static IQueryable<QcInspection> Current(BunonBrainDbContext db, ModuleContext c)
    {
        var (a, b, _, _) = c.BoundsUtc();
        return Inspections(db, c).Where(i => i.CreatedAt >= a && i.CreatedAt < b);
    }

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (a, b, p, q) = c.BoundsUtc();
        var r = c.Round();
        var inspectionsT = r.Run(db => Inspections(db, c).Where(i => (i.CreatedAt >= a && i.CreatedAt < b) || (i.CreatedAt >= p && i.CreatedAt < q)).OrderByDescending(i => i.CreatedAt)
            .Select(i => new { i.Id, i.CreatedAt, i.Status, i.Stage, i.Outcome, i.ReviewedAt, i.ProductType, i.LineId, Line = db.ProductionLines.Where(l => l.Id == i.LineId).Select(l => l.Name).FirstOrDefault() })
            .Take(ModuleContext.RowCap).ToListAsync(ct));
        var findingsT = r.Run(db => (from f in db.QcInspectionFindings.AsNoTracking()
                                     join i in Inspections(db, c).Where(i => (i.CreatedAt >= a && i.CreatedAt < b) || (i.CreatedAt >= p && i.CreatedAt < q)) on f.InspectionId equals i.Id
                                     orderby i.CreatedAt descending
                                     select new { i.CreatedAt, Code = f.CorrectedCategoryCode ?? f.CategoryCode, f.RawLabel, Severity = f.CorrectedSeverity ?? f.Severity, f.Source, f.Decision, f.BoxX, f.BoxY, f.BoxWidth, f.BoxHeight })
            .Take(ModuleContext.RowCap).ToListAsync(ct));
        var categoriesT = r.Run(db => db.QcDefectCategories.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Name, ct));
        // Rework and rejects come from the output records, which need the production permission.
        var outputT = r.Run(async db => !c.Caller.Has(Permissions.ProductionView) ? new() : await OutputModule.Dated(db, c).GroupBy(e => e.ProductionDate)
            .Select(g => new { Day = g.Key, Good = g.Sum(x => x.Quantity), Rework = g.Sum(x => x.ReworkQuantity), Reject = g.Sum(x => x.RejectQuantity) }).ToListAsync(ct));
        var docsT = r.Run(async db => c.Headline || !c.HasDocs(Permissions.DocCatQuality) || c.LineId is not null ? new() : await c.DocsAsync(db, "qc.aql", "qc.capa"));
        await Task.WhenAll(inspectionsT, findingsT, categoriesT, outputT, docsT);

        var all = c.Capped(inspectionsT.Result, "inspections").Select(i => (i, Day: c.Local(i.CreatedAt))).ToList();
        var now = all.Where(x => c.InPeriod(x.Day)).ToList();
        var old = all.Where(x => c.InPrev(x.Day)).ToList();
        // A finding a reviewer rejected was not a defect.
        var findings = c.Capped(findingsT.Result, "findings").Where(f => f.Decision != QcFindingDecision.Rejected).Select(f => (f, Day: c.Local(f.CreatedAt))).ToList();
        var fNow = findings.Where(x => c.InPeriod(x.Day)).Select(x => x.f).ToList();
        var fOld = findings.Count(x => c.InPrev(x.Day));
        var refused = findingsT.Result.Count(f => f.Decision == QcFindingDecision.Rejected && c.InPeriod(c.Local(f.CreatedAt)));
        var unreviewed = fNow.Count(f => f.Source == QcFindingSource.Model && f.Decision == QcFindingDecision.Unreviewed);
        string Name(string? code, string? raw) => code is not null && categoriesT.Result.TryGetValue(code, out var n) ? n : ModuleContext.Words(code ?? raw);
        var analysed = now.Count(x => x.i.Status is QcInspectionStatus.Completed or QcInspectionStatus.Reviewed);
        var reviewed = now.Where(x => x.i.Status == QcInspectionStatus.Reviewed).ToList();
        var oldReviewed = old.Count(x => x.i.Status == QcInspectionStatus.Reviewed);
        var estimate = unreviewed > 0 ? $"{unreviewed} of {fNow.Count} are camera-model findings nobody reviewed: not confirmed defects." : null;

        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("quality.inspections", "Inspections", now.Count == 0 && old.Count == 0 ? null : now.Count, "inspections", "Inspections created in the period.", c.Before(old.Count, old.Count > 0), ModuleKpi.Up),
            ModuleKpi.Ratio("quality.reviewed", "Reviewed by a person", reviewed.Count, analysed, "Inspections a person reviewed ÷ inspections whose analysis finished × 100.",
                oldReviewed, old.Count(x => x.i.Status is QcInspectionStatus.Completed or QcInspectionStatus.Reviewed), ModuleKpi.Up),
            ModuleKpi.Ratio("quality.pass", "Pass rate", reviewed.Count(x => x.i.Outcome == QcInspectionOutcome.Pass), reviewed.Count(x => x.i.Outcome is not null), "Reviewed inspections with outcome Pass ÷ reviewed inspections with an outcome × 100.",
                old.Count(x => x.i.Outcome == QcInspectionOutcome.Pass), old.Count(x => x.i.Outcome is not null), ModuleKpi.Up, reviewed.Count < 10 ? $"Only {reviewed.Count} reviewed: too few to judge." : null),
            ModuleKpi.Of("quality.findings", "Findings", analysed == 0 ? null : fNow.Count, "findings", "Findings of the period's inspections, without the ones a reviewer rejected.", c.Before(fOld, old.Count > 0), ModuleKpi.Down, note: estimate),
            ModuleKpi.Of("quality.per_inspection", "Findings per inspection", analysed == 0 ? null : Math.Round((double)fNow.Count / analysed, 2), "findings", "Findings ÷ inspections whose analysis finished.", better: ModuleKpi.Down, kind: MetricKinds.Derived),
            ModuleKpi.Of("quality.failed", "Failed analyses", now.Count == 0 ? null : now.Count(x => x.i.Status == QcInspectionStatus.Failed), "inspections", "Inspections whose image analysis ended in an error.", c.Before(old.Count(x => x.i.Status == QcInspectionStatus.Failed), old.Count > 0), ModuleKpi.Down),
        };
        var outNow = outputT.Result.Where(x => c.InPeriod(x.Day)).ToList();
        var outOld = outputT.Result.Where(x => c.InPrev(x.Day)).ToList();
        if (c.Caller.Has(Permissions.ProductionView))
            kpis.Add(ModuleKpi.Ratio("quality.defective_output", "Rework and rejects in output", outNow.Sum(x => (double)x.Rework + x.Reject), outNow.Sum(x => (double)x.Good + x.Rework + x.Reject),
                "Rework and rejected pieces ÷ all pieces in the sewing output records × 100.", outOld.Sum(x => (double)x.Rework + x.Reject), outOld.Sum(x => (double)x.Good + x.Rework + x.Reject), ModuleKpi.Down));

        var trend = c.Trend("quality-inspections", "Inspections over time", "inspections", "Inspections by the day they were created.", "Inspections", all.GroupBy(x => x.Day).ToDictionary(g => g.Key, g => (double)g.Count()), type: ChartTypes.Column);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        // Where findings sit: the centre of each box in a 4 × 4 grid over the picture.
        var located = fNow.Where(f => f.BoxX is not null && f.BoxY is not null).ToList();
        int Cell(double start, double? size) => Math.Clamp((int)((start + (size ?? 0) / 2) * 4), 0, 3);
        var spots = located.GroupBy(f => (Row: Cell(f.BoxY!.Value, f.BoxHeight), Col: Cell(f.BoxX!.Value, f.BoxWidth))).ToDictionary(g => g.Key, g => g.Count());
        var rows = new[] { ("0", "Top"), ("1", "Upper middle"), ("2", "Lower middle"), ("3", "Bottom") };
        var cols = new[] { ("0", "Left"), ("1", "Centre left"), ("2", "Centre right"), ("3", "Right") };

        var charts = new List<ModuleChart>
        {
            trend,
            ModuleContext.Pareto("quality-defects", "Leading defects", "findings", "Findings by defect category (the reviewer's correction when there is one), with the running share.",
                fNow.GroupBy(f => Name(f.Code, f.RawLabel)).Select(g => (g.Key, g.Key, (double)g.Count())), estimate),
            c.Breakdown("quality-severity", "Findings by severity", "findings", "Findings by the day of their inspection and their severity.", fNow.Select(f => (c.Local(f.CreatedAt), f.Severity.ToString(), 1.0)), ModuleContext.Words, note: estimate),
            ModuleContext.Heat("quality-position", "Where on the picture", "findings", "The centre of each finding's box, counted in a 4 × 4 grid over the inspected picture.",
                located.Count == 0 ? Array.Empty<(string, string)>() : rows, cols, (y, x) => spots.GetValueOrDefault((int.Parse(y), int.Parse(x))), $"{located.Count} of {fNow.Count} findings have a position. It is a place on the picture, not a named garment part.", false),
            ModuleContext.Donut("quality-status", "Inspections by status", "inspections", "Inspections of the period by their status now.", ModuleContext.Tally(now.Select(x => x.i.Status.ToString()))),
            ModuleContext.Donut("quality-decisions", "What reviewers decided", "findings", "Findings by review decision; Unreviewed means nobody looked yet.",
                ModuleContext.Tally(fNow.Select(f => f.Decision.ToString())).Append(("Rejected", "Rejected", refused))),
            ModuleContext.Bars("quality-lines", "Inspections by line", "inspections", "Inspections per line; inspections without a line are counted as Not recorded.", now.GroupBy(x => x.i.LineId).Select(g => (g.Key ?? "", g.First().i.Line ?? g.Key ?? "Not recorded", (double)g.Count()))),
            ModuleContext.Bars("quality-products", "Inspections by product", "inspections", "Inspections per product type.", ModuleContext.Tally(now.Select(x => x.i.ProductType))),
        };
        if (c.Caller.Has(Permissions.ProductionView) && outputT.Result.Count > 0)
            charts.Insert(1, c.Breakdown("quality-output", "Rework and rejects in output", "pieces", "Rework and rejected pieces in the sewing output records.",
                outNow.SelectMany(x => new[] { (x.Day, "rework", (double)x.Rework), (x.Day, "reject", (double)x.Reject) }), k => k == "rework" ? "Rework" : "Rejected"));

        var tables = new List<ModuleTable>();
        var aql = docsT.Result.Where(d => d.TypeCode == "qc.aql" && d.Live && c.InPeriod(DocJson.Date(d.Data["inspectionDate"]))).ToList();
        if (aql.Count > 0)
            tables.Add(new("aql", "AQL inspections", new[] { "Date", "Order", "Buyer", "Lot size", "Sample", "Major found", "Major allowed", "Result", "Document status" }, aql.OrderByDescending(d => DocJson.Date(d.Data["inspectionDate"])).Select(d => ModuleContext.Cells(
                DocJson.Date(d.Data["inspectionDate"]), DocJson.Str(d.Data["orderReference"]), DocJson.Str(d.Data["buyer"]), DocJson.Dec(d.Data["lotSize"]), DocJson.Dec(d.Data["sampleSize"]), DocJson.Dec(d.Data["majorFound"]),
                DocJson.Dec(d.Data["majorAccept"]), ModuleContext.Words(DocJson.Str(d.Data["result"])), ModuleContext.Words(d.Status))).ToList()));
        var capa = docsT.Result.Where(d => d.TypeCode == "qc.capa" && d.Live && DocJson.Str(d.Data["status"]) is not ("DONE" or "CLOSED" or "VERIFIED")).ToList();
        if (capa.Count > 0)
            tables.Add(new("capa", "Open corrective actions", new[] { "Problem", "Owner", "Due", "Days overdue", "Status" }, capa.OrderBy(d => DocJson.Date(d.Data["dueDate"])).Select(d => ModuleContext.Cells(DocJson.Str(d.Data["problem"]), DocJson.Str(d.Data["owner"]),
                DocJson.Date(d.Data["dueDate"]), DocJson.Date(d.Data["dueDate"]) is { } due ? Math.Max(0, c.Today.DayNumber - due.DayNumber) : null, ModuleContext.Words(DocJson.Str(d.Data["status"])))).ToList(), "As they stand now."));
        return new ModuleResult(kpis, charts, tables, null, new[]
        {
            "The camera model's findings are proposals until a person reviews them; the pass rate uses reviewed inspections only.",
            "Findings aren't linked to a worker or a sewing operation, so defects can't be broken down by either.",
        });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        var db = c.Db;
        if (kind == "inspections")
        {
            var q = Current(db, c);
            var total = await q.CountAsync(c.Ct);
            var items = await q.OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id).Skip((page - 1) * size).Take(size)
                .Select(i => new { i.Id, i.Reference, i.CreatedAt, i.ProductType, i.Stage, Line = db.ProductionLines.Where(l => l.Id == i.LineId).Select(l => l.Name).FirstOrDefault(), i.Status, i.Outcome, Findings = i.Findings.Count }).ToListAsync(c.Ct);
            return new ModuleRecordsDto(kind, "Inspections", new[] { "Reference", "Created", "Product", "Stage", "Line", "Status", "Outcome", "Findings" },
                items.Select(i => new ModuleRecord(ModuleContext.Cells(i.Reference, i.CreatedAt, i.ProductType, ModuleContext.Words(i.Stage.ToString()), i.Line, ModuleContext.Words(i.Status.ToString()), i.Outcome?.ToString(), i.Findings), $"/app/qc/{i.Id}")).ToList(), page, size, total);
        }
        if (kind != "findings") return null;
        var f = from x in db.QcInspectionFindings.AsNoTracking()
                join i in Current(db, c) on x.InspectionId equals i.Id
                select new { x.Id, i.CreatedAt, InspectionId = i.Id, i.Reference, Code = x.CorrectedCategoryCode ?? x.CategoryCode, x.RawLabel, Severity = x.CorrectedSeverity ?? x.Severity, x.Source, x.Confidence, x.Decision };
        var count = await f.CountAsync(c.Ct);
        var rows = await f.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Findings", new[] { "Inspection", "Created", "Defect", "Severity", "Found by", "Model confidence %", "Review" },
            rows.Select(x => new ModuleRecord(ModuleContext.Cells(x.Reference, x.CreatedAt, ModuleContext.Words(x.Code ?? x.RawLabel), x.Severity.ToString(), x.Source == QcFindingSource.Model ? "Camera model" : "Inspector",
                x.Confidence is { } k ? Math.Round(k * 100) : null, x.Decision.ToString()), $"/app/qc/{x.InspectionId}")).ToList(), page, size, count);
    }
}
