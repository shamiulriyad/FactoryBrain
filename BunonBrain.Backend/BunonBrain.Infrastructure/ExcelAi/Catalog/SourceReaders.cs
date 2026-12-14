using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Documents;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Analytics;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.Monitoring;
using BunonBrain.Application.Planning;
using BunonBrain.Application.Production;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Analytics;
using BunonBrain.Infrastructure.Attendance;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Monitoring;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Catalog;

// Readers for the catalog sources. Each one starts from the module's own scope
// helper (the same query the module's pages use), narrows it to the chosen
// factory and period, and for line-scoped callers drops every row of a line
// they don't hold. Rows come back in the catalog's column order, with numbers
// as decimal, dates as DateOnly and flags as bool — never more columns than
// the catalog allows.

/// <summary>Everything a reader needs: who asks, for which factory and period, and the factory's clock.</summary>
internal sealed record SourceReadContext(
    BunonBrainDbContext Db, AccessContext Caller, Factory Factory, DateOnly From, DateOnly To, FactoryClock Clock, DateTimeOffset Now, string DataSource)
{
    public (DateTimeOffset Start, DateTimeOffset End) Window => (Clock.DayWindow(From).Start, Clock.DayWindow(To).End);
    public DateOnly Today => Clock.Today(Now);
    public DateOnly LocalDate(DateTimeOffset at) => AttendanceCalculator.LocalDate(at, Clock.Zone);
    public DateOnly LocalDate(DateTime utc) => LocalDate(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));
    /// <summary>A row of this line may be shown: everyone except line-scoped callers outside their lines (rows without a line are theirs only when the module said so).</summary>
    public bool LineOk(string? lineId, bool allowNoLine = false) =>
        !Caller.IsLineScoped || (lineId is null ? allowNoLine : Caller.LineIds.Contains(lineId));
    public List<string> Lines => Caller.LineIds.ToList();
}

/// <param name="AsOf">When the newest record behind the rows was written; null when there is none.</param>
/// <param name="Capped">The read stopped at <see cref="DataCatalog.MaxRawRows"/>: the result is incomplete.</param>
internal sealed record SourceRows(List<object?[]> Rows, DateTimeOffset? AsOf, bool Capped, List<string> Notes);

internal interface ISourceReader
{
    string SourceId { get; }
    Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct);
    /// <summary>When the source's data (in the caller's scope) last changed, for the catalog's "last updated".</summary>
    Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct);
}

internal static class R
{
    public const int Cap = DataCatalog.MaxRawRows;
    public static decimal? N(int? v) => v;
    public static decimal? N(double? v) => v is { } d && !double.IsNaN(d) && !double.IsInfinity(d) ? Math.Round((decimal)d, 4) : null;
    public static decimal Hours(double seconds) => Math.Round((decimal)seconds / 3600m, 2);
    public static decimal HoursFromMinutes(int minutes) => Math.Round(minutes / 60m, 2);
    public static DateTimeOffset? Utc(DateTime? v) => v is { } d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;
    public static DateTimeOffset? Max(params DateTimeOffset?[] xs) => xs.Where(x => x is not null).DefaultIfEmpty(null).Max();
    public static string Upper(string enumName) =>
        string.Concat(enumName.Select((ch, i) => i > 0 && char.IsUpper(ch) ? "_" + ch : ch.ToString())).ToUpperInvariant();
    public static SourceRows Of(List<object?[]> rows, DateTimeOffset? asOf, bool capped, params string[] notes)
    {
        var n = notes.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (capped) n.Add($"Only the first {Cap} records were read: shorten the period or add filters for a complete result.");
        return new SourceRows(capped ? rows.Take(Cap).ToList() : rows, asOf, capped, n);
    }
}

// ── production.targets_and_counts ──────────────────────────────────────────

internal sealed class ProductionTargetsReader : ISourceReader
{
    public string SourceId => DataCatalog.ProductionTargets;

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        // The same items the planning monitor and the Home cards read: PUBLISHED plans only.
        var q = from i in db.DailyPlanItems.AsNoTracking()
                join p in db.DailyProductionPlans.AsNoTracking() on i.PlanId equals p.Id
                where p.FactoryId == c.Factory.Id && p.Status == PlanStatuses.Published && i.PlanDate >= c.From && i.PlanDate <= c.To
                select new { Item = i, p.PublishedAt };
        if (c.Caller.IsLineScoped) { var ls = c.Lines; q = q.Where(x => ls.Contains(x.Item.LineId)); }
        var loaded = await q.OrderBy(x => x.Item.PlanDate).ThenBy(x => x.Item.LineId).Take(R.Cap + 1).ToListAsync(ct);
        var capped = loaded.Count > R.Cap;
        var items = loaded.Take(R.Cap).Select(x => x.Item).ToList();

