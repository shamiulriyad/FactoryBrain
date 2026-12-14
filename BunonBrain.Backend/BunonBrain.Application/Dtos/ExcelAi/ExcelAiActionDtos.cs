using System.Text.Json;

namespace BunonBrain.Application.Dtos.ExcelAi;

// Wire contracts for Excel AI actions (phase E7): export, apply to plan as a draft
// for approval, the analysis ruleset's versions, and saved templates. Instants are
// UTC, dates factory-local yyyy-MM-dd. Absent fields mean null.

/// <summary>POST /api/excel-ai/actions/export: the run whose answer to export.</summary>
public sealed record ExcelAiExportRequest(Guid? RunId);

/// <summary>An .xlsx file: <c>&lt;analysis&gt;_&lt;factory code&gt;_&lt;yyyy-MM-dd&gt;.xlsx</c>.</summary>
public sealed record ExcelAiExportFile(string FileName, byte[] Content);

/// <summary>
/// POST /api/excel-ai/actions/apply-draft?dryRun=true|false: put an allocation proposal of your own answer (<c>Base</c>, e.g. t2)
/// into the plan for production order <c>OrderId</c>, as a proposal another person approves. The real call needs an
/// <c>Idempotency-Key</c> header: repeating it returns the same proposal.
/// </summary>
public sealed record ExcelAiApplyRequest(Guid? RunId, string? Base, Guid? OrderId, string? Note);

public sealed record ExcelAiApplyItemDto(string LineId, string LineName, int Quantity, DateOnly PlannedStart, DateOnly PlannedEnd);

/// <summary>A problem found in the preview. <c>Blocking</c>: the proposal can't be sent (or applied) until it is fixed.</summary>
public sealed record ExcelAiApplyConflictDto(string Code, string Message, bool Blocking);

/// <summary>
/// The preview (dry run) or the result of sending the proposal: exactly the allocations that would be created on approval,
/// with the order's current numbers and any conflicts. <c>Proposal</c>: set once sent (null on a dry run).
/// </summary>
public sealed record ExcelAiApplyPreviewDto(
    bool DryRun, Guid RunId, string Base, Guid OrderId, string OrderNumber, int OrderQuantity, int AlreadyAllocated, int Proposed,
    IReadOnlyList<ExcelAiApplyItemDto> Items, IReadOnlyList<ExcelAiApplyConflictDto> Conflicts, IReadOnlyList<string> Assumptions, string Ruleset,
    ExcelAiProposalDto? Proposal);

/// <summary>
/// A proposal waiting in (or decided through) the Approvals queue. <c>Status</c>: PENDING_APPROVAL, APPROVED or REJECTED.
/// <c>AllocationIds</c>: what the approval created. <c>Replayed</c>: this answer repeats an earlier request with the same idempotency key.
/// </summary>
public sealed record ExcelAiProposalDto(
    Guid Id, string Status, string ApprovalId, Guid RunId, Guid SessionId, string Question, Guid OrderId, string OrderNumber,
    IReadOnlyList<ExcelAiApplyItemDto> Items, int Proposed, IReadOnlyList<string> Assumptions, IReadOnlyList<string> Sources, string Ruleset,
    string? Note, string CreatedByEmail, DateTimeOffset CreatedAt, string? DecidedByEmail, DateTimeOffset? DecidedAt, IReadOnlyList<Guid> AllocationIds,
    bool Replayed);

/// <summary>An open production order a proposal can be applied to (the preview's order picker).</summary>
public sealed record ExcelAiOrderOptionDto(Guid Id, string OrderNumber, string? Buyer, string? Style, int Quantity, int Allocated, DateOnly DueDate);

// ── Rulesets ────────────────────────────────────────────────────────────────

/// <summary>A version of the analysis rules. <c>Status</c>: PENDING_APPROVAL, ACTIVE, RETIRED or REJECTED. <c>Params</c>: only the parameters this version sets.</summary>
public sealed record ExcelAiRulesetVersionDto(
    Guid Id, int Version, string Status, JsonElement Params, string? ChangeNote, string CreatedByEmail, DateTimeOffset CreatedAt,
    string? ApprovedByEmail, DateTimeOffset? ApprovedAt, bool IsMine);

