using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Planning;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>Production orders against their due dates, daily plans and the exceptions planning raised.</summary>
internal sealed class PlanningModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("planning", "Orders & planning", "Operations",
        "Which orders are on course for their due date, how plans move through approval, and what goes wrong.",
        new[] { Permissions.PlanningView }, new[] { ModuleFilters.Line, ModuleFilters.Style, ModuleFilters.Buyer },
        new[] { new ModuleRecordKind("orders", "Production orders"), new ModuleRecordKind("exceptions", "Planning exceptions") }, "/app/planning");

    private static readonly ProductionOrderStatus[] OpenStatuses = { ProductionOrderStatus.Planned, ProductionOrderStatus.InProgress, ProductionOrderStatus.OnHold };

    private static IQueryable<ProductionOrder> Orders(BunonBrainDbContext db, ModuleContext c)
    {
        var q = PlanningScope.Orders(db, c.Caller);
        if (c.FactoryId is { } f) q = q.Where(o => o.FactoryId == f);
        if (c.Filter.StyleId is { } s) q = q.Where(o => o.StyleId == s);
        if (c.Buyer is { } b) q = q.Where(o => o.Buyer == b);
        if (c.LineId is { } l) q = q.Where(o => db.ProductionAllocations.Any(a => a.OrderId == o.Id && a.LineId == l && a.Status != AllocationStatuses.Cancelled) || db.ProductionPlans.Any(p => p.OrderId == o.Id && p.LineId == l));
        return q;
    }

    private static IQueryable<ProductionException> Exceptions(BunonBrainDbContext db, ModuleContext c)
    {
        var q = PlanningScope.Exceptions(db, c.Caller).Where(e => e.SourceType == "REAL");
        if (c.FactoryId is { } f) q = q.Where(e => e.FactoryId == f);
        if (c.LineId is { } l) q = q.Where(e => e.LineId == l);
        if (c.Filter.StyleId is not null || c.Buyer is not null) { var orders = Orders(db, c).Select(o => o.Id); q = q.Where(e => e.OrderId != null && orders.Contains(e.OrderId.Value)); }
        return q;
    }

    private sealed record OrderRow(Guid Id, string Number, string? Buyer, string Style, int Quantity, DateOnly Due, ProductionOrderStatus Status, int Done, DateOnly? LastOutput);

    private static Task<List<OrderRow>> OrderRowsAsync(BunonBrainDbContext db, ModuleContext c) =>
        Orders(db, c).OrderBy(o => o.DueDate).ThenBy(o => o.OrderNumber).Take(ModuleContext.RowCap).Select(o => new OrderRow(o.Id, o.OrderNumber, o.Buyer,
            db.ProductionStyles.Where(s => s.Id == o.StyleId).Select(s => s.Code).FirstOrDefault() ?? "", o.Quantity, o.DueDate, o.Status,
            db.ProductionOutputEvents.Where(e => e.OrderId == o.Id && !e.IsSuperseded && e.Stage == ProductionStage.SewingOutput).Sum(e => (int?)e.Quantity) ?? 0,
            db.ProductionOutputEvents.Where(e => e.OrderId == o.Id && !e.IsSuperseded && e.Stage == ProductionStage.SewingOutput).Max(e => (DateOnly?)e.ProductionDate))).ToListAsync(c.Ct);

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var (a, b, p, q) = c.Bounds();
        var (from, to) = (c.From, c.To);
        var r = c.Round();
        var ordersT = r.Run(db => OrderRowsAsync(db, c));
        var exceptionsT = r.Run(db => Exceptions(db, c).Where(e => (e.DetectedAt >= a && e.DetectedAt < b) || (e.DetectedAt >= p && e.DetectedAt < q))
            .OrderByDescending(e => e.DetectedAt).Select(e => new { e.Type, e.Severity, e.Status, e.DetectedAt, e.ResolvedAt, e.AutoResolved, e.LineId }).Take(ModuleContext.RowCap).ToListAsync(ct));
        var openExceptionsT = r.Run(db => Exceptions(db, c).CountAsync(e => e.Status != ExceptionStatuses.Resolved, ct));
        var plansT = r.Run(db =>
        {
            var plans = PlanningScope.Plans(db, c.Caller).Where(x => x.PlanDate >= from && x.PlanDate <= to);
            if (c.FactoryId is { } f) plans = plans.Where(x => x.FactoryId == f);
            return plans.Select(x => new { x.PlanDate, x.Status, x.RevisionNo, x.SubmittedAt, x.ApprovedAt, x.PublishedAt }).ToListAsync(ct);
        });
        var recentT = r.Run(async db =>
        {
            var since = c.Today.AddDays(-45);
            var ids = Orders(db, c).Where(o => OpenStatuses.Contains(o.Status)).Select(o => o.Id);
            return (await db.ProductionOutputEvents.AsNoTracking().Where(e => ids.Contains(e.OrderId) && !e.IsSuperseded && e.Stage == ProductionStage.SewingOutput && e.ProductionDate >= since)
                .GroupBy(e => new { e.OrderId, e.ProductionDate }).Select(g => new { g.Key, N = g.Sum(x => x.Quantity) }).ToListAsync(ct))
                .ToLookup(x => x.Key.OrderId, x => new ForecastActual(x.Key.ProductionDate, x.N));
        });
        var loadT = r.Run(async db =>
        {
            var al = PlanningScope.Allocations(db, c.Caller).Where(x => x.Status != AllocationStatuses.Cancelled && x.Status != AllocationStatuses.Completed);
            if (c.FactoryId is { } f) al = al.Where(x => x.FactoryId == f);
            if (c.LineId is { } l) al = al.Where(x => x.LineId == l);
            return await al.GroupBy(x => x.LineId).Select(g => new { g.Key, N = g.Sum(x => x.Quantity), Name = db.ProductionLines.Where(x => x.Id == g.Key).Select(x => x.Name).FirstOrDefault() }).ToListAsync(ct);
        });
        await Task.WhenAll(ordersT, exceptionsT, openExceptionsT, plansT, recentT, loadT);

        var orders = c.Capped(ordersT.Result, "orders");
        var open = orders.Where(o => OpenStatuses.Contains(o.Status)).ToList();
        var overdue = open.Where(o => o.Due < c.Today && o.Done < o.Quantity).ToList();
        var estimates = open.ToDictionary(o => o.Id, o => ForecastRules.Completion(o.Quantity - o.Done, recentT.Result[o.Id], c.Today));
        var late = open.Where(o => estimates[o.Id] is { } e && e > o.Due).ToList();
        var ex = c.Capped(exceptionsT.Result, "exceptions").Select(e => (e.Type, e.Severity, e.Status, Day: c.Local(e.DetectedAt), Took: e.ResolvedAt - e.DetectedAt, e.LineId)).ToList();
        var exNow = ex.Where(e => c.InPeriod(e.Day)).ToList();
        var exOld = ex.Where(e => c.InPrev(e.Day)).ToList();
        double pieces = open.Sum(o => (double)o.Quantity), done = open.Sum(o => (double)Math.Min(o.Done, o.Quantity));

        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("planning.open", "Open orders", orders.Count == 0 ? null : open.Count, "orders", "Production orders planned, in progress or on hold, now (not limited to the period).",
                note: orders.Count == 0 ? null : $"{pieces - done:N0} pieces still to sew"),
            ModuleKpi.Ratio("planning.progress", "Sewn of open orders", done, pieces, "Good sewing output of the open orders ÷ their ordered pieces × 100, now.", better: ModuleKpi.Up),
            ModuleKpi.Of("planning.overdue", "Past their due date", orders.Count == 0 ? null : overdue.Count, "orders", "Open orders whose due date has passed and that aren't fully sewn, now.", better: ModuleKpi.Down),
            ModuleKpi.Of("planning.at_risk", "Estimated to finish late", open.Any(o => estimates[o.Id] is not null) ? late.Count : null, "orders",
                "Open orders whose remaining pieces, at the average of their last 7 recorded sewing days, end after the due date.", better: ModuleKpi.Down, kind: MetricKinds.Derived,
                note: "A statistical estimate; only orders with recent output have one."),
            ModuleKpi.Of("planning.exceptions", "Exceptions raised", exNow.Count, "exceptions", "Planning exceptions detected in the period.", c.Before(exOld.Count, exOld.Count > 0), ModuleKpi.Down, note: $"{openExceptionsT.Result} open now"),
            ModuleContext.Duration("planning.resolution", "Time to resolve", "Median time from detection to resolution of the exceptions raised in the period and resolved since.",
                exNow.Where(e => e.Took is not null).Select(e => e.Took!.Value), exOld.Where(e => e.Took is not null).Select(e => e.Took!.Value)),
        };
        var trend = c.Breakdown("planning-exceptions", "Exceptions over time", "exceptions", "Exceptions by the day they were detected and their type.", exNow.Select(e => (e.Day, e.Type, 1.0)), ModuleContext.Words);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var turnaround = plansT.Result.Where(x => x is { SubmittedAt: not null, ApprovedAt: not null }).Select(x => x.ApprovedAt!.Value - x.SubmittedAt!.Value).ToList();
        kpis.Add(ModuleContext.Duration("planning.plan_approval", "Daily plan approval", "Median time from submitting a daily plan to its approval, for plans dated in the period.", turnaround,
            note: $"{plansT.Result.Count} daily plans in the period"));

        var due = open.Where(o => o.Quantity > o.Done).GroupBy(o => (Month: new DateOnly(o.Due.Year, o.Due.Month, 1), Buyer: o.Buyer ?? "No buyer")).ToList();
        var buyers = due.GroupBy(g => g.Key.Buyer).OrderByDescending(g => g.Sum(x => x.Sum(o => o.Quantity - o.Done))).Select(g => g.Key).Take(6).ToList();
        var charts = new List<ModuleChart>
        {
            ModuleContext.Progress("planning-progress", "Open orders: sewn against ordered", "pieces", "Good sewing output of each open order against its ordered pieces; earliest due date first.",
                open.Select(o => (o.Id.ToString(), $"{o.Number} · due {o.Due:d MMM}", (double)o.Done, (double)o.Quantity))),
            ModuleContext.Donut("planning-status", "Orders by status", "orders", "All production orders in scope by their status now.", ModuleContext.Tally(orders.Select(o => o.Status.ToString()))),
            trend,
            ModuleContext.Pareto("planning-causes", "What goes wrong most", "exceptions", "Exceptions of the period by type, with the running share.", ModuleContext.Tally(exNow.Select(e => e.Type))),
            ModuleContext.Bars("planning-load", "Pieces allocated per line", "pieces", "Pieces of planned and active allocations per line, now.", loadT.Result.Select(x => (x.Key, x.Name ?? x.Key, (double)x.N)), ModuleFilters.Line),
            ModuleContext.StackedBy("planning-due", "Remaining pieces by due month", "pieces", "Pieces not sewn yet of open orders, by the month they are due and the buyer.", buyers.Select(x => new ModuleSeries(x, x)).ToList(),
                due.Select(g => g.Key.Month).Distinct().OrderBy(m => m).Select(m => (m.ToString("yyyy-MM"), Grains.Label(m, Grains.Month),
                    (IReadOnlyDictionary<string, double?>)buyers.ToDictionary(x => x, x => (double?)due.Where(g => g.Key.Month == m && g.Key.Buyer == x).Sum(g => g.Sum(o => Math.Max(0, o.Quantity - o.Done))))))),
            ModuleContext.Donut("planning-plans", "Daily plans by status", "plans", "Daily production plans dated in the period, every revision, by status.", ModuleContext.Tally(plansT.Result.Select(x => x.Status))),
        };
        var table = new ModuleTable("orders", "Open orders and estimated completion",
            new[] { "Order", "Buyer", "Style", "Ordered", "Sewn", "Progress %", "Due", "Estimated completion", "Days late (+) or early (−)" },
            open.Take(100).Select(o => ModuleContext.Cells(o.Number, o.Buyer, o.Style, o.Quantity, o.Done, AnalyticsMath.Pct(o.Done, o.Quantity), o.Due, estimates[o.Id],
                estimates[o.Id] is { } e ? e.DayNumber - o.Due.DayNumber : null)).ToList(), "The estimate continues the average of the order's last 7 recorded sewing days. Empty: fewer than 3 days recorded, or none in the last 14 days.");
        return new ModuleResult(kpis, charts, new[] { table }, null, new[]
        {
            "Order figures show the situation now; the period applies to exceptions and daily plans.",
            "On-time delivery can't be measured yet: orders have no shipped or completed date on record.",
        });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind == "orders")
        {
            var rows = await OrderRowsAsync(c.Db, c);
            return ModuleContext.Page(kind, "Production orders", new[] { "Order", "Buyer", "Style", "Ordered", "Sewn", "Due", "Status", "Last output" },
                rows.Select(o => new ModuleRecord(ModuleContext.Cells(o.Number, o.Buyer, o.Style, o.Quantity, o.Done, o.Due, ModuleContext.Words(o.Status.ToString()), o.LastOutput), $"/app/production/orders/{o.Id}")).ToList(), page, size);
        }
        if (kind != "exceptions") return null;
        var (a, b, _, _) = c.Bounds();
        var q = Exceptions(c.Db, c).Where(e => e.DetectedAt >= a && e.DetectedAt < b);
        var total = await q.CountAsync(c.Ct);
        var items = await q.OrderByDescending(e => e.DetectedAt).ThenBy(e => e.Id).Skip((page - 1) * size).Take(size)
            .Select(e => new { e.DetectedAt, e.Type, e.Severity, e.Status, e.Title, e.ResolvedAt, e.ResolutionNote }).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Planning exceptions", new[] { "Detected", "Type", "Severity", "Status", "Title", "Resolved", "Resolution" },
            items.Select(e => new ModuleRecord(ModuleContext.Cells(e.DetectedAt, ModuleContext.Words(e.Type), ModuleContext.Words(e.Severity), ModuleContext.Words(e.Status), e.Title, e.ResolvedAt, e.ResolutionNote), "/app/planning/exceptions")).ToList(), page, size, total);
    }
}