        var evals = await new PlanProgressCalculator(db).EvaluateAsync(c.Factory.Id, items, c.Clock, c.DataSource, c.Now, ct);
        var orderIds = items.Select(i => i.OrderId).Distinct().ToList();
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).Select(o => new { o.Id, o.OrderNumber, o.Buyer }).ToDictionaryAsync(o => o.Id, ct);
        var lineIds = items.Select(i => i.LineId).Distinct().ToList();
        var lineNames = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var shiftNames = c.Clock.Shifts.ToDictionary(s => s.Id, s => s.Name);

        var rows = evals.Where(e => c.LineOk(e.Item.LineId)).Select(e =>
        {
            var o = orders.GetValueOrDefault(e.Item.OrderId);
            return new object?[]
            {
                e.Item.PlanDate, e.Item.LineId, lineNames.GetValueOrDefault(e.Item.LineId, e.Item.LineId), shiftNames.GetValueOrDefault(e.Item.ShiftId),
                o?.OrderNumber, o?.Buyer, (decimal)e.Item.TargetQuantity, R.N(e.Progress.Actual), e.Progress.Basis, e.Progress.State,
            };
        }).ToList();
        var asOf = R.Max(loaded.Select(x => x.PublishedAt).Concat(evals.Select(e => e.Reading?.LastEventAt)).ToArray());
        var notes = new List<string>();
        if (c.DataSource == "SIMULATED") notes.Add("SIMULATED data: not real production. Manual output records are ignored.");
        if (rows.Count == 0) notes.Add("No published plan has items for this period and scope.");
        return R.Of(rows, asOf, capped, notes.ToArray());
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) =>
        await c.Db.DailyProductionPlans.AsNoTracking().Where(p => p.FactoryId == c.Factory.Id && p.Status == PlanStatuses.Published).MaxAsync(p => p.PublishedAt, ct);
}

// ── production.plans_and_allocations ───────────────────────────────────────

internal sealed class ProductionPlansReader : ISourceReader
{
    public string SourceId => DataCatalog.ProductionPlans;

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        var allocs = await PlanningScope.Allocations(db, c.Caller).Where(a => a.FactoryId == c.Factory.Id && a.PlannedStart <= c.To && a.PlannedEnd >= c.From)
            .OrderBy(a => a.PlannedStart).ThenBy(a => a.LineId).Take(R.Cap + 1).ToListAsync(ct);
        var capped = allocs.Count > R.Cap;
        allocs = allocs.Take(R.Cap).ToList();
        var orderIds = allocs.Select(a => a.OrderId).Distinct().ToList();
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        var styleIds = orders.Values.Select(o => o.StyleId).Distinct().ToList();
        var styles = await db.ProductionStyles.AsNoTracking().Include(s => s.Operations).Where(s => styleIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var lineIds = allocs.Select(a => a.LineId).Distinct().ToList();
        var lineNames = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var capacity = await db.LineCapacitySettings.AsNoTracking().Where(s => s.FactoryId == c.Factory.Id && lineIds.Contains(s.LineId)).ToDictionaryAsync(s => s.LineId, ct);

        var rows = allocs.Where(a => c.LineOk(a.LineId)).Select(a =>
        {
            var o = orders.GetValueOrDefault(a.OrderId);
            var st = o is null ? null : styles.GetValueOrDefault(o.StyleId);
            var (smv, basis) = st is null ? ((double?)null, SmvBasis.Missing) : StyleSmv.Resolve(st.ApprovedSmv, st.Operations.Select(x => x.Smv));
            var cap = capacity.GetValueOrDefault(a.LineId);
            return new object?[]
            {
                o?.OrderNumber, o?.Buyer, st?.Code, R.N(smv), R.Upper(basis.ToString()), a.LineId, lineNames.GetValueOrDefault(a.LineId, a.LineId), (decimal)a.Quantity,
                a.PlannedStart, a.PlannedEnd, a.Status, a.Priority, a.OverAllocated, R.N(cap?.PlannedOperators), R.N(cap?.EfficiencyPct),
                o is null ? null : (decimal?)o.Quantity, o?.DueDate,
            };
        }).ToList();
        return R.Of(rows, allocs.Count == 0 ? null : allocs.Max(a => a.UpdatedAt), capped);
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) =>
        await PlanningScope.Allocations(c.Db, c.Caller).Where(a => a.FactoryId == c.Factory.Id).MaxAsync(a => (DateTimeOffset?)a.UpdatedAt, ct);
}

// ── orders.pos_and_milestones ──────────────────────────────────────────────

internal sealed class OrdersReader : ISourceReader
{
    public string SourceId => DataCatalog.Orders;

