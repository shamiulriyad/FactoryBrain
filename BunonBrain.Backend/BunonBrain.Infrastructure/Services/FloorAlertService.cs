using BunonBrain.Application.History;
using BunonBrain.Application.Access;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Application.Dtos.FloorAlerts;
using BunonBrain.Application.Abstractions.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Services;

public sealed class FloorAlertService : IFloorAlertService
{
    private readonly BunonBrainDbContext _db;
    private readonly IRealtimeNotifier _notifier;
    public FloorAlertService(BunonBrainDbContext db, IRealtimeNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    public async Task<FloorAlertListResponse> ListAsync(AccessContext caller, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var days = HistoryWindow.Of(from, to);
        var q = OpsScope.FloorAlerts(_db, caller);
        if (days.FromUtc is { } since) q = q.Where(x => x.CreatedAt >= since);
        if (days.BeforeUtc is { } before) q = q.Where(x => x.CreatedAt < before);
        var rows = await q.OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        return new FloorAlertListResponse(
            Simulated: true,
            Source: "Stored floor alerts raised by agent runs, vision analyses and the demo seed. Delivery is simulated (channel whatsapp_sim): no message is sent.",
            Count: rows.Count,
            Alerts: rows.Select(Map).ToList()
        );
    }

    public async Task<FloorAlertPatchResponse?> MarkReadAsync(AccessContext caller, string id, bool read, CancellationToken ct)
    {
        var entity = await _db.FloorAlerts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null || !OpsScope.CanReach(caller, entity.FactoryId)) return null;
        entity.Read = read;
        await _db.SaveChangesAsync(ct);
        return new FloorAlertPatchResponse(true, Map(entity));
    }

    public async Task<FloorAlert> PushAsync(FloorAlert alert, CancellationToken ct)
    {
        var existing = await _db.FloorAlerts.FirstOrDefaultAsync(a => a.Id == alert.Id, ct);
        if (existing is null) await _db.FloorAlerts.AddAsync(alert, ct);
        else _db.Entry(existing).CurrentValues.SetValues(alert);
        await _db.SaveChangesAsync(ct);

        // Realtime broadcast — fires on both insert and upsert so the
        // supervisor page reflects every persisted alert. Best-effort:
        // the notifier swallows its own errors.
        await _notifier.FloorAlertAsync(alert, ct);

        return alert;
    }

    private static FloorAlertDto Map(FloorAlert a) => new(
        a.Id, a.Channel, a.ApprovalId, a.InsightId, a.BodyEn, a.BodyBn,
        a.Severity.ToString().ToLowerInvariant(),
        a.CreatedAt, a.Read);
}
