using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Production;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// Sewing output recorded by people (production_output_events), the history most
/// factories really have; the production counters keep their own page. Corrected
/// (superseded) records never count.
/// </summary>
internal sealed class OutputModule : IAnalyticsModule
{
    private readonly ProductionOptions _options;
    public OutputModule(ProductionOptions options) { _options = options; }

    public ModuleDefinition Definition { get; } = new("output", "Production output", "Operations",
        "What the sewing lines produced against plan, where they lose time, and what the coming days look like.",
        new[] { Permissions.ProductionView }, new[] { ModuleFilters.Line, ModuleFilters.Style, ModuleFilters.Buyer },
        new[] { new ModuleRecordKind("output", "Output records") }, "/app/production");

    /// <summary>Counted output records in the caller's lines, with the line, style and buyer filters (no dates).</summary>
    internal static IQueryable<ProductionOutputEvent> Events(BunonBrainDbContext db, ModuleContext c)
    {
        var lines = ProductionScope.LineIds(db, c.Caller, c.FactoryId);
        var q = db.ProductionOutputEvents.AsNoTracking().Where(e => !e.IsSuperseded && e.Stage == ProductionStage.SewingOutput && lines.Contains(e.LineId));
        if (c.LineId is { } l) q = q.Where(e => e.LineId == l);
        if (c.Filter.StyleId is { } s) q = q.Where(e => db.ProductionOrders.Any(o => o.Id == e.OrderId && o.StyleId == s));
        if (c.Buyer is { } b) q = q.Where(e => db.ProductionOrders.Any(o => o.Id == e.OrderId && o.Buyer == b));
        return q;
    }

    internal static IQueryable<ProductionOutputEvent> Dated(BunonBrainDbContext db, ModuleContext c)
    {
        var (a, b) = (c.From, c.To);
        var (p, q) = c.PrevOrNever;
        return Events(db, c).Where(e => (e.ProductionDate >= a && e.ProductionDate <= b) || (e.ProductionDate >= p && e.ProductionDate <= q));
    }

    private static IQueryable<ProductionOutputEvent> Current(BunonBrainDbContext db, ModuleContext c)
    {
        var (a, b) = (c.From, c.To);
        return Events(db, c).Where(e => e.ProductionDate >= a && e.ProductionDate <= b);
    }

