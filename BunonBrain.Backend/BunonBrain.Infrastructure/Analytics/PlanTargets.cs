using BunonBrain.Application.Analytics;
using BunonBrain.Application.Production;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// Planned output and planned operators per line, from the production
/// module's own plan schedule (plant calendar, target rate or the planned
/// quantity spread over scheduled minutes) — the same numbers the
/// production pages show. Only active and completed plans count.
/// </summary>
public sealed class PlanTargets
{
    public sealed record LineTarget(string LineId, double Planned, int Plans, IReadOnlyDictionary<DateOnly, double> PlannedByDay,
        IReadOnlyDictionary<DateOnly, int> OperatorsByDay);

    private readonly BunonBrainDbContext _db;
    private readonly ProductionOptions _options;
    private readonly ReadLanes? _lanes;

    /// <param name="lanes">Optional: the four reads then run side by side (from inside a lane only on lanes free at once).</param>
    public PlanTargets(BunonBrainDbContext db, ProductionOptions options, ReadLanes? lanes = null) { _db = db; _options = options; _lanes = lanes; }

    public async Task<IReadOnlyDictionary<string, LineTarget>> ForLinesAsync(IReadOnlyCollection<string> lineIds, AnalyticsPeriod period, DateTimeOffset now,
        CancellationToken ct)
    {
        if (lineIds.Count == 0) return new Dictionary<string, LineTarget>();
        // One round: the plans, the plant calendar, the plans' orders (for their style) and those styles' SMV;
        // the orders and styles follow the same plans as subqueries.
        var (from, to) = (period.From, period.To);
        IQueryable<ProductionPlan> Plans(BunonBrainDbContext x) => x.ProductionPlans.AsNoTracking()
            .Where(p => lineIds.Contains(p.LineId) && (p.Status == ProductionPlanStatus.Active || p.Status == ProductionPlanStatus.Completed)
                        && p.StartDate <= to && p.EndDate >= from);
        var reads = ReadLanes.Start(_lanes, _db, ct);
        var plansT = reads.Run(x => Plans(x).ToListAsync(ct));
        var calT = reads.Run(x => new ProductionReadModel(x, _options).CalendarAsync(ct));
        var styleOfT = reads.Run(x =>
        {
            var orderIds = Plans(x).Select(p => p.OrderId);
            return x.ProductionOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.StyleId, ct);
        });
        var stylesT = reads.Run(x =>
        {
            var orderIds = Plans(x).Select(p => p.OrderId);
            var styleIds = x.ProductionOrders.Where(o => orderIds.Contains(o.Id)).Select(o => o.StyleId);
            return x.ProductionStyles.AsNoTracking().Include(st => st.Operations).Where(st => styleIds.Contains(st.Id)).ToListAsync(ct);
        });
        await Task.WhenAll(plansT, calT, styleOfT, stylesT);
        var plans = plansT.Result;
        if (plans.Count == 0) return new Dictionary<string, LineTarget>();
        var cal = calT.Result;
        var styleOf = styleOfT.Result;
        var smv = stylesT.Result.ToDictionary(st => st.Id, st => StyleSmv.Resolve(st.ApprovedSmv, st.Operations.Select(o => o.Smv)));
        var result = new Dictionary<string, LineTarget>();
        foreach (var g in plans.GroupBy(p => p.LineId))
        {
            var byDay = new Dictionary<DateOnly, double>();
            var ops = new Dictionary<DateOnly, int>();
            double total = 0;
            foreach (var p in g)
            {
                var s = styleOf.TryGetValue(p.OrderId, out var style) && smv.TryGetValue(style, out var v) ? v.Smv : null;
                var schedule = ProductionReadModel.Schedule(p, cal, s);
                total += schedule.PlannedBetween(period.FromUtc.UtcDateTime, period.ToUtc.UtcDateTime);
                foreach (var d in period.Dates())
                {
                    var (a, b) = period.Day(d, cal.TimeZone, now);
                    var planned = schedule.PlannedBetween(a.UtcDateTime, b.UtcDateTime);
                    if (planned > 0) byDay[d] = byDay.GetValueOrDefault(d) + planned;
                    if (p.StartDate <= d && p.EndDate >= d) ops[d] = ops.GetValueOrDefault(d) + p.Operators;
                }
            }
            result[g.Key] = new LineTarget(g.Key, Math.Floor(total + 1e-9), g.Count(), byDay, ops);
        }
        return result;
    }
}
