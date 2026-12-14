using System.Text.Json;

namespace BunonBrain.Application.Dtos.ExcelAi;

// Wire contracts for asking the assistant: POST /api/excel-ai/sessions/{id}/messages
// (streamed as server-sent events, or 202 with the run), GET /api/excel-ai/runs/{id}
// (the trace, also the polling fallback), GET /api/excel-ai/runs/{id}/replay,
// GET /api/excel-ai/runs/{id}/events (follow a run again) and POST /api/excel-ai/runs/{id}/cancel.

/// <summary>A question for the assistant. <c>DatasetIds</c>: files of this session the question is about (optional; all are listed to the assistant anyway).</summary>
public sealed record ExcelAiMessageWrite(string? Text, IReadOnlyList<Guid>? DatasetIds = null);

/// <summary>
/// A run of the assistant. <c>Status</c>: QUEUED, RUNNING, SUCCEEDED, FAILED or CANCELLED. <c>ErrorCode</c> (i18n
/// <c>excelAi.notice.&lt;code&gt;</c>) says why a run failed or stopped; null otherwise. Tokens: null until the run ends
/// (or when the provider does not report them). <c>AnswerMessageId</c>: the assistant's message, once written.
/// </summary>
public sealed record ExcelAiRunDto(
    Guid Id, Guid SessionId, Guid FactoryId, string Status, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int StepCount,
    string? ModelProvider, string? ModelName, string PromptVersion, string? ErrorCode, int? InputTokens, int? OutputTokens,
    bool IsOwner, Guid? MessageId, Guid? AnswerMessageId);

/// <summary>What a step shows while it runs: i18n key <c>excelAi.progress.&lt;Code&gt;</c> with <c>Params</c>.</summary>
public sealed record ExcelAiStepLabel(string Code, IReadOnlyDictionary<string, string> Params);

/// <summary>
/// One step of a run (for "How I got this"). <c>Type</c>: PLAN (a model reply), TOOL, VALIDATE, ANSWER, CLARIFY or ERROR;
/// <c>Status</c>: OK, ERROR or DENIED. <c>Input</c>: the tool's arguments with personal values redacted.
/// <c>Output</c>: the stored result (tables capped at 50 rows here; the answer's blocks carry what is shown).
/// </summary>
public sealed record ExcelAiRunStepDto(
    int Idx, string Type, string? Tool, string Status, int DurationMs, DateTimeOffset CreatedAt, ExcelAiStepLabel Label,
    JsonElement Input, JsonElement? Output);

/// <summary>A run, its steps in order and its answer (the assistant message's content), when there is one.</summary>
public sealed record ExcelAiRunTraceDto(ExcelAiRunDto Run, IReadOnlyList<ExcelAiRunStepDto> Steps, JsonElement? Answer);

/// <summary>One frame of the replay: when the step began (ms after the run started) and how long it took.</summary>
public sealed record ExcelAiReplayFrame(int Idx, string Type, string? Tool, string Status, long OffsetMs, int DurationMs, ExcelAiStepLabel Label);

public sealed record ExcelAiReplayDto(ExcelAiRunDto Run, IReadOnlyList<ExcelAiReplayFrame> Frames, JsonElement? Answer);

/// <summary>A server-sent event of a run: <c>run</c>, <c>step</c>, <c>block</c>, <c>clarification</c>, <c>error</c> or <c>done</c>.</summary>
public sealed record ExcelAiRunEvent(string Event, object Data);

/// <summary>
/// GET /api/excel-ai/runs/{id}/scenario?base=t2: what the scenario panel starts from — an allocation proposal of the run
/// (or an earlier simulation), its lines and window, and the ruleset the run used.
/// </summary>
public sealed record ExcelAiScenarioBaseDto(
    string Base, string Tool, IReadOnlyList<string> Lines, int Requested, int Requests, DateOnly From, DateOnly To, decimal Smv, ExcelAiRulesetDto Ruleset);

public sealed record ExcelAiOvertimeWrite(decimal? HoursPerDay, int? Days, IReadOnlyList<string>? Lines);

/// <summary>
/// POST /api/excel-ai/runs/{id}/simulate: a what-if on a proposal of the run, worked out by the allocator without the
/// language model. Every field but <c>Base</c> is optional; at least one must describe a change. <c>Quantity</c> applies
/// when the proposal placed one request. Nothing is written.
/// </summary>
public sealed record ExcelAiSimulateRequest(
    string? Base, string? Label, ExcelAiOvertimeWrite? Overtime, decimal? EfficiencyChangePts, int? OperatorsChange,
    IReadOnlyList<string>? UnavailableLines, int? MaterialDelayDays, int? Quantity, DateOnly? DueDate);

/// <summary>The before/after comparison (a table block, same shape as in answers) and the totals behind it.</summary>
public sealed record ExcelAiSimulationDto(
    string Base, string Label, BunonBrain.Application.ExcelAi.Runtime.AnswerBlock Table, int AllocatedBefore, int AllocatedAfter, int UnallocatedBefore,
    int UnallocatedAfter, IReadOnlyList<string> Warnings, IReadOnlyList<string> Assumptions, ExcelAiRulesetDto Ruleset);
