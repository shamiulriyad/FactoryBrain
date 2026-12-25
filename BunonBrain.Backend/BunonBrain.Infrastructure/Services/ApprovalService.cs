using BunonBrain.Application.History;
using BunonBrain.Infrastructure.Production;
using BunonBrain.Application.Access;
using BunonBrain.Application.Agents;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Dtos.Approvals;
using BunonBrain.Application.Dtos.Ask;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Services;

/// <summary>
/// Reads and decides <see cref="ApprovalRequest"/> rows. A decision is a
/// conditional UPDATE (<c>WHERE Stage = PendingApproval</c>), so two reviewers
/// racing on the same item produce exactly one decision; the loser gets
/// <see cref="ApprovalDecisionOutcome.AlreadyDecided"/>. The linked insight's
/// stage and an <see cref="AuditLogEntry"/> are written in the same
/// transaction.
/// </summary>
public sealed class ApprovalService : IApprovalService
{
    public const int MaxListLimit = 200;

    private readonly BunonBrainDbContext _db;
    private readonly ILogger<ApprovalService> _log;
    private readonly IExcelAiProposalDecider _excelAi;
    private readonly Agents.MachineWorkOrders _workOrders;

    public ApprovalService(BunonBrainDbContext db, ILogger<ApprovalService> log, IExcelAiProposalDecider excelAi, Agents.MachineWorkOrders workOrders)
    {
        _db = db; _log = log; _excelAi = excelAi; _workOrders = workOrders;
    }

    public static bool TryParseStatus(string? raw, out Stage? stage)
    {
        switch ((raw ?? "pending").Trim().ToLowerInvariant())
        {
            case "pending": case "pending_approval": stage = Stage.PendingApproval; return true;
            case "approved": stage = Stage.Approved; return true;
            case "rejected": stage = Stage.Rejected; return true;
            case "all": stage = null; return true;
            default: stage = null; return false;
        }
    }

    public async Task<ApprovalListResponse> ListAsync(AccessContext caller, ApprovalQuery query, CancellationToken ct)
    {
        if (!TryParseStatus(query.Status, out var stage))
            throw new ArgumentException($"unknown status '{query.Status}'", nameof(query));
        var limit = Math.Clamp(query.Limit, 1, MaxListLimit);
        var page = Math.Max(1, query.Page);

        var scope = OpsScope.Approvals(_db, caller);
        var q = scope;
        if (stage is { } s) q = q.Where(a => a.Stage == s);
        if (Enum.TryParse<RiskTier>(query.Risk?.Trim(), ignoreCase: true, out var risk) && Enum.IsDefined(risk)) q = q.Where(a => a.RiskTier == risk);
        if (!string.IsNullOrWhiteSpace(query.AgentId))
        {
            var agent = query.AgentId.Trim();
            q = q.Where(a => _db.Insights.Any(i => i.Id == a.InsightId && i.AgentId == agent));
        }
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = "%" + ProductionSupport.EscapeLike(query.Q.Trim()) + "%";
            q = q.Where(a => EF.Functions.ILike(a.Title, pattern, "\\") || EF.Functions.ILike(a.Id, pattern, "\\") || EF.Functions.ILike(a.InsightId, pattern, "\\")
                || _db.Insights.Any(i => i.Id == a.InsightId && (EF.Functions.ILike(i.Finding, pattern, "\\") || EF.Functions.ILike(i.AgentLabel, pattern, "\\")
                    || EF.Functions.ILike(i.Recommendation.Title, pattern, "\\"))));
        }
        var days = HistoryWindow.Of(query.From, query.To);
        if (days.FromUtc is { } since) q = q.Where(a => a.CreatedAt >= since);
        if (days.BeforeUtc is { } before) q = q.Where(a => a.CreatedAt < before);