    private sealed record Row(DateOnly Day, string Line, Guid Order, int Good, int Rework, int Reject, double Downtime);
    private sealed record Timed(DateOnly Day, string Line, Guid Style, int Good, int? Operators, DateTime Start, DateTime End, double? Downtime, int Rework, int Reject);
    private sealed record Reason(string? Name, double Minutes, int Times);

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var r = c.Round();
        var rowsT = r.Run(async db => (await Dated(db, c).GroupBy(e => new { e.ProductionDate, e.LineId, e.OrderId })
            .Select(g => new { g.Key, Good = g.Sum(x => x.Quantity), Rework = g.Sum(x => x.ReworkQuantity), Reject = g.Sum(x => x.RejectQuantity), Down = g.Sum(x => x.DowntimeMinutes ?? 0) }).ToListAsync(ct))
            .Select(x => new Row(x.Key.ProductionDate, x.Key.LineId, x.Key.OrderId, x.Good, x.Rework, x.Reject, (double)x.Down)).ToList());
        // Plans are per line: with a style or buyer chosen, the line's plan would cover other orders too.
        var planned = c.Filter.StyleId is null && c.Buyer is null;
        var targetsT = r.Run(async db =>
        {
            if (!planned) return new Dictionary<string, PlanTargets.LineTarget>();
            var lines = c.LineId is { } l ? new List<string> { l } : await ProductionScope.LineIds(db, c.Caller, c.FactoryId).ToListAsync(ct);
            return (await new PlanTargets(db, _options).ForLinesAsync(lines, c.Base.Period, c.Now, ct)).ToDictionary(x => x.Key, x => x.Value);
        });
        var reasonsT = r.Run(async db => c.Headline ? new List<Reason>() : (await Current(db, c).Where(e => e.DowntimeMinutes > 0)
            .GroupBy(e => e.DowntimeReason).Select(g => new { g.Key, N = g.Sum(x => x.DowntimeMinutes ?? 0), Times = g.Count() }).ToListAsync(ct)).Select(x => new Reason(x.Key, (double)x.N, x.Times)).ToList());
        var timedT = r.Run(async db => (await (from e in Dated(db, c)
                                               join o in db.ProductionOrders on e.OrderId equals o.Id
                                               orderby e.IntervalStartUtc descending
                                               select new { e.ProductionDate, e.LineId, o.StyleId, e.Quantity, e.OperatorsPresent, e.IntervalStartUtc, e.IntervalEndUtc, e.DowntimeMinutes, e.ReworkQuantity, e.RejectQuantity })
            .Take(ModuleContext.RowCap).ToListAsync(ct)).Select(x => new Timed(x.ProductionDate, x.LineId, x.StyleId, x.Quantity, x.OperatorsPresent, x.IntervalStartUtc, x.IntervalEndUtc, (double?)x.DowntimeMinutes, x.ReworkQuantity, x.RejectQuantity)).ToList());
        var stylesT = r.Run(db => ProductionScope.Styles(db, c.Caller, c.FactoryId).Include(s => s.Operations).ToListAsync(ct));
        var calT = r.Run(db => new ProductionReadModel(db, _options).CalendarAsync(ct));
        var namesT = r.Run(db => ProductionScope.Lines(db, c.Caller, c.FactoryId).Select(l => new { l.Id, l.Name }).ToDictionaryAsync(l => l.Id, l => l.Name, ct));
        var ordersT = r.Run(db =>
        {
            var ids = Dated(db, c).Select(e => e.OrderId);
            return db.ProductionOrders.AsNoTracking().Where(o => ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.StyleId, ct);
        });
        // The forecast looks at the last finished days, whatever period the page shows.
        var since = c.Today.AddDays(-120);
        var recentT = r.Run(async db => c.Headline ? new List<ForecastActual>() : (await Events(db, c).Where(e => e.ProductionDate >= since).GroupBy(e => e.ProductionDate)
            .Select(g => new { g.Key, N = g.Sum(x => x.Quantity) }).ToListAsync(ct)).Select(x => new ForecastActual(x.Key, x.N)).ToList());
        var holidaysT = r.Run(async db =>
        {
            Guid? one = c.FactoryId ?? (c.Caller.FactoryIds.Count == 1 ? c.Caller.FactoryIds.First() : null);
            if (c.Headline || one is not { } f) return new HashSet<DateOnly>();
            var today = c.Today;
            return (await db.FactoryHolidays.AsNoTracking().Where(h => h.FactoryId == f && h.Date >= today).Select(h => h.Date).ToListAsync(ct)).ToHashSet();
        });
        await Task.WhenAll(rowsT, targetsT, reasonsT, timedT, stylesT, calT, namesT, ordersT, recentT, holidaysT);

        var now = rowsT.Result.Where(x => c.InPeriod(x.Day)).ToList();
        var old = rowsT.Result.Where(x => c.InPrev(x.Day)).ToList();
        var names = namesT.Result;
        string Line(string id) => names.GetValueOrDefault(id, id);
        var styles = stylesT.Result.ToDictionary(s => s.Id);
        var smv = styles.ToDictionary(s => s.Key, s => StyleSmv.Resolve(s.Value.ApprovedSmv, s.Value.Operations.Select(o => o.Smv)).Smv);
        var timed = c.Capped(timedT.Result, "output records");
        var cal = calT.Result;
        double? Efficiency(Func<DateOnly, bool> pick, string? line = null) => EfficiencyCalculator.Calculate(
            timed.Where(x => pick(x.Day) && (line is null || x.Line == line))
                .Select(x => new EfficiencyInput(x.Good, smv.GetValueOrDefault(x.Style), x.Operators, x.Start, x.End, x.Downtime)),
            cal.BreakMinutesWithin).EfficiencyPct;
        OeeResult Oee(Func<DateOnly, bool> pick, string? line = null) => OeeCalculator.Calculate(
            timed.Where(x => pick(x.Day) && (line is null || x.Line == line))
                .Select(x => new OeeInput(new EfficiencyInput(x.Good, smv.GetValueOrDefault(x.Style), x.Operators, x.Start, x.End, x.Downtime), x.Rework, x.Reject)),
            cal.BreakMinutesWithin);
        var oee = Oee(c.InPeriod);
        var oeeBefore = c.Prev is null ? null : Oee(c.InPrev);

