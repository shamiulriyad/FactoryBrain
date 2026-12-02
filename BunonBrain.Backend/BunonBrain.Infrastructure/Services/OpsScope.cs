using BunonBrain.Application.Access;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Services;

/// <summary>
/// Factory scope of approvals, insights and floor alerts. Each row carries
/// the factory it is about (a plan's line, an inspection, the person who ran
/// an agent); a row without a factory is platform-level and only a platform
/// administrator sees it. Everyone else sees their factories' rows only, and
/// a row outside the scope answers 404.
/// </summary>
internal static class OpsScope
{
    public static IQueryable<ApprovalRequest> Approvals(BunonBrainDbContext db, AccessContext caller)
    {
        var q = db.Approvals.AsNoTracking();
        if (caller.IsPlatform) return q;
        var ids = caller.FactoryIds.ToList();
        return q.Where(a => a.FactoryId != null && ids.Contains(a.FactoryId.Value));
    }

    public static IQueryable<Insight> Insights(BunonBrainDbContext db, AccessContext caller)
    {
        var q = db.Insights.AsNoTracking();
        if (caller.IsPlatform) return q;
        var ids = caller.FactoryIds.ToList();
        return q.Where(i => i.FactoryId != null && ids.Contains(i.FactoryId.Value));
    }

    public static IQueryable<FloorAlert> FloorAlerts(BunonBrainDbContext db, AccessContext caller)
    {
        var q = db.FloorAlerts.AsNoTracking();
        if (caller.IsPlatform) return q;
        var ids = caller.FactoryIds.ToList();
        return q.Where(a => a.FactoryId != null && ids.Contains(a.FactoryId.Value));
    }

    public static bool CanReach(AccessContext caller, Guid? factoryId) =>
        caller.IsPlatform || (factoryId is { } f && caller.FactoryIds.Contains(f));

    /// <summary>The factory a person's own action is about: their only factory; none for a platform administrator or several factories.</summary>
    public static Guid? HomeFactory(AccessContext caller) =>
        !caller.IsPlatform && caller.FactoryIds.Count == 1 ? caller.FactoryIds.First() : null;
}
