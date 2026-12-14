namespace BunonBrain.Domain.Entities;

// Excel AI Analysis: a chat assistant that analyses the factory's own data
// (read through a governed catalog, as the signed-in user) and uploaded
// Excel/CSV sheets. Every row belongs to one factory (company). The
// assistant never writes factory data: an "apply" becomes a proposal that
// another person approves. See docs/excel-ai/.

/// <summary>One conversation of one user in one factory.</summary>
public class ExcelAiSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid UserId { get; set; }
    public string UserEmail { get; set; } = default!;
    public string Title { get; set; } = default!;
    /// <summary><c>ACTIVE</c> or <c>DELETED</c> (soft delete; the audit log keeps who and when).</summary>
    public string Status { get; set; } = "ACTIVE";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastActiveAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedByEmail { get; set; }
    public uint Version { get; set; }
}

/// <summary>A message of a session: the user's text, or the assistant's structured blocks.</summary>
public class ExcelAiMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public Guid FactoryId { get; set; }
    /// <summary><c>USER</c> or <c>ASSISTANT</c>.</summary>
    public string Role { get; set; } = default!;
    /// <summary>JSON object: the user's text and attachments, or the assistant's response blocks.</summary>
    public string ContentJson { get; set; } = "{}";
    /// <summary>The run that produced (assistant) or was started by (user) this message.</summary>
    public Guid? RunId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>An uploaded sheet, or a snapshot of internal data taken during a run.</summary>
public class ExcelAiDataset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid OwnerUserId { get; set; }
    /// <summary><c>EXTERNAL</c> (uploaded file) or <c>INTERNAL_SNAPSHOT</c> (catalog query result).</summary>
    public string Origin { get; set; } = "EXTERNAL";
    public string FileName { get; set; } = default!;
    /// <summary>SHA-256 of the file (hex), or of the snapshot's canonical JSON.</summary>
    public string? FileHash { get; set; }
    /// <summary>Key of the uploaded file in the private file store (chosen when the upload slot is issued); null after deletion.</summary>
    public string? StorageKey { get; set; }
    /// <summary>Key of the parsed rows (gzip JSON) in the private file store; null until parsed and after deletion.</summary>
    public string? DataKey { get; set; }
    public long SizeBytes { get; set; }
    /// <summary>JSON array: sheets with header row, row and column counts, hidden flag.</summary>
    public string SheetsJson { get; set; } = "[]";
    /// <summary>JSON object: the data-quality profile (types, null rates, duplicates, warnings); for a refused file, <c>{"rejectParams": {...}}</c>.</summary>
    public string ProfileJson { get; set; } = "{}";
    /// <summary>JSON object: the confirmed column mapping (column → BunonBrain concept); empty until confirmed.</summary>
    public string MappingJson { get; set; } = "{}";
    /// <summary>
    /// JSON object, for <c>INTERNAL_SNAPSHOT</c> only: the catalog query (source, metrics, filters, period),
    /// the scope it ran with, the "as of" time and the result table, so later steps reuse exactly these numbers.
    /// </summary>
    public string? SnapshotJson { get; set; }
    /// <summary><c>AWAITING_UPLOAD</c>, <c>PARSING</c>, <c>MAPPING_NEEDED</c>, <c>READY</c>, <c>REJECTED</c> or <c>DELETED</c>.</summary>
    public string Status { get; set; } = "AWAITING_UPLOAD";
    /// <summary>Why the file was refused (error code), when <see cref="Status"/> is <c>REJECTED</c>.</summary>
    public string? RejectCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When the file and everything derived from it are deleted.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public uint Version { get; set; }
}

/// <summary>One run of the assistant: the plan, tool calls and answer for one user message.</summary>
public class ExcelAiRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid UserId { get; set; }
    public Guid? MessageId { get; set; }
    public string? ModelProvider { get; set; }
    public string? ModelName { get; set; }
    /// <summary>Version of the stored system prompt the run used.</summary>
    public string PromptVersion { get; set; } = default!;
    public Guid? RulesetId { get; set; }
    public int? RulesetVersion { get; set; }
    /// <summary><c>QUEUED</c>, <c>RUNNING</c>, <c>SUCCEEDED</c>, <c>FAILED</c> or <c>CANCELLED</c>.</summary>
    public string Status { get; set; } = "QUEUED";
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; set; }
    public int StepCount { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public string? ErrorCode { get; set; }
    public uint Version { get; set; }
}