    private static IQueryable<MerchOrder> Scoped(SourceReadContext c)
    {
        var db = c.Db;
        var q = db.MerchOrders.AsNoTracking().Where(o => o.FactoryId == c.Factory.Id);
        if (c.Caller.IsLineScoped)
        {
            // A line supervisor sees the buyer orders produced on their lines.
            var ls = c.Lines;
            q = q.Where(o => o.ProductionOrderId != null && db.ProductionAllocations.Any(a => a.OrderId == o.ProductionOrderId && ls.Contains(a.LineId)));
        }
        return q;
    }

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        var scoped = Scoped(c);
        var orders = await scoped.Where(o => o.DeliveryDate != null && o.DeliveryDate >= c.From && o.DeliveryDate <= c.To)
            .OrderBy(o => o.DeliveryDate).ThenBy(o => o.Reference).Take(R.Cap + 1).ToListAsync(ct);
        var capped = orders.Count > R.Cap;
        orders = orders.Take(R.Cap).ToList();
        var undated = await scoped.CountAsync(o => o.DeliveryDate == null, ct);
        var ids = orders.Select(o => o.Id).ToList();
        var milestones = (await db.MerchMilestones.AsNoTracking().Where(m => ids.Contains(m.OrderId)).ToListAsync(ct)).GroupBy(m => m.OrderId).ToDictionary(g => g.Key, g => g.ToList());
        var conflicts = await db.MerchConflicts.AsNoTracking().Where(x => ids.Contains(x.OrderId) && x.Status == MerchConflictStatus.Open)
            .GroupBy(x => x.OrderId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var poIds = orders.Where(o => o.ProductionOrderId != null).Select(o => o.ProductionOrderId!.Value).Distinct().ToList();
        var pos = await db.ProductionOrders.AsNoTracking().Where(p => poIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.OrderNumber, ct);
        var today = c.Today;

        var rows = orders.Select(o =>
        {
            var ms = milestones.GetValueOrDefault(o.Id) ?? new List<MerchMilestone>();
            var next = ms.Where(m => m.Status == MerchMilestoneStatus.Pending).OrderBy(m => m.DueDate).FirstOrDefault();
            decimal? value = o.Quantity is { } qn && o.UnitPrice is { } up ? qn * up : null;
            return new object?[]
            {
                o.Reference, o.Buyer, o.BuyerOrderNumber, o.StyleRef, R.N(o.Quantity), o.Unit, o.Currency, o.UnitPrice, value, o.DeliveryDate,
                o.DeliveryDate is { } d ? (decimal?)(d.DayNumber - today.DayNumber) : null, R.Upper(o.Status.ToString()),
                (decimal)ms.Count, (decimal)ms.Count(m => m.Status != MerchMilestoneStatus.Pending),
                (decimal)ms.Count(m => m.Status == MerchMilestoneStatus.Pending && m.DueDate < today),
                next?.Name, next?.DueDate, (decimal)conflicts.GetValueOrDefault(o.Id),
                o.ProductionOrderId is { } pid ? pos.GetValueOrDefault(pid) : null,
            };
        }).ToList();
        return R.Of(rows, R.Max(orders.Select(o => R.Utc(o.UpdatedAt)).ToArray()), capped,
            undated > 0 ? $"{undated} order(s) without a delivery date are not in any period." : "");
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) =>
        R.Utc(await Scoped(c).MaxAsync(o => (DateTime?)o.UpdatedAt, ct));
}

// ── quality.inspections ────────────────────────────────────────────────────

internal sealed class QualityReader : ISourceReader
{
    public string SourceId => DataCatalog.Quality;

    private static IQueryable<QcInspection> Scoped(SourceReadContext c)
    {
        var q = c.Db.QcInspections.AsNoTracking().Where(i => i.FactoryId == c.Factory.Id
            && (i.Status == QcInspectionStatus.Completed || i.Status == QcInspectionStatus.Reviewed));
        if (c.Caller.IsLineScoped) { var ls = c.Lines; q = q.Where(i => i.LineId != null && ls.Contains(i.LineId)); }
        return q;
    }

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        var (start, end) = c.Window;
        var (s, e) = (start.UtcDateTime, end.UtcDateTime);
        var inspections = await Scoped(c).Where(i => i.CreatedAt >= s && i.CreatedAt < e)
            .OrderBy(i => i.CreatedAt).Select(i => new { i.Id, i.Reference, i.LineId, i.Stage, i.ProductType, i.ProductionOrder, i.Outcome, i.CreatedAt, i.UpdatedAt })
            .Take(R.Cap + 1).ToListAsync(ct);
        var capped = inspections.Count > R.Cap;
        inspections = inspections.Take(R.Cap).ToList();
        var ids = inspections.Select(i => i.Id).ToList();
        // A finding a reviewer rejected is not a defect; a corrected one counts as corrected.
        var findings = await db.Set<QcInspectionFinding>().AsNoTracking().Where(f => ids.Contains(f.InspectionId) && f.Decision != QcFindingDecision.Rejected)
            .Select(f => new { f.InspectionId, Code = f.CorrectedCategoryCode ?? f.CategoryCode, Severity = f.CorrectedSeverity ?? f.Severity }).ToListAsync(ct);
        var names = await db.Set<QcDefectCategory>().AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Name, ct);
        var byInspection = findings.GroupBy(f => f.InspectionId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<object?[]>();
        foreach (var i in inspections.Where(i => c.LineOk(i.LineId)))
        {
            var common = new object?[] { c.LocalDate(i.CreatedAt), i.Reference, i.LineId, R.Upper(i.Stage.ToString()), i.ProductType, i.ProductionOrder, i.Outcome is { } o ? R.Upper(o.ToString()) : null };
            var fs = byInspection.GetValueOrDefault(i.Id);
            if (fs is null || fs.Count == 0) { rows.Add(common.Concat(new object?[] { null, null, 0m, 0m, 0m, 0m }).ToArray()); continue; }
            foreach (var g in fs.GroupBy(f => f.Code))
                rows.Add(common.Concat(new object?[]
                {
                    g.Key, g.Key is null ? null : names.GetValueOrDefault(g.Key, g.Key), (decimal)g.Count(),
                    (decimal)g.Count(x => x.Severity == QcDefectSeverity.Critical), (decimal)g.Count(x => x.Severity == QcDefectSeverity.Major),
                    (decimal)g.Count(x => x.Severity == QcDefectSeverity.Minor),
                }).ToArray());
        }
        return R.Of(rows, R.Max(inspections.Select(i => R.Utc(i.UpdatedAt)).ToArray()), capped);
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) =>
        R.Utc(await Scoped(c).MaxAsync(i => (DateTime?)i.UpdatedAt, ct));
}

