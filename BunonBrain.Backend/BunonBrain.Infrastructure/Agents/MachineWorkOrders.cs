using System.Globalization;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Agents;
using BunonBrain.Application.Dtos.Approvals;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Agents;

/// <summary>
/// What approving the maintenance agent's finding about a machine does: a
/// draft breakdown record for that machine, created in the approver's name.
/// The technician, cause, downtime and work done stay empty for a person; the
/// draft then goes through the normal document review. The link between the
/// approval and its record is an audit entry.
/// </summary>
public sealed class MachineWorkOrders
{
    public const string AuditAction = "approval.work_order";
    private const string TypeCode = "maintenance.record";
    private const int MaxFinding = 1500;

    private readonly BunonBrainDbContext _db;
    private readonly IDocumentService _documents;
    private readonly ILogger<MachineWorkOrders> _log;

    public MachineWorkOrders(BunonBrainDbContext db, IDocumentService documents, ILogger<MachineWorkOrders> log)
    {
        _db = db; _documents = documents; _log = log;
    }

    /// <summary>Null when the approval is not about a machine. A failure is reported, never thrown: the decision is already final.</summary>
    public async Task<ApprovalWorkOrderDto?> CreateAsync(AccessContext approver, ApprovalRequest approval, Insight? insight, string role, string? traceId, CancellationToken ct)
    {
        if (insight is null || approval.FactoryId is not { } factoryId || !MachineInsightId.TryMachine(insight.Id, out var machineId)) return null;
        try
        {
            var machine = await _db.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Id == machineId && m.FactoryId == factoryId, ct);
            if (machine is null) return new ApprovalWorkOrderDto(null, null, "The machine is no longer registered.");
            var clock = await FactoryClock.LoadAsync(_db, factoryId, ct);
            var finding = insight.Finding.Length > MaxFinding ? insight.Finding[..MaxFinding].TrimEnd() + "…" : insight.Finding;
            var pages = insight.Evidence.SelectMany(e => e.PreviewIds ?? new List<string>()).Distinct().ToList();
            var data = new JsonObject
            {
                ["maintenanceType"] = "BREAKDOWN",
                ["maintenanceDate"] = clock.Today(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["problem"] = $"{insight.Title}\n\nSuggested by {insight.AgentLabel}, to be checked by the technician:\n{finding}"
                    + (pages.Count == 0 ? "" : $"\n\nSource: {string.Join(", ", pages)}"),
            };
            // Deciding the approval is the right that creates this one draft; approvers don't otherwise prepare maintenance records.
            var writer = new AccessContext(approver.UserId, approver.Email, approver.Roles,
                approver.Permissions.Append(Permissions.DocumentsCreate).Append(Permissions.DocCatMaintenance),
                approver.FactoryIds, approver.LineIds, approver.MustChangePassword);
            var res = await _documents.CreateAsync(writer,
                new DocCreateRequest(factoryId, TypeCode, "form", null, null, null, $"Repair {insight.Title}", data, null, machine.Code), traceId, ct);
            if (res.Value?.Document is not { } doc)
            {
                _log.LogWarning("Approval {Approval}: no maintenance record created: {Code} {Message}", approval.Id, res.Code, res.Message);
                return new ApprovalWorkOrderDto(null, null, res.Message ?? "The maintenance record could not be created.");
            }
            _db.AuditLog.Add(new AuditLogEntry
            {
                OccurredAt = DateTime.UtcNow, ActorUserId = approver.UserId, ActorEmail = approver.Email, ActorRole = role, Action = AuditAction,
                EntityType = "approval", EntityId = approval.Id, ToState = doc.Id.ToString(), Reason = doc.Reference, TraceId = traceId, FactoryId = factoryId,
            });
            await _db.SaveChangesAsync(ct);
            return new ApprovalWorkOrderDto(doc.Id, doc.Reference, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Approval {Approval}: creating the maintenance record failed.", approval.Id);
            return new ApprovalWorkOrderDto(null, null, "The maintenance record could not be created. Create it under Documents.");
        }
    }

    /// <summary>The records created by these approvals, by approval id.</summary>
    public async Task<IReadOnlyDictionary<string, ApprovalWorkOrderDto>> ForApprovalsAsync(IReadOnlyList<ApprovalRequest> approvals, CancellationToken ct)
    {
        var ids = approvals.Where(a => MachineInsightId.TryMachine(a.InsightId, out _)).Select(a => a.Id).ToList();
        if (ids.Count == 0) return new Dictionary<string, ApprovalWorkOrderDto>();
        var rows = await _db.AuditLog.AsNoTracking().Where(e => e.EntityType == "approval" && e.Action == AuditAction && ids.Contains(e.EntityId))
            .Select(e => new { e.EntityId, e.ToState, e.Reason }).ToListAsync(ct);
        return rows.Where(r => Guid.TryParse(r.ToState, out _)).GroupBy(r => r.EntityId)
            .ToDictionary(g => g.Key, g => new ApprovalWorkOrderDto(Guid.Parse(g.First().ToState!), g.First().Reason, null));
    }
}
