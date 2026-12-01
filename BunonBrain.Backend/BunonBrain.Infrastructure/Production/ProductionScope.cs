using BunonBrain.Application.Access;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Production;

/// <summary>
/// Which production records a caller may reach. Line-keyed records (plans,
/// output, observations, layouts, balancing proposals) follow their line:
/// a platform caller reaches every line, a factory-scoped caller the lines of
/// their factories, a line-scoped caller (Production Supervisor) only their
/// own lines. Records outside the scope answer 404, as everywhere else.
/// </summary>
internal static class ProductionScope
{
    /// <summary>Lines the caller may reach, optionally of one factory.</summary>
    public static IQueryable<ProductionLine> Lines(BunonBrainDbContext db, AccessContext caller, Guid? factoryId = null)
    {
        var q = db.ProductionLines.AsNoTracking();
        if (factoryId is { } f) q = q.Where(l => l.FactoryId == f);
        if (caller.IsPlatform) return q;
        var factories = caller.FactoryIds.ToList();
        q = q.Where(l => l.FactoryId != null && factories.Contains(l.FactoryId.Value));
        if (caller.IsLineScoped)
        {
            var own = caller.LineIds.ToList();
            q = q.Where(l => own.Contains(l.Id));
        }
        return q;
    }

    /// <summary>Ids of the lines the caller may reach (for <c>Contains</c> filters inside queries).</summary>
    public static IQueryable<string> LineIds(BunonBrainDbContext db, AccessContext caller, Guid? factoryId = null) =>
        Lines(db, caller, factoryId).Select(l => l.Id);

    public static Task<bool> CanReachLineAsync(BunonBrainDbContext db, AccessContext caller, string lineId, CancellationToken ct) =>
        Lines(db, caller).AnyAsync(l => l.Id == lineId, ct);

    public static Task<bool> CanReachPlanAsync(BunonBrainDbContext db, AccessContext caller, Guid planId, CancellationToken ct)
    {
        var lines = LineIds(db, caller);
        return db.ProductionPlans.AsNoTracking().AnyAsync(p => p.Id == planId && lines.Contains(p.LineId), ct);
    }

    /// <summary>An order the caller may reach: its factory is in scope (an order without a factory only for a platform caller).</summary>
    public static bool CanReachOrder(AccessContext caller, ProductionOrder order) =>
        caller.IsPlatform || (order.FactoryId is { } f && caller.FactoryIds.Contains(f));

    /// <summary>
    /// Styles the caller may reach: a platform caller every style, anyone else
    /// the styles of their factories (a style is factory-wide, so a Production
    /// Supervisor reads their factory's styles).
    /// </summary>
    public static IQueryable<ProductionStyle> Styles(BunonBrainDbContext db, AccessContext caller, Guid? factoryId = null)
    {
        var q = db.ProductionStyles.AsNoTracking();
        if (factoryId is { } f) q = q.Where(s => s.FactoryId == f);
        if (caller.IsPlatform) return q;
        var factories = caller.FactoryIds.ToList();
        return q.Where(s => factories.Contains(s.FactoryId));
    }

    /// <summary>Whether a style belongs to a line's factory (time studies, layouts and balancing use both).</summary>
    public static Task<bool> StyleOfLineFactoryAsync(BunonBrainDbContext db, Guid styleId, string lineId, CancellationToken ct) =>
        db.ProductionStyles.AsNoTracking().AnyAsync(s => s.Id == styleId
            && db.ProductionLines.Any(l => l.Id == lineId && l.FactoryId == s.FactoryId), ct);

    /// <summary>A factory filter the caller can't use (it answers 404, like a record out of scope).</summary>
    public static bool OutOfScope(AccessContext caller, Guid? factoryId) => factoryId is { } f && !caller.CanAccessFactory(f);
}