// ── store.inventory ────────────────────────────────────────────────────────

internal sealed class StoreReader : ISourceReader
{
    public string SourceId => DataCatalog.Store;
    private const string Receipt = "RECEIPT";
    private const string Issue = "ISSUE";

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        var items = await db.InventoryItems.AsNoTracking().Where(i => i.FactoryId == c.Factory.Id && i.IsActive).OrderBy(i => i.Code).Take(R.Cap + 1).ToListAsync(ct);
        var capped = items.Count > R.Cap;
        items = items.Take(R.Cap).ToList();
        var ids = items.Select(i => i.Id).ToList();
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.FactoryId == c.Factory.Id && ids.Contains(m.ItemId) && m.MovementDate <= c.To)
            .GroupBy(m => new { m.ItemId, m.Kind })
            .Select(g => new
            {
                g.Key.ItemId, g.Key.Kind, Total = g.Sum(x => x.Quantity), InPeriod = g.Where(x => x.MovementDate >= c.From).Sum(x => (decimal?)x.Quantity) ?? 0m,
                Last = g.Max(x => x.MovementDate), Recorded = g.Max(x => x.RecordedAt),
            }).ToListAsync(ct);
        var other = moves.Where(m => m.Kind != Receipt && m.Kind != Issue).Select(m => m.Kind).Distinct().ToList();
        var by = moves.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = items.Select(i =>
        {
            var ms = by.GetValueOrDefault(i.Id) ?? new();
            var received = ms.Where(m => m.Kind == Receipt).Sum(m => m.Total);
            var issued = ms.Where(m => m.Kind == Issue).Sum(m => m.Total);
            var onHand = received - issued;
            return new object?[]
            {
                i.Code, i.Name, i.Category, i.Unit, i.ReorderLevel, onHand, ms.Where(m => m.Kind == Receipt).Sum(m => m.InPeriod), ms.Where(m => m.Kind == Issue).Sum(m => m.InPeriod),
                i.ReorderLevel is { } rl ? (onHand <= rl ? 1m : 0m) : null, ms.Count == 0 ? null : ms.Max(m => m.Last),
            };
        }).ToList();
        return R.Of(rows, R.Max(moves.Select(m => (DateTimeOffset?)m.Recorded).Concat(items.Select(i => (DateTimeOffset?)i.UpdatedAt)).ToArray()), capped,
            other.Count > 0 ? $"Stock movements of kind {string.Join(", ", other)} are not part of these figures." : "",
            $"Stock on hand is at the end of {c.To:yyyy-MM-dd}.");
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) =>
        await c.Db.StockMovements.AsNoTracking().Where(m => m.FactoryId == c.Factory.Id).MaxAsync(m => (DateTimeOffset?)m.RecordedAt, ct);
}

// ── Document registers (procurement, commercial, accounts, workflow) ────────

internal sealed class DocumentsReader : ISourceReader
{
    private const int DefaultDueHours = 24;
    private readonly string? _category;
    public string SourceId { get; }

    public DocumentsReader(string sourceId, string? category) { SourceId = sourceId; _category = category; }

    private IQueryable<FactoryDocument> Scoped(SourceReadContext c)
    {
        // DocScope: the caller's factories, the categories their role opens, and a line supervisor's lines.
        var q = DocScope.Visible(c.Db, c.Caller).Where(d => d.FactoryId == c.Factory.Id);
        if (_category is { } cat) q = q.Where(d => d.Category == cat);
        return q;
    }

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var (start, end) = c.Window;
        var docs = await Scoped(c).Where(d => d.CreatedAt >= start && d.CreatedAt < end).OrderBy(d => d.CreatedAt).Take(R.Cap + 1).ToListAsync(ct);
        var capped = docs.Count > R.Cap;
        docs = docs.Take(R.Cap).ToList();
        var due = await c.Db.DocumentTypeSettings.AsNoTracking().Where(s => s.FactoryId == c.Factory.Id).ToDictionaryAsync(s => s.TypeCode, s => s.DecisionDueHours, ct);

