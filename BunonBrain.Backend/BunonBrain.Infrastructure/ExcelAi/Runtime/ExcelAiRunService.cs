using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Application.ExcelAi.Skills;
using BunonBrain.Application.Planning;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Runtime;

/// <summary>
/// Asking the assistant. A question becomes the person's message and a QUEUED run, which the
/// background worker executes as them; the page follows it as server-sent events (or polls the
/// trace). Only the session's owner asks and cancels; people who may see every session of the
/// factory may read a run's trace. Starting and cancelling a run are audit-logged.
/// </summary>
public sealed class ExcelAiRunService : IExcelAiRunService
{
    public const string EntityRun = "excel_ai_run";
    public const int MaxText = 4000;
    /// <summary>Open runs one person may have at once (across sessions).</summary>
    public const int MaxOpenRunsPerUser = 3;
    public const int TracePreviewRows = 50;
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly BunonBrainDbContext _db;
    private readonly IExcelAiModel _model;
    private readonly ExcelAiRunQueue _queue;
    private readonly ExcelAiRunRegistry _registry;

    private readonly ExcelAiModelBreaker _breaker;

    public ExcelAiRunService(BunonBrainDbContext db, IExcelAiModel model, ExcelAiRunQueue queue, ExcelAiRunRegistry registry, ExcelAiModelBreaker breaker)
    {
        _db = db; _model = model; _queue = queue; _registry = registry; _breaker = breaker;
    }

    public async Task<AccessResult<ExcelAiRunDto>> StartAsync(AccessContext caller, Guid sessionId, ExcelAiMessageWrite body, string? traceId, CancellationToken ct)
    {
        var session = await _db.ExcelAiSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.Status == "ACTIVE" && s.UserId == caller.UserId, ct);
        // Someone else's session (even one an administrator may read) can't be asked in: it would act as its owner.
        if (session is null || !caller.CanAccessFactory(session.FactoryId)) return AccessResult<ExcelAiRunDto>.NotFound("session_not_found", "Session not found.");
        var open = await ExcelAiAccess.OpenAsync(_db, caller, session.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiRunDto>();
        if (!open.Permissions!.Contains(Permissions.ExcelAiRunAnalysis))
            return AccessResult<ExcelAiRunDto>.Forbidden("permission_denied", "Your role can't ask the assistant.");

        var text = body?.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return AccessResult<ExcelAiRunDto>.Invalid("text_required", "Write a question.");
        if (text.Length > MaxText) return AccessResult<ExcelAiRunDto>.Invalid("text_too_long", $"A question has at most {MaxText} characters.");
        var datasetIds = (body!.DatasetIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (datasetIds.Count > 0)
        {
            var known = await _db.ExcelAiDatasets.CountAsync(d => datasetIds.Contains(d.Id) && d.SessionId == session.Id && d.DeletedAt == null, ct);
            if (known != datasetIds.Count) return AccessResult<ExcelAiRunDto>.Invalid("dataset_not_in_session", "Attach only files of this analysis.");
        }

        var model = _model.Status();
        if (!model.Configured) return new AccessResult<ExcelAiRunDto>(AccessOutcome.Invalid, null, "model_not_configured", model.Reason ?? "No language model is configured.");
        if (_breaker.IsOpen) return new AccessResult<ExcelAiRunDto>(AccessOutcome.Invalid, null, "model_unavailable", "The language model keeps failing; asking is paused for a minute. Data, saved analyses and exports still work.");
        if (await _db.ExcelAiRuns.AnyAsync(r => r.SessionId == session.Id && (r.Status == "QUEUED" || r.Status == "RUNNING"), ct))
            return AccessResult<ExcelAiRunDto>.Conflict("run_in_progress", "The assistant is still working on this analysis. Wait for it or stop it.");
        if (await _db.ExcelAiRuns.CountAsync(r => r.UserId == caller.UserId && (r.Status == "QUEUED" || r.Status == "RUNNING"), ct) >= MaxOpenRunsPerUser)
            return new AccessResult<ExcelAiRunDto>(AccessOutcome.Invalid, null, "too_many_runs", $"You already have {MaxOpenRunsPerUser} questions running. Wait for one to finish.");
        var clock = await FactoryClock.LoadAsync(_db, session.FactoryId, ct);
        if (await ExcelAiAgentRuntime.TokensTodayAsync(_db, session.FactoryId, clock, DateTimeOffset.UtcNow, ct) >= open.Settings!.Limits.DailyTokenBudget)
            return new AccessResult<ExcelAiRunDto>(AccessOutcome.Invalid, null, "token_budget", "The factory's daily budget for the assistant is used up. It resets at midnight factory time.");

        var now = DateTimeOffset.UtcNow;
        var message = new ExcelAiMessage
        {
            SessionId = session.Id, FactoryId = session.FactoryId, Role = "USER", CreatedAt = now,
            ContentJson = JsonSerializer.Serialize(new { text, datasetIds }, Json),
        };
        var run = new ExcelAiRun
        {
            SessionId = session.Id, FactoryId = session.FactoryId, UserId = caller.UserId, MessageId = message.Id, Status = "QUEUED",
            PromptVersion = ExcelAiOptions.PromptVersion, ModelProvider = model.Provider is { } p ? Clip(p, 40) : null,
            ModelName = model.Model is { } m ? Clip(m, 120) : null, StartedAt = now,
        };
        message.RunId = run.Id;
        _db.ExcelAiMessages.Add(message);
        _db.ExcelAiRuns.Add(run);
        session.LastActiveAt = now;
        // A new analysis takes its first question as its title.
        if (session.Title == ExcelAiService.DefaultTitle && !await _db.ExcelAiMessages.AnyAsync(x => x.SessionId == session.Id, ct))
            session.Title = Clip(text.ReplaceLineEndings(" "), 80);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.run_started", EntityRun, run.Id.ToString(), null, run.Status,
            $"Excel AI question in session {session.Id} ({text.Length} characters)", traceId, session.FactoryId));
        await _db.SaveChangesAsync(ct);

