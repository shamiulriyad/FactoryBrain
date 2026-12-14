using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;

namespace BunonBrain.Application.Abstractions.Interfaces;

/// <summary>Whether the language model Excel AI uses (Settings → AI) is configured. Behind an interface so tests can fake it.</summary>
public interface IExcelAiModelStatus
{
    DocAiStatus Status();
}

/// <summary>
/// Excel AI sessions, status and settings. Every call is limited to the
/// caller's factories (404 outside them) and to the caller's own sessions
/// unless they may see every session of the factory.
/// </summary>
public interface IExcelAiService
{
    Task<AccessResult<ExcelAiStatusDto>> StatusAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);

    Task<AccessResult<PagedResult<ExcelAiSessionDto>>> ListSessionsAsync(AccessContext caller, ExcelAiSessionQuery query, CancellationToken ct);
    Task<AccessResult<ExcelAiSessionDetailDto>> CreateSessionAsync(AccessContext caller, ExcelAiSessionCreate body, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiSessionDetailDto>> GetSessionAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<ExcelAiSessionDto>> RenameSessionAsync(AccessContext caller, Guid id, ExcelAiSessionRename body, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiSessionDto>> DeleteSessionAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);

    Task<AccessResult<ExcelAiSettingsDto>> GetSettingsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<ExcelAiSettingsDto>> UpdateSettingsAsync(AccessContext caller, ExcelAiSettingsWrite body, string? traceId, CancellationToken ct);
}