        var rows = docs.Select(d =>
        {
            var pending = DocumentStatuses.Pending.Contains(d.Status) && d.SubmittedAt is not null;
            var waited = pending ? c.Now - d.SubmittedAt!.Value : (TimeSpan?)null;
            var list = new List<object?>
            {
                d.Reference,
            };
            if (_category is null) list.Add(d.Category);
            list.AddRange(new object?[]
            {
                d.TypeCode, DocumentCatalog.Get(d.TypeCode)?.Name ?? d.TypeCode, d.Status, d.Risk, d.LineId, c.LocalDate(d.CreatedAt), d.PeriodFrom, d.PeriodTo,
                d.SubmittedAt is { } sa ? c.LocalDate(sa) : null, d.DecidedAt is { } da ? c.LocalDate(da) : null,
                waited is { } w ? (decimal?)Math.Floor((decimal)w.TotalDays) : null,
                waited is { } w2 && w2.TotalHours > due.GetValueOrDefault(d.TypeCode, DefaultDueHours) ? 1m : 0m,
                (decimal)d.MissingCount, (decimal)d.ErrorCount, (decimal)d.WarningCount,
            });
            return list.ToArray();
        }).ToList();
        return R.Of(rows, docs.Count == 0 ? null : docs.Max(d => d.UpdatedAt), capped);
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) =>
        await Scoped(c).MaxAsync(d => (DateTimeOffset?)d.UpdatedAt, ct);
}

// ── maintenance.downtime ───────────────────────────────────────────────────

internal sealed class MaintenanceReader : ISourceReader
{
    public string SourceId => DataCatalog.Maintenance;

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        // The Machines analytics calculation, unchanged: time per state from the state history.
        var ctxResult = await AnalyticsContext.CreateAsync(db, c.Caller, new AnalyticsFilter(FactoryId: c.Factory.Id, From: c.From, To: c.To, Source: c.DataSource), ct);
        if (ctxResult.Outcome != AccessOutcome.Ok || !ctxResult.Value!.Can(AnalyticsSections.Machines))
            return R.Of(new List<object?[]>(), null, false, "Machine data is not available for your role.");
        var ctx = ctxResult.Value;
        var (machines, _, times) = await new MachineAnalyticsService(db).TimesAsync(ctx, perDay: true, ct);
        var wsIds = machines.Where(m => m.WorkstationId != null).Select(m => m.WorkstationId!.Value).Distinct().ToList();
        var wsLine = await db.Workstations.AsNoTracking().Where(w => wsIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.LineId, ct);

        var rows = new List<object?[]>();
        foreach (var m in machines)
        {
            if (!times.TryGetValue(m.Id, out var t)) continue;
            var line = m.WorkstationId is { } w ? wsLine.GetValueOrDefault(w) : null;
            if (!c.LineOk(line)) continue;
            foreach (var (day, (a, errors)) in t.Days.OrderBy(d => d.Key))
                rows.Add(new object?[]
                {
                    day, m.Code, line, R.Hours(a.RunningSeconds), R.Hours(a.DowntimeSeconds), R.Hours(a.ErrorSeconds), R.Hours(a.MaintenanceSeconds),
                    R.Hours(a.KnownSeconds), R.Hours(a.GapSeconds), (decimal)errors,
                });
        }
        var ids = machines.Select(m => m.Id).ToList();
        var asOf = await db.MachineStateTransitions.AsNoTracking().Where(x => ids.Contains(x.MachineId) && x.SourceType == ctx.Source).MaxAsync(x => (DateTimeOffset?)x.OccurredAt, ct);
        var notes = ctx.CommonWarnings().ToList();
        if (machines.Count >= MachineAnalyticsService.MaxMachines) notes.Add($"Only the first {MachineAnalyticsService.MaxMachines} machines are included.");
        return R.Of(rows, asOf, rows.Count > R.Cap, notes.ToArray());
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct)
    {
        var q = c.Db.MachineStateTransitions.AsNoTracking().Where(x => x.FactoryId == c.Factory.Id && x.SourceType == c.DataSource);
        if (c.Caller.IsLineScoped) { var ls = c.Lines; q = q.Where(x => x.LineId != null && ls.Contains(x.LineId)); }
        return await q.MaxAsync(x => (DateTimeOffset?)x.OccurredAt, ct);
    }
}

// ── workforce.attendance_aggregate / workforce.people_detail ────────────────

