using System.Text.Json;
using BunonBrain.Application.ExcelAi;

namespace BunonBrain.Application.Dtos.ExcelAi;

// Wire contracts for /api/excel-ai/**. Instants are UTC. The API omits null
// fields: an absent field means null, and each record says what null means.

/// <summary>
/// What the caller may do in Excel AI in this factory, after the factory's role
/// switches. <c>ReadOnly</c>: the Management Viewer's read-only mode (no upload,
/// apply or schedule). The <c>*DisabledReason</c> fields are i18n keys, null when allowed.
/// </summary>
public sealed record ExcelAiCapabilitiesDto(
    bool View, bool QueryInternal, bool UploadExternal, bool RunAnalysis, bool Simulate, bool Export, bool ApplyDraft,
    bool ScheduleReport, bool ViewAllSessions, bool ManageSettings, bool ReadOnly,
    string? UploadDisabledReason, string? ApplyDisabledReason);

public sealed record ExcelAiLimitsDto(
    int MaxFileMb, int SupervisorMaxFileMb, int MaxSheets, int MaxRows, int MaxColumns, int MaxFilesPerSession,
    int DailyUploadsPerUser, int RetentionDays, int MaxSteps, int MaxToolCalls, int DailyTokenBudget)
{
    public static ExcelAiLimitsDto From(ExcelAiLimits l) => new(l.MaxFileMb, l.SupervisorMaxFileMb, l.MaxSheets, l.MaxRows, l.MaxColumns,
        l.MaxFilesPerSession, l.DailyUploadsPerUser, l.RetentionDays, l.MaxSteps, l.MaxToolCalls, l.DailyTokenBudget);
}

/// <summary>
/// GET /api/excel-ai/status. <c>Health</c>: <c>online</c> (the language model is
/// configured), <c>degraded</c> (it isn't: data, datasets, saved analyses and
/// exports still work, Send is off). <c>HealthReason</c>: i18n key, null when online.
/// <c>Provider</c>/<c>Model</c>: null when not configured.
/// </summary>
public sealed record ExcelAiStatusDto(
    Guid FactoryId, string FactoryName, string Health, string? HealthReason, string? Provider, string? Model,
    string PromptVersion, ExcelAiCapabilitiesDto Capabilities, ExcelAiLimitsDto Limits, ExcelAiRulesetDto Ruleset, DateTimeOffset CheckedAt);

/// <summary>
/// The analysis rules in force: the factory's active ruleset version, or the defaults (<c>Version</c> and <c>Id</c> null).
/// <c>OvertimeEfficiencyPct</c>: null = each line's own efficiency.
/// </summary>
public sealed record ExcelAiRulesetDto(
    string Label, Guid? Id, int? Version, decimal MaxUtilizationPct, decimal? OvertimeEfficiencyPct, decimal ChangeoverLossPct, int MinBatch,
    decimal AtRiskMarginPct, decimal DhuThresholdPct, decimal ReconcileTolerancePct)
{
    public static ExcelAiRulesetDto From(BunonBrain.Application.ExcelAi.Skills.SkillRuleset r) =>
        new(r.Label, r.Id, r.Version, r.MaxUtilizationPct, r.OvertimeEfficiencyPct, r.ChangeoverLossPct, r.MinBatch, r.AtRiskMarginPct, r.DhuThresholdPct, r.ReconcileTolerancePct);
}

public sealed record ExcelAiSessionDto(
    Guid Id, Guid FactoryId, string Title, string Status, DateTimeOffset CreatedAt, DateTimeOffset LastActiveAt,
    string OwnerEmail, bool IsMine, int MessageCount);

/// <summary>A message. <c>Content</c> is a JSON object (the user's text, or the assistant's blocks). <c>RunId</c>: null for messages without a run.</summary>
public sealed record ExcelAiMessageDto(Guid Id, string Role, JsonElement Content, Guid? RunId, DateTimeOffset CreatedAt);

public sealed record ExcelAiSessionDetailDto(ExcelAiSessionDto Session, IReadOnlyList<ExcelAiMessageDto> Messages);

/// <summary>POST /api/excel-ai/sessions. <c>FactoryId</c>: required only for someone who reaches several factories. <c>Title</c>: default "New analysis".</summary>
public sealed record ExcelAiSessionCreate(Guid? FactoryId, string? Title);

public sealed record ExcelAiSessionRename(string? Title);

/// <summary>GET /api/excel-ai/sessions. <c>All</c>: every session of the factory (needs excel_ai.view_all_sessions); otherwise your own.</summary>
public sealed record ExcelAiSessionQuery(Guid? FactoryId = null, string? Search = null, bool All = false, int Page = 1, int PageSize = 20, DateOnly? From = null, DateOnly? To = null);

/// <summary>
/// GET/PUT /api/excel-ai/settings. <c>IsDefault</c>: nothing saved yet (server
/// defaults). <c>UpdatedAt</c>/<c>UpdatedByEmail</c>: null until first saved.
/// <c>SwitchableRoles</c>: the roles that may be switched off.
/// </summary>
public sealed record ExcelAiSettingsDto(
    Guid FactoryId, ExcelAiLimitsDto Limits, ExcelAiLimitsDto Caps, IReadOnlyList<string> DisabledRoles, IReadOnlyList<string> SwitchableRoles,
    bool ViewerEphemeralUpload, bool IsDefault, DateTimeOffset? UpdatedAt, string? UpdatedByEmail, uint? Version);

/// <summary>PUT /api/excel-ai/settings body. Null fields stay unchanged. <c>ExpectedVersion</c>: required once settings were saved.</summary>
public sealed record ExcelAiSettingsWrite(
    Guid? FactoryId,
    int? MaxFileMb, int? SupervisorMaxFileMb, int? MaxSheets, int? MaxRows, int? MaxColumns, int? MaxFilesPerSession,
    int? DailyUploadsPerUser, int? RetentionDays, int? MaxSteps, int? MaxToolCalls, int? DailyTokenBudget,
    IReadOnlyList<string>? DisabledRoles, bool? ViewerEphemeralUpload, uint? ExpectedVersion, string? Reason);