/// <summary>
/// The governed data catalog (XL-13..XL-15): which internal sources the caller may
/// read, what they contain, and scoped, validated, read-only queries over them,
/// run as the caller (their factory, lines and module permissions).
/// </summary>
public interface IExcelAiCatalogService
{
    Task<AccessResult<ExcelAiCatalogDto>> CatalogAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<ExcelAiSourceDetailDto>> DescribeAsync(AccessContext caller, string sourceId, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<ExcelAiQueryResultDto>> QueryAsync(AccessContext caller, ExcelAiQueryRequest request, string? traceId, CancellationToken ct);
}

/// <summary>
/// Uploaded Excel/CSV datasets: upload slots, the check-and-parse pipeline, the
/// profile, the person's column mapping, and deletion. Only the owner uploads,
/// maps or deletes; others with excel_ai.view_all_sessions may look.
/// </summary>
public interface IExcelAiUploadService
{
    Task<AccessResult<ExcelAiUploadInitDto>> InitAsync(AccessContext caller, ExcelAiUploadInit body, string? traceId, CancellationToken ct);
    /// <summary>The file's bytes, when uploads go through the API (no direct storage upload).</summary>
    Task<AccessResult<ExcelAiDatasetDto>> ReceiveAsync(AccessContext caller, Guid datasetId, Stream content, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiDatasetDetailDto>> CompleteAsync(AccessContext caller, Guid datasetId, string? traceId, CancellationToken ct);
    Task<AccessResult<IReadOnlyList<ExcelAiDatasetDto>>> ListAsync(AccessContext caller, Guid sessionId, CancellationToken ct);
    Task<AccessResult<ExcelAiDatasetDetailDto>> GetAsync(AccessContext caller, Guid datasetId, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiDatasetDetailDto>> MapAsync(AccessContext caller, Guid datasetId, ExcelAiMappingWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiDatasetDto>> DeleteAsync(AccessContext caller, Guid datasetId, string? traceId, CancellationToken ct);
}

/// <summary>Result of a malware scan: <c>CLEAN</c>, <c>INFECTED</c>, <c>NOT_CONFIGURED</c> or <c>FAILED</c>.</summary>
public sealed record ExcelAiScanResult(string Status, string? Engine, string? Threat = null)
{
    public const string Clean = "CLEAN";
    public const string Infected = "INFECTED";
    public const string NotConfigured = "NOT_CONFIGURED";
    public const string Failed = "FAILED";
}

/// <summary>
/// The malware scan hook of the upload pipeline. The server ships without a
/// scanner (status NOT_CONFIGURED, shown on the dataset); a deployment can
/// register one. When a scanner is registered and fails, the file is refused.
/// </summary>
public interface IExcelAiFileScanner
{
    Task<ExcelAiScanResult> ScanAsync(byte[] content, string fileName, CancellationToken ct);
}

/// <summary>A reply of the language model: one JSON object, and which provider and model gave it.</summary>
public sealed record ExcelAiModelReply(System.Text.Json.Nodes.JsonObject Json, string Provider, string Model);

/// <summary>
/// The language model the assistant plans with: the provider configured in Settings → AI, called through
/// the repo's existing client (one structured-JSON call per step; every call logged to ai_api_usage with
/// purpose <c>excel_ai</c> and the run as entity). Behind an interface so tests can script it.
/// Throws <see cref="DocumentExtractionException"/> with the client's codes when the call fails.
/// </summary>
public interface IExcelAiModel
{
    DocAiStatus Status();
    Task<ExcelAiModelReply> CompleteAsync(string system, string user, int maxTokens, Guid factoryId, Guid runId, Guid userId, CancellationToken ct);
}

/// <summary>
/// Asking the assistant: start a run for a message (as the caller), follow it, read its trace, replay it, cancel it.
/// Runs are visible to their owner, and to people who may see every session of the factory; only the owner cancels.
/// </summary>
public interface IExcelAiRunService
{
    Task<AccessResult<ExcelAiRunDto>> StartAsync(AccessContext caller, Guid sessionId, ExcelAiMessageWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiRunTraceDto>> TraceAsync(AccessContext caller, Guid runId, CancellationToken ct);
    Task<AccessResult<ExcelAiReplayDto>> ReplayAsync(AccessContext caller, Guid runId, CancellationToken ct);
    Task<AccessResult<ExcelAiRunDto>> CancelAsync(AccessContext caller, Guid runId, string? traceId, CancellationToken ct);
    /// <summary>The allocation proposal <paramref name="baseId"/> of the caller's own run, for the scenario panel.</summary>
    Task<AccessResult<ExcelAiScenarioBaseDto>> ScenarioBaseAsync(AccessContext caller, Guid runId, string? baseId, CancellationToken ct);
    /// <summary>A what-if on that proposal, without the language model; nothing is written.</summary>
    Task<AccessResult<ExcelAiSimulationDto>> SimulateAsync(AccessContext caller, Guid runId, ExcelAiSimulateRequest body, CancellationToken ct);
    /// <summary>The run, when the caller may follow it (its owner, or someone who may see every session of the factory).</summary>
    Task<AccessResult<ExcelAiRunDto>> FindAsync(AccessContext caller, Guid runId, CancellationToken ct);
    /// <summary>The run's events from the start, then live until it ends: run, step…, block…, clarification?, error?, done.</summary>
    IAsyncEnumerable<ExcelAiRunEvent> FollowAsync(Guid runId, CancellationToken ct);
}

/// <summary>
/// Excel AI actions (phase E7). Export writes an .xlsx of an answer. Apply sends an allocation proposal of the caller's own
/// answer to the Approvals queue (D-3): nothing reaches the plan until another person who may create allocations approves it,
/// and the allocations are then created as that approver through the Planning module, with all its checks.
/// </summary>
public interface IExcelAiActionService
{
    Task<AccessResult<ExcelAiExportFile>> ExportAsync(AccessContext caller, ExcelAiExportRequest body, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiApplyPreviewDto>> ApplyAsync(AccessContext caller, ExcelAiApplyRequest body, bool dryRun, string? idempotencyKey, string? traceId, CancellationToken ct);
    Task<AccessResult<IReadOnlyList<ExcelAiOrderOptionDto>>> OrdersAsync(AccessContext caller, Guid runId, CancellationToken ct);
    Task<AccessResult<ExcelAiProposalDto>> ProposalAsync(AccessContext caller, Guid id, CancellationToken ct);
}

/// <summary>
/// The approval hook (D-3): deciding an approval that is an Excel AI proposal. Returns null when the approval is not one
/// (the Approvals service then decides it as usual). The proposer can't approve their own proposal.
/// </summary>
public interface IExcelAiProposalDecider
{
    Task<BunonBrain.Application.Dtos.Approvals.ApprovalDecisionResult?> DecideAsync(
        AccessContext caller, string approvalId, bool approve, string? reason, BunonBrain.Application.Dtos.Approvals.ApprovalActor actor, string? traceId, CancellationToken ct);

    /// <summary>The proposals behind these approvals (for the Approvals list), by approval id.</summary>
    Task<IReadOnlyDictionary<string, ExcelAiProposalDto>> ForApprovalsAsync(IReadOnlyCollection<string> approvalIds, CancellationToken ct);
}

/// <summary>The analysis ruleset's versions: an administrator proposes, another administrator approves (section 14).</summary>
public interface IExcelAiRulesetService
{
    Task<AccessResult<ExcelAiRulesetListDto>> ListAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<ExcelAiRulesetVersionDto>> ProposeAsync(AccessContext caller, ExcelAiRulesetWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiRulesetVersionDto>> DecideAsync(AccessContext caller, Guid id, bool approve, string? note, string? traceId, CancellationToken ct);
}

/// <summary>Saved analyses, re-run on fresh dates without the language model (no schedule yet: decision 2026-12-14).</summary>
public interface IExcelAiTemplateService
{
    Task<AccessResult<IReadOnlyList<ExcelAiTemplateDto>>> ListAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<ExcelAiTemplateDto>> CreateAsync(AccessContext caller, ExcelAiTemplateWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiTemplateDto>> RenameAsync(AccessContext caller, Guid id, string? name, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiTemplateDto>> DeleteAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<ExcelAiTemplateRunDto>> RunAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
}

/// <summary>Feedback on answers and the feature's usage and quality numbers (sections 17–18).</summary>
public interface IExcelAiMetricsService
{
    Task<AccessResult<ExcelAiFeedbackDto>> FeedbackAsync(AccessContext caller, Guid runId, ExcelAiFeedbackWrite body, CancellationToken ct);
    Task<AccessResult<ExcelAiMetricsDto>> MetricsAsync(AccessContext caller, Guid? factoryId, int? days, CancellationToken ct);
}