/// <summary>One worker on one day, with the attendance analytics' definitions (schedule, presence, absence).</summary>
internal sealed record WorkerDay(Guid WorkerId, string? WorkerCode, string? Designation, string? Department, string? LineId, DateOnly Date, string? Shift,
    bool Scheduled, bool ScheduledStarted, bool Present, bool Absent, bool Late, int LateMinutes, bool EarlyDeparture, int NetMinutes, int OvertimeMinutes, bool MissingPunch);

internal static class WorkforceFacts
{
    private static readonly string[] Granted = { OvertimeStatuses.Approved, OvertimeStatuses.InProgress, OvertimeStatuses.Completed };

    public static async Task<(List<WorkerDay> Days, DateTimeOffset? AsOf, bool Capped, List<string> Notes)> LoadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        var notes = new List<string>();
        var ctxResult = await AnalyticsContext.CreateAsync(db, c.Caller, new AnalyticsFilter(FactoryId: c.Factory.Id, From: c.From, To: c.To, Source: c.DataSource), ct);
        if (ctxResult.Outcome != AccessOutcome.Ok || !ctxResult.Value!.Can(AnalyticsSections.Attendance))
            return (new List<WorkerDay>(), null, false, new List<string> { "Attendance data is not available for your role." });
        var ctx = ctxResult.Value;
        notes.AddRange(ctx.CommonWarnings());

        // Workers and schedules, exactly as the workforce analytics build them (holidays and approved leave are not expected days).
        var workersQ = ctx.Workers();
        var workers = await workersQ.Select(w => new { w.Id, w.WorkerCode, w.Designation, w.DepartmentId, w.LineId, w.FactoryId }).ToDictionaryAsync(w => w.Id, ct);
        var assignments = await (from a in ctx.ShiftAssignments(workersQ)
                                 join s in db.Shifts.AsNoTracking() on a.ShiftId equals s.Id
                                 select new ShiftAssignmentFact(a.WorkerId, a.ShiftId, a.EffectiveFrom, a.EffectiveTo, s.StartLocal, s.LateGraceMinutes, s.WorkingDays)).ToListAsync(ct);
        var schedule = AttendanceAggregation.Schedule(ctx.Period.Dates(), assignments, ctx.Zone).ToList();
        var calendar = await AttendanceCalendarLoader.LoadAsync(db, new[] { c.Factory.Id }, ctx.Period.From, ctx.Period.To, ct);
        (schedule, _) = calendar.Apply(schedule, x => x.WorkerId, x => x.Date, _ => c.Factory.Id);
        var sched = schedule.GroupBy(s => (s.WorkerId, s.Date)).ToDictionary(g => g.Key, g => g.OrderBy(x => x.ShiftStartUtc).First());

        var sessions = await ctx.Sessions().OrderBy(s => s.WorkDate).Take(R.Cap + 1).Select(s => new
        {
            s.WorkerId, s.WorkDate, s.ShiftId, s.LineId, CheckedIn = s.CheckInAt != null, s.IsLate, s.LateMinutes, s.IsEarlyDeparture, s.NetWorkingMinutes,
            s.NeedsReview, s.Status, s.UpdatedAt,
        }).ToListAsync(ct);
        var capped = sessions.Count > R.Cap;
        sessions = sessions.Take(R.Cap).ToList();
        var bySession = sessions.GroupBy(s => (s.WorkerId, s.WorkDate)).ToDictionary(g => g.Key, g => g.ToList());

        var overtime = await ctx.Overtime().Where(o => Granted.Contains(o.Status)).Select(o => new { o.WorkerId, o.WorkDate, o.ApprovedMinutes }).ToListAsync(ct);
        var ot = overtime.GroupBy(o => (o.WorkerId, o.WorkDate)).ToDictionary(g => g.Key, g => g.Sum(x => x.ApprovedMinutes ?? 0));