        var total = await q.CountAsync(ct);
        var ordered = string.Equals(query.Sort, "risk", StringComparison.OrdinalIgnoreCase)
            ? q.OrderBy(a => a.RiskTier == RiskTier.High ? 0 : a.RiskTier == RiskTier.Medium ? 1 : 2).ThenByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            : q.OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id);
        var rows = await ordered.Skip((page - 1) * limit).Take(limit).ToListAsync(ct);

        var insightIds = rows.Select(r => r.InsightId).Distinct().ToList();
        var insights = await _db.Insights.AsNoTracking()
            .Where(i => insightIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, ct);

        var pending = await scope.CountAsync(a => a.Stage == Stage.PendingApproval, ct);
        // Excel AI allocation proposals carry what approving them creates (D-3).
        var proposals = await _excelAi.ForApprovalsAsync(rows.Select(r => r.Id).ToList(), ct);
        var workOrders = await _workOrders.ForApprovalsAsync(rows, ct);
        return new ApprovalListResponse(pending,
            rows.Select(r => ToDto(r, insights.GetValueOrDefault(r.InsightId), proposals.GetValueOrDefault(r.Id)) with { WorkOrder = workOrders.GetValueOrDefault(r.Id) }).ToList(), total, page, limit);
    }

    public async Task<ApprovalDecisionResult> DecideAsync(
        AccessContext caller, string id, bool approve, string? reason, ApprovalActor actor, string? traceId, CancellationToken ct)
    {
        // An Excel AI allocation proposal is decided by its own hook: approving creates the allocations as the approver (D-3).
        if (await _excelAi.DecideAsync(caller, id, approve, reason, actor, traceId, ct) is { } proposal) return proposal;

        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var strategy = _db.Database.CreateExecutionStrategy();

        // The execution strategy may retry the whole block on a transient
        // failure, so each attempt starts from a clean change tracker.
        var result = await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            var current = await _db.Approvals.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
            // Another factory's approval is not found: nobody decides for a factory outside their scope.
            if (current is null || !OpsScope.CanReach(caller, current.FactoryId)) return new ApprovalDecisionResult(ApprovalDecisionOutcome.NotFound, null);
            if (current.Stage != Stage.PendingApproval)
                return new ApprovalDecisionResult(ApprovalDecisionOutcome.AlreadyDecided, ToDto(current, null));
            if (!approve && trimmedReason is null)
                return new ApprovalDecisionResult(ApprovalDecisionOutcome.ReasonRequired, ToDto(current, null));
            if (current.RiskTier == RiskTier.High && !actor.CanDecideHighRisk)
                return new ApprovalDecisionResult(ApprovalDecisionOutcome.RequiresAdmin, ToDto(current, null));

            var to = approve ? Stage.Approved : Stage.Rejected;
            var now = DateTime.UtcNow;

            var changed = await _db.Approvals
                .Where(a => a.Id == id && a.Stage == Stage.PendingApproval)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(a => a.Stage, to)
                    .SetProperty(a => a.DecidedAt, now)
                    .SetProperty(a => a.DecidedByUserId, actor.UserId)
                    .SetProperty(a => a.DecidedByEmail, actor.Email)
                    .SetProperty(a => a.DecisionReason, trimmedReason), ct);
            if (changed == 0)
            {
                // Someone else decided it between the read and the update.
                await tx.RollbackAsync(ct);
                var latest = await _db.Approvals.AsNoTracking().FirstAsync(a => a.Id == id, ct);
                return new ApprovalDecisionResult(ApprovalDecisionOutcome.AlreadyDecided, ToDto(latest, null));
            }

            await _db.Insights
                .Where(i => i.Id == current.InsightId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(i => i.Stage, to)
                    .SetProperty(i => i.UpdatedAt, now), ct);

            _db.AuditLog.Add(new AuditLogEntry
            {
                OccurredAt  = now,
                ActorUserId = actor.UserId,
                ActorEmail  = actor.Email,
                ActorRole   = actor.Role,
                Action      = approve ? "approval.approved" : "approval.rejected",
                EntityType  = "approval",
                EntityId    = id,
                FromState   = StageNames.ToWire(Stage.PendingApproval),
                ToState     = StageNames.ToWire(to),
                Reason      = trimmedReason,
                TraceId     = traceId,
                FactoryId   = current.FactoryId,
            });
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            _log.LogInformation("Approval {ApprovalId} {Decision} by user {UserId} ({Role}).",
                id, approve ? "approved" : "rejected", actor.UserId, actor.Role);

            var decided = await _db.Approvals.AsNoTracking().FirstAsync(a => a.Id == id, ct);
            var insight = await _db.Insights.AsNoTracking().FirstOrDefaultAsync(i => i.Id == decided.InsightId, ct);
            return new ApprovalDecisionResult(ApprovalDecisionOutcome.Ok, ToDto(decided, insight));
        });
        if (!approve || result.Outcome != ApprovalDecisionOutcome.Ok || !MachineInsightId.TryMachine(result.Approval!.InsightId, out _)) return result;

        // An approved finding about a machine gets its draft maintenance record. Only the one decision that won reaches this.
        var approved = await _db.Approvals.AsNoTracking().FirstAsync(a => a.Id == id, ct);
        var finding = await _db.Insights.AsNoTracking().FirstOrDefaultAsync(i => i.Id == approved.InsightId, ct);
        var order = await _workOrders.CreateAsync(caller, approved, finding, actor.Role, traceId, ct);
        return result with { Approval = result.Approval with { WorkOrder = order } };
    }

    public async Task<IReadOnlyList<AuditEntryDto>> AuditAsync(string? entityType, string? entityId, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, MaxListLimit);
        var q = _db.AuditLog.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(e => e.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(e => e.EntityId == entityId);
        return await q.OrderByDescending(e => e.Id).Take(limit)
            .Select(e => new AuditEntryDto(e.Id, e.OccurredAt, e.ActorUserId, e.ActorEmail, e.ActorRole,
                e.Action, e.EntityType, e.EntityId, e.FromState, e.ToState, e.Reason, e.TraceId, e.FactoryId))
            .ToListAsync(ct);
    }

    internal static ApprovalDto ToDto(ApprovalRequest a, Insight? i, BunonBrain.Application.Dtos.ExcelAi.ExcelAiProposalDto? excelAi = null) => new(
        a.Id, a.InsightId, a.Title, a.TitleBn, a.Reason,
        StageNames.ToWire(a.RiskTier), StageNames.ToWire(a.Stage),
        a.CreatedAt, a.DecidedAt, a.DecidedByEmail, a.DecisionReason,
        i is null ? null : new ApprovalInsightDto(
            i.Id, i.AgentId, i.AgentLabel, i.Title, i.TitleBn, i.Finding, i.FindingBn,
            i.Factors.Select(f => new AskFactor(f.Label, f.LabelBn, f.Magnitude, f.MagnitudeBn)).ToList(),
            new ApprovalRecommendationDto(
                i.Recommendation.Title, i.Recommendation.TitleBn,
                i.Recommendation.Action, i.Recommendation.ActionBn,
                StageNames.ToWire(i.Recommendation.RiskTier), StageNames.ToWire(i.Recommendation.TargetStage)),
            i.Evidence.Select(e => new EvidenceRefDto(e.Domain, e.Count, e.Filter, e.PreviewIds)).ToList(),
            StageNames.ToWire(i.Stage), i.Confidence, i.CreatedAt, i.UpdatedAt), excelAi);
}
