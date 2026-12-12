using BunonBrain.Application.Access;
using BunonBrain.Application.Qc;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Qc;

/// <summary>
/// Tells the factory's QC / QA Officers and the line's Production Supervisors, in their
/// notification bell, as soon as the AI finds a major or critical defect. Sent once per
/// inspection and person (the dedup key survives retries and parallel workers).
/// </summary>
public sealed class QcDefectAlerts
{
    private readonly BunonBrainDbContext _db;
    private readonly DocumentNotifier _notifier;

    public QcDefectAlerts(BunonBrainDbContext db, DocumentNotifier notifier) { _db = db; _notifier = notifier; }

    public async Task<List<Guid>> RecipientsAsync(Guid factoryId, string? lineId, CancellationToken ct)
    {
        var roleIds = new[] { SystemRoles.QcOfficer, SystemRoles.ProductionSupervisor };
        var rows = await (from u in _db.Users.AsNoTracking()
                          join f in _db.UserFactories.AsNoTracking() on u.Id equals f.UserId
                          join r in _db.UserRoles.AsNoTracking() on u.Id equals r.UserId
                          where u.IsActive && f.FactoryId == factoryId && roleIds.Contains(r.RoleId)
                          select new { u.Id, r.RoleId }).Distinct().ToListAsync(ct);
        if (rows.Count == 0) return new List<Guid>();

        var onLine = new HashSet<Guid>();
        if (!string.IsNullOrWhiteSpace(lineId))
        {
            var supervisors = rows.Where(r => r.RoleId == SystemRoles.ProductionSupervisor).Select(r => r.Id).Distinct().ToList();
            if (supervisors.Count > 0)
                onLine = (await _db.Set<UserProductionLineAssignment>().AsNoTracking()
                    .Where(a => a.LineId == lineId && supervisors.Contains(a.UserId)).Select(a => a.UserId).ToListAsync(ct)).ToHashSet();
        }
        return QcDefectAlert.PickRecipients(rows.Select(r => (r.Id, r.RoleId)), onLine).ToList();
    }

    /// <summary>Sends the alert for a just-analysed inspection; returns how many people were told.</summary>
    public async Task<int> SendAsync(QcInspection inspection, IReadOnlyList<(QcDefectSeverity Severity, string Label)> defects, CancellationToken ct)
    {
        if (!QcDefectAlert.ShouldAlert(defects.Select(d => d.Severity))) return 0;
        string? lineName = null;
        if (!string.IsNullOrWhiteSpace(inspection.LineId))
            lineName = await _db.ProductionLines.AsNoTracking().Where(l => l.Id == inspection.LineId).Select(l => l.Name).FirstOrDefaultAsync(ct)
                       ?? inspection.LineId;
        var text = QcDefectAlert.Compose(inspection.Reference, inspection.ProductType, inspection.Stage, lineName, defects);
        if (text is null) return 0;
        var users = await RecipientsAsync(inspection.FactoryId, inspection.LineId, ct);
        return await _notifier.NotifyAsync(users, inspection.FactoryId, QcDefectAlert.Kind, text.Value.Title, text.Value.Body,
            QcDefectAlert.Link(inspection.Id), QcDefectAlert.EntityType, inspection.Id.ToString(), QcDefectAlert.DedupKey(inspection.Id), ct);
    }
}