        var deptIds = workers.Values.Where(w => w.DepartmentId != null).Select(w => w.DepartmentId!.Value).Distinct().ToList();
        var depts = await db.Departments.AsNoTracking().Where(d => deptIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var shiftNames = await db.Shifts.AsNoTracking().Where(s => s.FactoryId == c.Factory.Id).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        // Session workers who are no longer active still count on the days they worked.
        var missing = bySession.Keys.Select(k => k.WorkerId).Where(id => !workers.ContainsKey(id)).Distinct().ToList();
        var former = await db.Workers.AsNoTracking().Where(w => missing.Contains(w.Id) && w.FactoryId == c.Factory.Id)
            .Select(w => new { w.Id, w.WorkerCode, w.Designation, w.DepartmentId, w.LineId }).ToDictionaryAsync(w => w.Id, ct);

        var keys = sched.Keys.Concat(bySession.Keys).Concat(ot.Keys).Distinct().ToList();
        var days = new List<WorkerDay>();
        foreach (var k in keys)
        {
            var s = sched.GetValueOrDefault(k);
            var rows = bySession.GetValueOrDefault(k);
            var w = workers.GetValueOrDefault(k.WorkerId);
            var fw = w is null ? former.GetValueOrDefault(k.WorkerId) : null;
            if (w is null && fw is null && rows is null) continue; // overtime of a worker outside the caller's scope
            var deptId = w?.DepartmentId ?? fw?.DepartmentId;
            var line = rows?.Select(r => r.LineId).FirstOrDefault(l => l != null) ?? w?.LineId ?? fw?.LineId;
            var shiftId = s?.ShiftId ?? rows?.Select(r => r.ShiftId).FirstOrDefault(x => x != null);
            var started = s is not null && ctx.Now > s.ShiftStartUtc.AddMinutes(s.LateGraceMinutes);
            days.Add(new WorkerDay(k.WorkerId, w?.WorkerCode ?? fw?.WorkerCode, w?.Designation ?? fw?.Designation, deptId is { } d ? depts.GetValueOrDefault(d) : null,
                line, k.Item2, shiftId is { } sid ? shiftNames.GetValueOrDefault(sid) : null,
                s is not null, started, rows?.Any(r => r.CheckedIn) == true, started && rows is null,
                rows?.Any(r => r.IsLate) == true, rows?.Sum(r => r.LateMinutes) ?? 0, rows?.Any(r => r.IsEarlyDeparture) == true, rows?.Sum(r => r.NetWorkingMinutes) ?? 0,
                ot.GetValueOrDefault(k), rows?.Any(r => r.NeedsReview || r.Status == SessionStatuses.MissingCheckIn || r.Status == SessionStatuses.MissingCheckOut) == true));
        }
        days = days.Where(d => c.LineOk(d.LineId)).ToList();
        if (assignments.Count == 0) notes.Add("No shift assignments in scope: scheduled and absent are 0 (absence needs a schedule).");
        return (days, sessions.Count == 0 ? null : sessions.Max(s => s.UpdatedAt), capped, notes);
    }

    public static async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct)
    {
        var q = c.Db.AttendanceSessions.AsNoTracking().Where(s => s.FactoryId == c.Factory.Id);
        if (c.Caller.IsLineScoped) { var ls = c.Lines; q = q.Where(s => s.LineId != null && ls.Contains(s.LineId)); }
        return await q.MaxAsync(s => (DateTimeOffset?)s.UpdatedAt, ct);
    }
}

internal sealed class AttendanceAggregateReader : ISourceReader
{
    public string SourceId => DataCatalog.Attendance;

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var (days, asOf, capped, notes) = await WorkforceFacts.LoadAsync(c, ct);
        static decimal B(bool x) => x ? 1m : 0m;
        // One row per worker-day; the source is aggregate-only and the worker key is hidden: it only lets the
        // engine hide groups covering fewer than 3 different workers. No worker code or name is in these rows.
        var rows = days.OrderBy(d => d.Date).ThenBy(d => d.LineId).Select(d => new object?[]
        {
            d.Date, d.LineId, d.Department, d.Shift, 1m, B(d.Scheduled), B(d.ScheduledStarted), B(d.Present), B(d.Absent), B(d.Late), B(d.EarlyDeparture),
            B(d.MissingPunch), R.HoursFromMinutes(d.NetMinutes), R.HoursFromMinutes(d.OvertimeMinutes), d.WorkerId.ToString("N"),
        }).ToList();
        return R.Of(rows, asOf, capped, notes.ToArray());
    }

    public Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) => WorkforceFacts.FreshnessAsync(c, ct);
}

internal sealed class PeopleDetailReader : ISourceReader
{
    public string SourceId => DataCatalog.People;

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var (days, asOf, capped, notes) = await WorkforceFacts.LoadAsync(c, ct);
        static decimal B(bool x) => x ? 1m : 0m;
        // Worker code only: no names, contact details or medical data ever leave this reader.
        var rows = days.OrderBy(d => d.Date).ThenBy(d => d.WorkerCode, StringComparer.Ordinal).Select(d => new object?[]
        {
            d.WorkerCode, d.Designation, d.Department, d.LineId, d.Date, d.Shift, B(d.Scheduled), B(d.Present), B(d.Absent), B(d.Late), (decimal)d.LateMinutes,
            B(d.EarlyDeparture), R.HoursFromMinutes(d.NetMinutes), R.HoursFromMinutes(d.OvertimeMinutes), B(d.MissingPunch),
        }).ToList();
        return R.Of(rows, asOf, capped, notes.ToArray());
    }

    public Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct) => WorkforceFacts.FreshnessAsync(c, ct);
}

// ── alerts.exceptions ──────────────────────────────────────────────────────

internal sealed class AlertsReader : ISourceReader
{
    public string SourceId => DataCatalog.Alerts;

    private static bool SeesExceptions(AccessContext c) => c.HasAny(Permissions.PlanningView, Permissions.PlanningExceptionsReview);
    private static bool SeesAlerts(AccessContext c) => c.Has(Permissions.MonitoringView);
    private static bool SeesFindings(AccessContext c) => c.HasAny(Permissions.MonitoringView, Permissions.PlanningView);

