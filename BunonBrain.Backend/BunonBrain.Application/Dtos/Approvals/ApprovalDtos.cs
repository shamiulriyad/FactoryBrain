using BunonBrain.Application.Dtos.Ask;
using BunonBrain.Domain.Enums;

namespace BunonBrain.Application.Dtos.Approvals;

/// <summary>Body for POST /api/approvals/{id}/approve and /reject. A reason is required to reject.</summary>
public record ApprovalDecisionRequest(string? Reason);

/// <summary>The insight an approval authorises, in the shape the frontend's InsightPublic expects.</summary>
public record ApprovalInsightDto(
    string Id,
    string AgentId,
    string AgentLabel,
    string Title,
    string TitleBn,
    string Finding,
    string FindingBn,
    IReadOnlyList<AskFactor> Factors,
    ApprovalRecommendationDto Recommendation,
    IReadOnlyList<EvidenceRefDto> Evidence,
    string Stage,
    double Confidence,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record ApprovalRecommendationDto(
    string Title, string TitleBn, string Action, string ActionBn, string RiskTier, string TargetStage);

public record ApprovalDto(
    string Id,
    string InsightId,
    string Title,
    string TitleBn,
    string? Reason,
    string RiskTier,
    /// <summary><c>pending_approval</c> | <c>approved</c> | <c>rejected</c>.</summary>
    string Status,
    DateTime CreatedAt,
    DateTime? DecidedAt,
    string? DecidedByEmail,
    string? DecisionReason,
    ApprovalInsightDto? Insight,
    /// <summary>When the item is an Excel AI allocation proposal: what approving it creates, why, and from which answer (null otherwise).</summary>
    BunonBrain.Application.Dtos.ExcelAi.ExcelAiProposalDto? ExcelAi = null,
    /// <summary>The draft maintenance record that approving a machine finding created (null for other items and before the decision).</summary>
    ApprovalWorkOrderDto? WorkOrder = null);

/// <param name="Error">Why no record was created although the item was approved.</param>
public record ApprovalWorkOrderDto(Guid? DocumentId, string? Reference, string? Error);

/// <param name="PendingCount">Everything waiting in the caller's scope, whatever the filters.</param>
/// <param name="Total">Items matching the filters, over all pages.</param>
public record ApprovalListResponse(int PendingCount, IReadOnlyList<ApprovalDto> Items, int Total = 0, int Page = 1, int PageSize = 0);

/// <param name="From">First day the item was raised (factory time).</param>
/// <param name="To">Last such day.</param>
/// <param name="Sort"><c>newest</c> (default) or <c>risk</c> (highest first, then newest).</param>
public sealed record ApprovalQuery(string Status = "pending", int Limit = 50, int Page = 1, string? Q = null, string? Risk = null, string? AgentId = null,
    DateOnly? From = null, DateOnly? To = null, string? Sort = null);

public record AuditEntryDto(
    long Id,
    DateTime OccurredAt,
    Guid? ActorUserId,
    string ActorEmail,
    string ActorRole,
    string Action,
    string EntityType,
    string EntityId,
    string? FromState,
    string? ToState,
    string? Reason,
    string? TraceId,
    Guid? FactoryId = null);

/// <summary>
/// Who is making a decision, taken from the validated JWT.
/// <see cref="CanDecideHighRisk"/> is the <c>approvals.decide_high</c> permission.
/// </summary>
public record ApprovalActor(Guid? UserId, string Email, string Role, bool CanDecideHighRisk = false);

/// <summary>
/// <c>CreatorCannotDecide</c>: the person who proposed the item can't approve it. <c>NotAllowed</c>: approving needs a right of the
/// target module the decider lacks. <c>CannotApply</c>: the target module refused the change (nothing was applied).
/// </summary>
public enum ApprovalDecisionOutcome { Ok, NotFound, AlreadyDecided, ReasonRequired, RequiresAdmin, CreatorCannotDecide, NotAllowed, CannotApply }

/// <param name="Code">A stable error code for the refusals above (null otherwise).</param>
public record ApprovalDecisionResult(ApprovalDecisionOutcome Outcome, ApprovalDto? Approval, string? Code = null, string? Message = null);

/// <summary>Wire names for <see cref="Stage"/>, matching the frontend's snake_case Stage union.</summary>
public static class StageNames
{
    public static string ToWire(Stage stage) => stage switch
    {
        Stage.Suggested       => "suggested",
        Stage.PendingApproval => "pending_approval",
        Stage.Executing       => "executing",
        Stage.Done            => "done",
        Stage.Logged          => "logged",
        Stage.Rejected        => "rejected",
        Stage.Failed          => "failed",
        Stage.Approved        => "approved",
        _                     => stage.ToString().ToLowerInvariant(),
    };

    public static string ToWire(RiskTier tier) => tier.ToString().ToLowerInvariant();
}
