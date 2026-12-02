using BunonBrain.Domain.Enums;

namespace BunonBrain.Domain.Entities;

public class ApprovalRequest
{
    public string Id { get; set; } = default!;
    /// <summary>The factory this row is about; null = platform-level (only a platform administrator sees it).</summary>
    public Guid? FactoryId { get; set; }
    public string InsightId { get; set; } = default!;
    public string Title { get; set; } = default!;
    public string TitleBn { get; set; } = default!;
    public string? Reason { get; set; }
    public RiskTier RiskTier { get; set; }
    public Stage Stage { get; set; } = Stage.PendingApproval;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>When a reviewer approved or rejected the request (null while pending).</summary>
    public DateTime? DecidedAt { get; set; }
    /// <summary>JWT subject of the reviewer.</summary>
    public Guid? DecidedByUserId { get; set; }
    public string? DecidedByEmail { get; set; }
    /// <summary>Reviewer's note; required for a rejection.</summary>
    public string? DecisionReason { get; set; }
}