    public async Task<SourceRows> ReadAsync(SourceReadContext c, CancellationToken ct)
    {
        var db = c.Db;
        var (start, end) = c.Window;
        var rows = new List<object?[]>();
        var stamps = new List<DateTimeOffset?>();
        var capped = false;
        if (SeesExceptions(c.Caller))
        {
            // PlanningScope decides which line-less exceptions a line supervisor sees (their lines' orders).
            var ex = await PlanningScope.Exceptions(db, c.Caller).Where(e => e.FactoryId == c.Factory.Id && e.SourceType == c.DataSource && e.DetectedAt >= start && e.DetectedAt < end)
                .OrderBy(e => e.DetectedAt).Take(R.Cap + 1).ToListAsync(ct);
            capped |= ex.Count > R.Cap;
            rows.AddRange(ex.Take(R.Cap).Where(e => c.LineOk(e.LineId, allowNoLine: true)).Select(e => new object?[]
                { "EXCEPTION", e.Type, e.Severity, e.Status, e.LineId, c.LocalDate(e.DetectedAt), e.Title, (decimal)e.Occurrences }));
            stamps.AddRange(ex.Select(e => (DateTimeOffset?)e.LastDetectedAt));
        }
        if (SeesAlerts(c.Caller))
        {
            var src = c.DataSource == "SIMULATED" ? MonitoringSourceTypes.Simulated : MonitoringSourceTypes.Real;
            var al = await MonitoringQueries.AlertsInScope(db, c.Caller).Where(a => a.FactoryId == c.Factory.Id && a.SourceType == src && a.FirstOccurredAt >= start && a.FirstOccurredAt < end)
                .OrderBy(a => a.FirstOccurredAt).Take(R.Cap + 1).ToListAsync(ct);
            capped |= al.Count > R.Cap;
            rows.AddRange(al.Take(R.Cap).Where(a => c.LineOk(a.LineId)).Select(a => new object?[]
                { "ALERT", a.AlertType, a.Severity, a.Status, a.LineId, c.LocalDate(a.FirstOccurredAt), a.Title, (decimal)a.OccurrenceCount }));
            stamps.AddRange(al.Select(a => (DateTimeOffset?)a.UpdatedAt));
        }
        // Agent findings are factory-wide (no line) and come from real data only.
        if (SeesFindings(c.Caller) && !c.Caller.IsLineScoped && c.DataSource != "SIMULATED")
        {
            var (s, e) = (start.UtcDateTime, end.UtcDateTime);
            var fi = await db.Insights.AsNoTracking().Where(i => i.FactoryId == c.Factory.Id && i.CreatedAt >= s && i.CreatedAt < e)
                .OrderBy(i => i.CreatedAt).Take(R.Cap + 1).Select(i => new { i.AgentLabel, i.Stage, i.Title, i.CreatedAt, i.UpdatedAt }).ToListAsync(ct);
            capped |= fi.Count > R.Cap;
            rows.AddRange(fi.Take(R.Cap).Select(i => new object?[] { "FINDING", i.AgentLabel, null, R.Upper(i.Stage.ToString()), null, c.LocalDate(i.CreatedAt), i.Title, 1m }));
            stamps.AddRange(fi.Select(i => R.Utc(i.UpdatedAt)));
        }
        return R.Of(rows, R.Max(stamps.ToArray()), capped);
    }

    public async Task<DateTimeOffset?> FreshnessAsync(SourceReadContext c, CancellationToken ct)
    {
        DateTimeOffset? a = null, b = null;
        if (SeesExceptions(c.Caller))
            a = await PlanningScope.Exceptions(c.Db, c.Caller).Where(e => e.FactoryId == c.Factory.Id).MaxAsync(e => (DateTimeOffset?)e.LastDetectedAt, ct);
        if (SeesAlerts(c.Caller))
            b = await MonitoringQueries.AlertsInScope(c.Db, c.Caller).Where(x => x.FactoryId == c.Factory.Id).MaxAsync(x => (DateTimeOffset?)x.UpdatedAt, ct);
        return R.Max(a, b);
    }
}

/// <summary>The reader of every catalog source (one per source; a source without a reader is a build error caught by tests).</summary>
internal static class SourceReaders
{
    public static readonly IReadOnlyDictionary<string, ISourceReader> All = new ISourceReader[]
    {
        new ProductionTargetsReader(),
        new ProductionPlansReader(),
        new OrdersReader(),
        new QualityReader(),
        new StoreReader(),
        new DocumentsReader(DataCatalog.Procurement, DocumentCategories.Procurement),
        new DocumentsReader(DataCatalog.Commercial, DocumentCategories.Commercial),
        new DocumentsReader(DataCatalog.Finance, DocumentCategories.Accounts),
        new MaintenanceReader(),
        new AttendanceAggregateReader(),
        new PeopleDetailReader(),
        new DocumentsReader(DataCatalog.Documents, null),
        new AlertsReader(),
    }.ToDictionary(r => r.SourceId, StringComparer.Ordinal);
}