        if (!_queue.TryEnqueue(new ExcelAiRunWork(run.Id, caller, traceId)))
        {
            run.Status = "FAILED"; run.ErrorCode = "busy"; run.EndedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(CancellationToken.None);
            return new AccessResult<ExcelAiRunDto>(AccessOutcome.Invalid, null, "busy", "The assistant is busy. Try again in a minute.");
        }
        return AccessResult<ExcelAiRunDto>.Created(Dto(caller, run, null));
    }

    public async Task<AccessResult<ExcelAiRunDto>> FindAsync(AccessContext caller, Guid runId, CancellationToken ct)
    {
        var (run, error) = await VisibleAsync(caller, runId, ct);
        if (error is not null) return error.As<ExcelAiRunDto>();
        return AccessResult<ExcelAiRunDto>.Ok(Dto(caller, run!, await AnswerIdAsync(run!.Id, ct)));
    }

    public async Task<AccessResult<ExcelAiRunTraceDto>> TraceAsync(AccessContext caller, Guid runId, CancellationToken ct)
    {
        var (run, error) = await VisibleAsync(caller, runId, ct);
        if (error is not null) return error.As<ExcelAiRunTraceDto>();
        var steps = await _db.ExcelAiRunSteps.AsNoTracking().Where(s => s.RunId == runId).OrderBy(s => s.Idx).ToListAsync(ct);
        var (answerId, answer) = await AnswerAsync(runId, ct);
        var dtos = steps.Select(s => new ExcelAiRunStepDto(s.Idx, s.Type, s.ToolName, s.Status, s.DurationMs, s.CreatedAt, LabelOf(s),
            Element(StripLabel(s.InputRedactedJson)), s.OutputJson is null ? null : Element(Preview(s.OutputJson)))).ToList();
        return AccessResult<ExcelAiRunTraceDto>.Ok(new ExcelAiRunTraceDto(Dto(caller, run!, answerId), dtos, answer));
    }

    public async Task<AccessResult<ExcelAiReplayDto>> ReplayAsync(AccessContext caller, Guid runId, CancellationToken ct)
    {
        var (run, error) = await VisibleAsync(caller, runId, ct);
        if (error is not null) return error.As<ExcelAiReplayDto>();
        var steps = await _db.ExcelAiRunSteps.AsNoTracking().Where(s => s.RunId == runId).OrderBy(s => s.Idx).ToListAsync(ct);
        var (answerId, answer) = await AnswerAsync(runId, ct);
        var frames = steps.Select(s => new ExcelAiReplayFrame(s.Idx, s.Type, s.ToolName, s.Status,
            Math.Max(0, (long)(s.CreatedAt - run!.StartedAt).TotalMilliseconds - s.DurationMs), s.DurationMs, LabelOf(s))).ToList();
        return AccessResult<ExcelAiReplayDto>.Ok(new ExcelAiReplayDto(Dto(caller, run!, answerId), frames, answer));
    }

    public async Task<AccessResult<ExcelAiRunDto>> CancelAsync(AccessContext caller, Guid runId, string? traceId, CancellationToken ct)
    {
        var (found, error) = await VisibleAsync(caller, runId, ct);
        if (error is not null) return error.As<ExcelAiRunDto>();
        if (found!.UserId != caller.UserId) return AccessResult<ExcelAiRunDto>.Forbidden("not_run_owner", "Only the person who asked can stop it.");
        var run = await _db.ExcelAiRuns.FirstAsync(r => r.Id == runId, ct);
        if (run.Status is not ("QUEUED" or "RUNNING")) return AccessResult<ExcelAiRunDto>.Conflict("run_finished", "The run has already finished.");
        var before = run.Status;
        run.Status = "CANCELLED";
        run.ErrorCode = "cancelled";
        run.EndedAt = DateTimeOffset.UtcNow;
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.run_cancelled", EntityRun, run.Id.ToString(), before, run.Status, "Excel AI run stopped", traceId, run.FactoryId));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return AccessResult<ExcelAiRunDto>.Conflict("run_finished", "The run finished just now."); }
        _registry.Cancel(run.Id);
        _registry.Pulse(run.Id);
        return AccessResult<ExcelAiRunDto>.Ok(Dto(caller, run, null));
    }

    public async IAsyncEnumerable<ExcelAiRunEvent> FollowAsync(Guid runId, [EnumeratorCancellation] CancellationToken ct)
    {
        var lastIdx = -1;
        var first = true;
        var lastSent = DateTimeOffset.UtcNow;
        while (true)
        {
            var run = await _db.ExcelAiRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct);
            if (run is null) yield break;
            if (first)
            {
                first = false;
                yield return new ExcelAiRunEvent("run", new { runId = run.Id, sessionId = run.SessionId, status = run.Status });
                lastSent = DateTimeOffset.UtcNow;
            }
            var steps = await _db.ExcelAiRunSteps.AsNoTracking().Where(s => s.RunId == runId && s.Idx > lastIdx).OrderBy(s => s.Idx).ToListAsync(ct);
            foreach (var s in steps)
            {
                lastIdx = s.Idx;
                yield return new ExcelAiRunEvent("step", new { idx = s.Idx, type = s.Type, tool = s.ToolName, status = s.Status, durationMs = s.DurationMs, label = LabelOf(s) });
                lastSent = DateTimeOffset.UtcNow;
            }
            if (run.Status is not ("QUEUED" or "RUNNING"))
            {
                // Steps written just before the run closed.
                foreach (var s in await _db.ExcelAiRunSteps.AsNoTracking().Where(s => s.RunId == runId && s.Idx > lastIdx).OrderBy(s => s.Idx).ToListAsync(ct))
                {
                    lastIdx = s.Idx;
                    yield return new ExcelAiRunEvent("step", new { idx = s.Idx, type = s.Type, tool = s.ToolName, status = s.Status, durationMs = s.DurationMs, label = LabelOf(s) });
                }
                var (answerId, answer) = await AnswerAsync(runId, ct);
                if (answer is { } a && a.TryGetProperty("blocks", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
                {
                    var i = 0;
                    foreach (var b in blocks.EnumerateArray())
                    {
                        yield return new ExcelAiRunEvent("block", new { index = i++, block = b });
                        if (b.TryGetProperty("type", out var t) && t.GetString() == BlockTypes.Clarification) yield return new ExcelAiRunEvent("clarification", b);
                    }
                }
                if (run.Status != "SUCCEEDED") yield return new ExcelAiRunEvent("error", new { code = run.ErrorCode ?? "failed", status = run.Status });
                yield return new ExcelAiRunEvent("done", new { runId = run.Id, status = run.Status, errorCode = run.ErrorCode, messageId = answerId, answer });
                yield break;
            }
            if (DateTimeOffset.UtcNow - lastSent >= Heartbeat)
            {
                yield return new ExcelAiRunEvent("ping", new { });
                lastSent = DateTimeOffset.UtcNow;
            }
            await _registry.WaitAsync(runId, TimeSpan.FromSeconds(1), ct);
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>A run the caller may see: theirs, or any of the factory's with excel_ai.view_all_sessions (404 otherwise, also for guessed ids).</summary>
    // ── Scenario panel ──────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiScenarioBaseDto>> ScenarioBaseAsync(AccessContext caller, Guid runId, string? baseId, CancellationToken ct)
    {
        var b = await ProposalAsync(caller, runId, baseId, ct);
        if (b.Error is not null) return b.Error.As<ExcelAiScenarioBaseDto>();
        var input = b.Input!;
        var r = await ExcelAiRulesets.OfRunAsync(_db, b.Run!.FactoryId, b.Run.RulesetId, ct);
        return AccessResult<ExcelAiScenarioBaseDto>.Ok(new ExcelAiScenarioBaseDto(b.Base!, b.Tool!, input.Lines.Select(l => l.Name).ToList(),
            input.Requests.Sum(q => q.Quantity), input.Requests.Count, input.From, input.To, input.Smv, ExcelAiRulesetDto.From(r)));
    }

    public async Task<AccessResult<ExcelAiSimulationDto>> SimulateAsync(AccessContext caller, Guid runId, ExcelAiSimulateRequest body, CancellationToken ct)
    {
        var b = await ProposalAsync(caller, runId, body?.Base, ct);
        if (b.Error is not null) return b.Error.As<ExcelAiSimulationDto>();
        var input = b.Input!;
        AccessResult<ExcelAiSimulationDto> Bad(string code, string message) => AccessResult<ExcelAiSimulationDto>.Invalid(code, message);

        bool Known(string name) => input.Lines.Any(l => string.Equals(l.Name, name.Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(l.Id, name.Trim(), StringComparison.OrdinalIgnoreCase));
        OvertimeSpec? overtime = null;
        if (body!.Overtime is { } o && (o.HoursPerDay is not null || o.Days is not null))
        {
            if (o.HoursPerDay is not (> 0 and <= 8)) return Bad("overtime_hours", "Overtime is more than 0 and at most 8 hours a day.");
            if (o.Days is not (>= 1 and <= CapacityService.MaxDays)) return Bad("overtime_days", $"Overtime covers 1 to {CapacityService.MaxDays} working days.");
            var lines = o.Lines?.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            if (lines?.FirstOrDefault(x => !Known(x)) is { } unknown) return Bad("unknown_line", $"The proposal has no line '{unknown}'.");
            overtime = new OvertimeSpec(o.HoursPerDay.Value, o.Days.Value, lines is { Count: > 0 } ? lines : null);
        }
        if (body.EfficiencyChangePts is < -100 or > 100) return Bad("efficiency_change", "The efficiency change is -100 to 100 points.");
        if (body.OperatorsChange is < -10_000 or > 10_000) return Bad("operators_change", "The operator change is -10000 to 10000.");
        if (body.MaterialDelayDays is < 0 or > 60) return Bad("material_delay", "A material delay is 0 to 60 working days.");
        if (body.Quantity is < 1 or > 10_000_000) return Bad("quantity", "The quantity is 1 to 10,000,000.");
        if (body.Quantity is not null && input.Requests.Count != 1) return Bad("quantity_many_requests", "The proposal placed several requests; change them one at a time in the chat.");
        var unavailable = body.UnavailableLines?.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (unavailable?.FirstOrDefault(x => !Known(x)) is { } missing) return Bad("unknown_line", $"The proposal has no line '{missing}'.");
        var label = string.IsNullOrWhiteSpace(body.Label) ? "scenario" : body.Label.Trim();
        if (label.Length > 80) label = label[..80];
        var scenario = new Scenario(label, overtime, body.EfficiencyChangePts ?? 0, body.OperatorsChange ?? 0, unavailable is { Count: > 0 } ? unavailable : null,
            body.MaterialDelayDays ?? 0, body.Quantity, body.DueDate);
        if (scenario.IsEmpty) return Bad("scenario_empty", "Change at least one thing: overtime, efficiency, operators, lines, material, quantity or date.");

        // The run's own rules, so the base reads exactly as it did in the answer.
        var r = await ExcelAiRulesets.OfRunAsync(_db, b.Run!.FactoryId, b.Run.RulesetId, ct);
        var after = Allocator.Apply(input, scenario);
        var ra = Allocator.Allocate(input, r);
        var rb = Allocator.Allocate(after, r);
        var table = Allocator.CompareTable(ra, rb, after, label);
        return AccessResult<ExcelAiSimulationDto>.Ok(new ExcelAiSimulationDto(b.Base!, label, AnswerBuilder.Plain(table, b.Base!), ra.Allocated, rb.Allocated,
            ra.Unallocated, rb.Unallocated, rb.Warnings, rb.Assumptions, ExcelAiRulesetDto.From(r)));
    }

    private sealed record Proposal(ExcelAiRun? Run, string? Base, string? Tool, PlanInput? Input, ExcelAiProblem? Error);

    private static Proposal Refused(AccessOutcome outcome, string code, string message) => new(null, null, null, null, new ExcelAiProblem(outcome, code, message));

    /// <summary>The stored input of an allocation proposal (or simulation) of the caller's own run.</summary>
    private async Task<Proposal> ProposalAsync(AccessContext caller, Guid runId, string? baseId, CancellationToken ct)
    {
        var (run, error) = await VisibleAsync(caller, runId, ct);
        if (error is not null) return new Proposal(null, null, null, null, error);
        if (run!.UserId != caller.UserId) return Refused(AccessOutcome.Forbidden, "not_run_owner", "Only the person who asked can try scenarios on this answer.");
        var open = await ExcelAiAccess.OpenAsync(_db, caller, run.FactoryId, ct);
        if (open.Error is not null) return new Proposal(null, null, null, null, open.Error);
        if (!open.Permissions!.Contains(Permissions.ExcelAiSimulate)) return Refused(AccessOutcome.Forbidden, "permission_denied", "Your role can't run simulations.");
        var id = baseId?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length is < 2 or > 8 || id[0] != 't' || !id[1..].All(char.IsAsciiDigit))
            return Refused(AccessOutcome.Invalid, "base_required", "Name the proposal, e.g. t2.");
        var steps = await _db.ExcelAiRunSteps.AsNoTracking()
            .Where(s => s.RunId == runId && s.Type == "TOOL" && s.Status == "OK" && (s.ToolName == AgentTools.ProposeAllocation || s.ToolName == AgentTools.Simulate))
            .ToListAsync(ct);
        foreach (var s in steps)
        {
            if (JsonNode.Parse(s.InputRedactedJson)?["id"]?.GetValue<string>() != id) continue;
            if (s.OutputJson is null || JsonNode.Parse(s.OutputJson)?["state"]?["input"] is not JsonObject input) break;
            return new Proposal(run, id, s.ToolName, PlanInputJson.Read(input), null);
        }
        return Refused(AccessOutcome.NotFound, "base_not_found", "That allocation proposal is not part of this answer.");
    }

    private async Task<(ExcelAiRun? Run, ExcelAiProblem? Error)> VisibleAsync(AccessContext caller, Guid runId, CancellationToken ct)
    {
        var notFound = new ExcelAiProblem(AccessOutcome.NotFound, "run_not_found", "Run not found.");
        var run = await _db.ExcelAiRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null || !caller.CanAccessFactory(run.FactoryId)) return (null, notFound);
        var session = await _db.ExcelAiSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == run.SessionId, ct);
        if (session is null || session.Status != "ACTIVE") return (null, notFound);
        var settings = await ExcelAiAccess.LoadSettingsAsync(_db, run.FactoryId, ct);
        var perms = ExcelAiPolicy.Effective(caller, settings.DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return (null, notFound);
        if (run.UserId != caller.UserId && !perms.Contains(Permissions.ExcelAiViewAllSessions)) return (null, notFound);
        return (run, null);
    }

    private async Task<Guid?> AnswerIdAsync(Guid runId, CancellationToken ct) =>
        await _db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == runId && m.Role == "ASSISTANT").Select(m => (Guid?)m.Id).FirstOrDefaultAsync(ct);

    private async Task<(Guid? Id, JsonElement? Content)> AnswerAsync(Guid runId, CancellationToken ct)
    {
        var m = await _db.ExcelAiMessages.AsNoTracking().Where(x => x.RunId == runId && x.Role == "ASSISTANT").FirstOrDefaultAsync(ct);
        return m is null ? (null, null) : (m.Id, Element(m.ContentJson));
    }

    internal static ExcelAiRunDto Dto(AccessContext caller, ExcelAiRun r, Guid? answerId) => new(
        r.Id, r.SessionId, r.FactoryId, r.Status, r.StartedAt, r.EndedAt, r.StepCount, r.ModelProvider, r.ModelName, r.PromptVersion, r.ErrorCode,
        r.InputTokens, r.OutputTokens, r.UserId == caller.UserId, r.MessageId, answerId);

    internal static ExcelAiStepLabel LabelOf(ExcelAiRunStep s)
    {
        try
        {
            var node = JsonNode.Parse(s.InputRedactedJson);
            if (node?["label"] is JsonObject l)
                return new ExcelAiStepLabel(l["code"]?.GetValue<string>() ?? s.Type.ToLowerInvariant(),
                    (l["params"] as JsonObject)?.ToDictionary(kv => kv.Key, kv => kv.Value?.ToString() ?? "") ?? new Dictionary<string, string>());
        }
        catch (JsonException) { }
        return new ExcelAiStepLabel(s.ToolName ?? s.Type.ToLowerInvariant(), new Dictionary<string, string>());
    }

    private static string StripLabel(string input)
    {
        try
        {
            if (JsonNode.Parse(input) is JsonObject o) { o.Remove("label"); return o.ToJsonString(); }
        }
        catch (JsonException) { }
        return "{}";
    }

    private static string Preview(string output)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            return EvidenceCodec.Preview(doc.RootElement, TracePreviewRows).ToJsonString();
        }
        catch (JsonException) { return "{}"; }
    }

    private static JsonElement Element(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