        double good = now.Sum(x => x.Good), prevGood = old.Sum(x => x.Good);
        double rework = now.Sum(x => x.Rework), reject = now.Sum(x => x.Reject);
        double prevRework = old.Sum(x => x.Rework), prevReject = old.Sum(x => x.Reject);
        var days = rowsT.Result.GroupBy(x => x.Day).ToDictionary(g => g.Key, g => (double)g.Sum(x => x.Good));
        var dayTotals = days.Where(x => c.InPeriod(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        var prevDays = days.Where(x => c.InPrev(x.Key)).Select(x => x.Value).ToList();
        var targets = targetsT.Result;
        var plannedByDay = new Dictionary<DateOnly, double>();
        foreach (var t in targets.Values) foreach (var (d, v) in t.PlannedByDay) plannedByDay[d] = plannedByDay.GetValueOrDefault(d) + v;
        double plan = targets.Values.Sum(t => t.Planned);
        double onPlan = now.Where(x => targets.ContainsKey(x.Line)).Sum(x => x.Good);

        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("output.good", "Good output", now.Count == 0 ? null : good, "pieces", "Sum of good pieces at sewing output; a corrected record counts once, at its corrected value.", c.Before(prevGood, old.Count > 0), ModuleKpi.Up),
            ModuleKpi.Ratio("output.achievement", "Plan achievement", onPlan, plan, "Good pieces of planned lines ÷ pieces their active or completed production plans schedule in the period × 100.", better: ModuleKpi.Up,
                note: !planned ? "Plans are per line: clear the style and buyer filters to compare." : plan > 0 ? null : "No production plan covers these lines and dates."),
            ModuleKpi.Of("output.per_day", "Average per working day", ModuleMath.Average(dayTotals.Values), "pieces", "Good pieces ÷ days that have output records.", c.Prev is null ? null : ModuleMath.Average(prevDays), ModuleKpi.Up, MetricKinds.Derived,
                dayTotals.Count > 0 ? $"{dayTotals.Count} working days; median {ModuleMath.Median(dayTotals.Values):N0}, lowest {dayTotals.Values.Min():N0}, highest {dayTotals.Values.Max():N0}" : null),
            ModuleKpi.Of("output.efficiency", "Line efficiency", Efficiency(c.InPeriod), "%", "Earned minutes (good pieces × the style's SMV) ÷ available minutes (operators present × time worked, breaks excluded) × 100.",
                c.Prev is null ? null : Efficiency(c.InPrev), ModuleKpi.Up, MetricKinds.Derived, "Only records with operators present and a style with an SMV."),
            ModuleKpi.Ratio("output.rework_rate", "Rework rate", rework, good + rework + reject, "Rework pieces ÷ (good + rework + rejected) × 100.", prevRework, prevGood + prevRework + prevReject, ModuleKpi.Down),
            ModuleKpi.Ratio("output.reject_rate", "Reject rate", reject, good + rework + reject, "Rejected pieces ÷ (good + rework + rejected) × 100.", prevReject, prevGood + prevRework + prevReject, ModuleKpi.Down),
            ModuleKpi.Of("output.downtime", "Recorded downtime", now.Count == 0 ? null : now.Sum(x => x.Downtime), "minutes", "Sum of the downtime minutes entered with the output records.", c.Before(old.Sum(x => x.Downtime), old.Count > 0), ModuleKpi.Down),
            ModuleKpi.Of("output.oee", "OEE", oee.OeePct, "%", "Availability × performance × quality, all three from the same output records.", oeeBefore?.OeePct, ModuleKpi.Up, MetricKinds.Derived,
                "Only records with operators present and a style with an SMV. Time comes from what people recorded, not from machine sensors."),
            ModuleKpi.Of("output.oee_availability", "OEE: availability", oee.AvailabilityPct, "%", "(Available operator-minutes − recorded downtime) ÷ available operator-minutes × 100; breaks excluded.", oeeBefore?.AvailabilityPct, ModuleKpi.Up, MetricKinds.Derived,
                oee.AvailabilityPct is null ? null : "A record without downtime entered counts as no stop."),
            ModuleKpi.Of("output.oee_performance", "OEE: performance", oee.PerformancePct, "%", "Good pieces × the style's SMV ÷ operator-minutes left after downtime × 100.", oeeBefore?.PerformancePct, ModuleKpi.Up, MetricKinds.Derived),
            ModuleKpi.Of("output.oee_quality", "OEE: quality", oee.QualityPct, "%", "Good pieces ÷ (good + rework + rejected) × 100.", oeeBefore?.QualityPct, ModuleKpi.Up, MetricKinds.Derived),
        };

        var trend = c.Trend("output-trend", "Output over time", "pieces", "Good pieces per period at sewing output. A gap means no output was recorded, not zero.", "Good output", days, zero: false, average: true);
        if (plan > 0)
        {
            var p = c.Bucket(plannedByDay, false);
            trend = trend with
            {
                Series = trend.Series.Append(new ModuleSeries("target", "Planned", SeriesRoles.Target)).ToList(),
                Points = trend.Points.Select((x, i) => x with { Values = new Dictionary<string, double?>(x.Values) { ["target"] = p[i] is { } v ? Math.Round(v) : null } }).ToList(),
            };
        }
        c.Uneven(dayTotals.Count, prevDays.Count, "output records");
        c.Stopped(dayTotals.Keys, "output record", plan > 0 ? "The plan for those days still counts, so plan achievement may look lower than it really was." : null);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        // Days ahead are left empty, so the running total doesn't look flat.
        List<double?> Running(IReadOnlyDictionary<DateOnly, double> values, DateOnly until)
        {
            double sum = 0;
            var per = c.Bucket(values, true);
            return c.Buckets.Select((b, i) => { sum += per[i] ?? 0; return b > until ? (double?)null : Math.Round(sum); }).ToList();
        }
        var runSeries = new List<ModuleSeries> { new("actual", "Good output") };
        var runColumns = new List<IReadOnlyList<double?>> { Running(dayTotals, c.Today) };
        if (plan > 0) { runSeries.Add(new("target", "Planned", SeriesRoles.Target)); runColumns.Add(Running(plannedByDay, c.To)); }

        var byLine = now.GroupBy(x => x.Line).Select(g => (Id: g.Key, Rows: g.ToList())).OrderByDescending(g => g.Rows.Sum(x => x.Good)).ToList();
        var styleOf = ordersT.Result;
        string StyleName(Guid id) => styles.TryGetValue(id, out var s) ? $"{s.Code} · {s.Name}" : "Unknown style";
        var byStyle = now.Where(x => styleOf.ContainsKey(x.Order)).GroupBy(x => styleOf[x.Order]).ToList();
        var hours = timed.Where(x => c.InPeriod(x.Day)).Select(x => (x.Line, x.Day, Hour: c.LocalHour(x.Start), x.Good)).ToList();
        var hourCells = hours.GroupBy(h => (h.Line, h.Hour)).ToDictionary(g => g.Key, g => Math.Round((double)g.Sum(x => x.Good) / g.Select(x => x.Day).Distinct().Count(), 1));
        var hourCols = hours.Select(h => h.Hour).Distinct().OrderBy(h => h).Select(h => (h.ToString(), $"{h:00}:00")).ToList();

        var charts = new List<ModuleChart>
        {
            trend,
            c.Over("output-cumulative", "Running total against plan", ChartTypes.Area, "pieces", "Good pieces added up from the first day of the period; the plan the same way.", runSeries, runColumns),
            ModuleContext.Progress("output-achievement", "Achievement by line", "pieces", "Good pieces against the pieces the line's plans schedule in the period.",
                targets.Select(t => (Key: t.Key, Label: Line(t.Key), Actual: now.Where(x => x.Line == t.Key).Sum(x => (double)x.Good), Target: (double)t.Value.Planned))
                    .Where(x => x.Target > 0).OrderBy(x => x.Actual / x.Target), ModuleFilters.Line, "Furthest behind first."),
            ModuleContext.Bars("output-lines", "Output by line", "pieces", "Good pieces per line.", byLine.Select(g => (g.Id, Line(g.Id), g.Rows.Sum(x => (double)x.Good))), ModuleFilters.Line),
            ModuleContext.Bars("output-styles", "Output by style", "pieces", "Good pieces per style of the production order.", byStyle.Select(g => (g.Key.ToString(), StyleName(g.Key), g.Sum(x => (double)x.Good))), ModuleFilters.Style),
            ModuleContext.Pareto("output-downtime", "Why lines stopped", "minutes", "Recorded downtime minutes by the reason entered, with the running share.",
                reasonsT.Result.Select(x => (x.Name ?? "", string.IsNullOrWhiteSpace(x.Name) ? "No reason given" : x.Name, x.Minutes)),
                reasonsT.Result.Count > 0 ? $"{reasonsT.Result.Sum(x => x.Times)} stoppages." : null),
            ModuleContext.Heat("output-hours", "Hourly pace by line", "pieces", "Average good pieces per hour slot over the days the line recorded that slot (factory time).", byLine.Select(g => (g.Id, Line(g.Id))).ToList(), hourCols,
                (l, h) => hourCells.TryGetValue((l, int.Parse(h)), out var v) ? v : null, "Shows when a line slows down, not why."),
        };

        double? Share(double a, double b) => AnalyticsMath.Pct(a, b);
        var tables = new List<ModuleTable>
        {
            new("lines", "Line performance", new[] { "Line", "Good", "Planned", "Achievement %", "Efficiency %", "Rework %", "Reject %", "Downtime min", "Working days", "Change %" },
                byLine.Select(g =>
                {
                    double q = g.Rows.Sum(x => x.Good), w = g.Rows.Sum(x => x.Rework), j = g.Rows.Sum(x => x.Reject);
                    double t = targets.TryGetValue(g.Id, out var target) ? target.Planned : 0;
                    var before = old.Where(x => x.Line == g.Id).Sum(x => (double)x.Good);
                    return (IReadOnlyList<object?>)new object?[] { Line(g.Id), q, t > 0 ? Math.Round(t) : null, Share(q, t), Efficiency(c.InPeriod, g.Id), Share(w, q + w + j), Share(j, q + w + j),
                        g.Rows.Sum(x => x.Downtime), g.Rows.Select(x => x.Day).Distinct().Count(), ModuleMath.ChangePct(q, before) };
                }).ToList()),
            new("oee", "OEE by line", new[] { "Line", "Availability %", "Performance %", "Quality %", "OEE %" },
                byLine.Select(g =>
                {
                    var o = Oee(c.InPeriod, g.Id);
                    return (IReadOnlyList<object?>)new object?[] { Line(g.Id), o.AvailabilityPct, o.PerformancePct, o.QualityPct, o.OeePct };
                }).ToList()),
            new("styles", "Style performance", new[] { "Style", "Good", "Per working day", "Rework %", "Reject %", "Lines", "SMV" },
                byStyle.OrderByDescending(g => g.Sum(x => x.Good)).Select(g =>
                {
                    double q = g.Sum(x => x.Good), w = g.Sum(x => x.Rework), j = g.Sum(x => x.Reject);
                    return (IReadOnlyList<object?>)new object?[] { StyleName(g.Key), q, Math.Round(q / Math.Max(1, g.Select(x => x.Day).Distinct().Count())), Share(w, q + w + j), Share(j, q + w + j),
                        g.Select(x => x.Line).Distinct().Count(), smv.GetValueOrDefault(g.Key) };
                }).ToList()),
        };
        var forecast = ForecastRules.Build("Output in the coming working days", "pieces", recentT.Result, c.Today, holidaysT.Result);
        return new ModuleResult(kpis, charts, tables, forecast, new[]
        {
            "Output here is what people recorded. Machine-counted output is on the Production counters page; the two are never added together.",
            "Plan achievement counts only lines that have an active or completed production plan.",
        });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind != "output") return null;
        var r = c.Round();
        var totalT = r.Run(db => Current(db, c).CountAsync(c.Ct));
        var rowsT = r.Run(db => (from e in Current(db, c)
                                 join o in db.ProductionOrders on e.OrderId equals o.Id
                                 join s in db.ProductionStyles on o.StyleId equals s.Id
                                 orderby e.IntervalStartUtc descending, e.LineId, e.Id
                                 select new { e.ProductionDate, e.IntervalStartUtc, Line = db.ProductionLines.Where(l => l.Id == e.LineId).Select(l => l.Name).FirstOrDefault(), o.OrderNumber, OrderId = o.Id, Style = s.Code,
                                     e.Quantity, e.ReworkQuantity, e.RejectQuantity, e.OperatorsPresent, e.DowntimeMinutes, e.DowntimeReason })
            .Skip((page - 1) * size).Take(size).ToListAsync(c.Ct));
        await Task.WhenAll(totalT, rowsT);
        return new ModuleRecordsDto(kind, "Output records", new[] { "Date", "Hour", "Line", "Order", "Style", "Good", "Rework", "Reject", "Operators", "Downtime min", "Reason" },
            rowsT.Result.Select(x => new ModuleRecord(new object?[] { x.ProductionDate, $"{c.LocalHour(x.IntervalStartUtc):00}:00", x.Line, x.OrderNumber, x.Style, x.Quantity,
                x.ReworkQuantity, x.RejectQuantity, x.OperatorsPresent, x.DowntimeMinutes, x.DowntimeReason }, $"/app/production/orders/{x.OrderId}")).ToList(), page, size, totalT.Result);
    }
}