/// <summary>One step of a run (plan, tool call, validation, answer), for "How I got this" and replay.</summary>
public class ExcelAiRunStep
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RunId { get; set; }
    public int Idx { get; set; }
    /// <summary><c>PLAN</c>, <c>TOOL</c>, <c>VALIDATE</c>, <c>ANSWER</c>, <c>CLARIFY</c> or <c>ERROR</c>.</summary>
    public string Type { get; set; } = default!;
    public string? ToolName { get; set; }
    /// <summary>JSON: the tool's arguments with personal data redacted.</summary>
    public string InputRedactedJson { get; set; } = "{}";
    /// <summary>JSON: the tool's (truncated) result, or a reference to a dataset snapshot.</summary>
    public string? OutputJson { get; set; }
    public int DurationMs { get; set; }
    /// <summary><c>OK</c>, <c>ERROR</c> or <c>DENIED</c>.</summary>
    public string Status { get; set; } = "OK";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A decision block shown to a person and what they did with it (feedback and override tracking).</summary>
public class ExcelAiDecision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RunId { get; set; }
    public Guid FactoryId { get; set; }
    public string BlockJson { get; set; } = "{}";
    /// <summary><c>ACCEPTED</c>, <c>MODIFIED</c>, <c>REJECTED</c>, or null while unanswered.</summary>
    public string? UserResponse { get; set; }
    /// <summary>Thumbs up (1), down (-1) or none.</summary>
    public int? Rating { get; set; }
    public string? Reason { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? ActorEmail { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>An action taken on a result: export, simulation, or a proposal sent for approval.</summary>
public class ExcelAiAction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? RunId { get; set; }
    public Guid FactoryId { get; set; }
    /// <summary><c>EXPORT</c>, <c>SIMULATE</c> or <c>APPLY_DRAFT</c>.</summary>
    public string Type { get; set; } = default!;
    /// <summary>The module the action is for (e.g. <c>planning.allocations</c>), when any.</summary>
    public string? TargetModule { get; set; }
    /// <summary>What the action created there (e.g. the approval request id), when any.</summary>
    public string? TargetId { get; set; }
    /// <summary>Client-supplied key: repeating a request with the same key creates nothing new.</summary>
    public string? IdempotencyKey { get; set; }
    /// <summary><c>DONE</c>, <c>PENDING_APPROVAL</c>, <c>APPROVED</c>, <c>REJECTED</c> or <c>FAILED</c>.</summary>
    public string Status { get; set; } = "DONE";
    /// <summary>JSON: what was exported, simulated or proposed (the proposal is applied only on approval).</summary>
    public string PayloadJson { get; set; } = "{}";
    public Guid CreatedByUserId { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? DecidedByUserId { get; set; }
    public string? DecidedByEmail { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// A versioned set of analysis rules (max planned utilisation, tolerances,
/// overtime efficiency, ...). A new version is a draft until another person
/// approves it; then it replaces the active version of the same name.
/// </summary>
public class ExcelAiRuleset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public string Name { get; set; } = default!;
    public int Version { get; set; }
    public string ParamsJson { get; set; } = "{}";
    /// <summary><c>PENDING_APPROVAL</c>, <c>ACTIVE</c>, <c>RETIRED</c> or <c>REJECTED</c>.</summary>
    public string Status { get; set; } = "PENDING_APPROVAL";
    public string? ChangeNote { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public Guid? ApprovedByUserId { get; set; }
    public string? ApprovedByEmail { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ApprovedAt { get; set; }
    public uint RowVersion { get; set; }
}

/// <summary>A saved analysis that can produce a draft report on a schedule.</summary>
public class ExcelAiTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid OwnerUserId { get; set; }
    public string OwnerEmail { get; set; } = default!;
    public string Name { get; set; } = default!;
    public string DefinitionJson { get; set; } = "{}";
    /// <summary>JSON schedule (frequency, time), or null for a template run by hand.</summary>
    public string? ScheduleJson { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastRunAt { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// A factory's Excel AI settings: limits (never above the server's hard caps),
/// retention, which roles have the feature switched off, and the Management
/// Viewer upload switch. No row = the server defaults.
/// </summary>
public class ExcelAiSettingsRecord
{
    public Guid FactoryId { get; set; }
    public int MaxFileMb { get; set; }
    public int SupervisorMaxFileMb { get; set; }
    public int MaxSheets { get; set; }
    public int MaxRows { get; set; }
    public int MaxColumns { get; set; }
    public int MaxFilesPerSession { get; set; }
    public int DailyUploadsPerUser { get; set; }
    public int RetentionDays { get; set; }
    public int MaxSteps { get; set; }
    public int MaxToolCalls { get; set; }
    public int DailyTokenBudget { get; set; }
    /// <summary>JSON array of role ids for which Excel AI is switched off in this factory.</summary>
    public string DisabledRolesJson { get; set; } = "[]";
    public bool ViewerEphemeralUpload { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string UpdatedByEmail { get; set; } = default!;
    public uint Version { get; set; }
}