/// <summary>GET /api/excel-ai/rulesets: the rules in force and every version.</summary>
public sealed record ExcelAiRulesetListDto(Guid FactoryId, ExcelAiRulesetDto Active, IReadOnlyList<ExcelAiRulesetVersionDto> Versions);

/// <summary>POST /api/excel-ai/rulesets: propose new rules (a full set of parameters to override the defaults); another administrator approves.</summary>
public sealed record ExcelAiRulesetWrite(Guid? FactoryId, JsonElement? Params, string? ChangeNote);

public sealed record ExcelAiDecisionNote(string? Note);

// ── Templates ───────────────────────────────────────────────────────────────

/// <summary>A saved analysis: the question and the calculations behind an answer, run again on fresh dates without the language model.</summary>
public sealed record ExcelAiTemplateDto(Guid Id, Guid FactoryId, string Name, string Question, IReadOnlyList<string> Tools, DateOnly BaseDate,
    DateTimeOffset CreatedAt, DateTimeOffset? LastRunAt);

/// <summary>POST /api/excel-ai/templates: save the answer of <c>RunId</c> as a template named <c>Name</c>.</summary>
public sealed record ExcelAiTemplateWrite(Guid? RunId, string? Name);

/// <summary>A template run: the new analysis it made and its run.</summary>
public sealed record ExcelAiTemplateRunDto(Guid SessionId, Guid RunId, int DaysShifted, int Steps, int Failed);

// ── Feedback and metrics (phase E8) ─────────────────────────────────────────

/// <summary>POST /api/excel-ai/runs/{id}/feedback: <c>Rating</c> "up" or "down", an optional reason. One per person and answer; a new one replaces it.</summary>
public sealed record ExcelAiFeedbackWrite(string? Rating, string? Reason);

public sealed record ExcelAiFeedbackDto(Guid RunId, string Rating, string? Reason, DateTimeOffset At);

/// <summary>Latencies are in milliseconds over finished runs (null when there are none).</summary>
public sealed record ExcelAiRunMetricsDto(int Total, int Succeeded, int Failed, int Cancelled, int Open, IReadOnlyDictionary<string, int> FailedBy,
    long? P50Ms, long? P95Ms, double StepsPerRun, long InputTokens, long OutputTokens);

public sealed record ExcelAiToolMetricsDto(int Calls, int Errors, int Denied);

/// <summary><c>ParseFailed</c>: refused because the file could not be read (the others are rules working as meant).</summary>
public sealed record ExcelAiUploadMetricsDto(int Total, int Rejected, int ParseFailed, IReadOnlyDictionary<string, int> RejectedBy);

public sealed record ExcelAiFeedbackMetricsDto(int Up, int Down);

/// <summary><c>RejectionRate</c>: rejected ÷ decided (how often people overrule the assistant's proposals); null before any decision.</summary>
public sealed record ExcelAiProposalMetricsDto(int Sent, int Approved, int Rejected, int Pending, double? RejectionRate);

/// <summary>A rate at or above its threshold: <c>Code</c> model_failure_rate, parse_failure_rate, negative_feedback_rate or model_paused.</summary>
public sealed record ExcelAiAlertDto(string Code, double Rate, double Threshold, int Count, int Of);

/// <summary>GET /api/excel-ai/metrics (administrators): the factory's numbers over the last <c>days</c> (default 7).</summary>
public sealed record ExcelAiMetricsDto(
    Guid FactoryId, DateTimeOffset From, DateTimeOffset To, ExcelAiRunMetricsDto Runs, ExcelAiToolMetricsDto Tools, ExcelAiUploadMetricsDto Uploads,
    ExcelAiFeedbackMetricsDto Feedback, ExcelAiProposalMetricsDto Proposals, int Exports, int QueueDepth, bool ModelPaused, DateTimeOffset? ModelPausedUntil,
    IReadOnlyList<ExcelAiAlertDto> Alerts);

