using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.ExcelAi.Upload;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Runtime;

/// <summary>
/// The agent loop of one run (build prompt section 8). Each reply of the model is a step: it either
/// calls tools (run as the person, read-only) or answers. An answer goes through the validation step
/// (<see cref="AnswerBuilder"/>: tables and charts filled from tool results, every number traced, totals
/// reconciled); a rejected answer gets one retry with the reasons, then the person gets the data the run
/// read and a plain "could not verify" notice. Budgets: replies (<c>MaxSteps</c>), tool calls
/// (<c>MaxToolCalls</c>), the factory's daily token budget and <see cref="RunTimeLimit"/>. Every step is
/// stored as it happens (the trace behind "How I got this" and the replay).
/// </summary>
public sealed class ExcelAiAgentRuntime
{
    public static readonly TimeSpan RunTimeLimit = TimeSpan.FromMinutes(3);
    public const int MaxReplyTokens = 4000;
    public const int HistoryMessages = 8;
    public const int MaxHistoryChars = 1000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly BunonBrainDbContext _db;
    private readonly IExcelAiCatalogService _catalog;
    private readonly IExcelAiFileStore _store;
    private readonly IExcelAiModel _model;
    private readonly ExcelAiRunRegistry _registry;
    private readonly ILogger<ExcelAiAgentRuntime> _log;

    private readonly ExcelAiModelBreaker _breaker;

    public ExcelAiAgentRuntime(BunonBrainDbContext db, IExcelAiCatalogService catalog, IExcelAiFileStore store, IExcelAiModel model,
        ExcelAiRunRegistry registry, ILogger<ExcelAiAgentRuntime> log, ExcelAiModelBreaker breaker)
    {
        _db = db; _catalog = catalog; _store = store; _model = model; _registry = registry; _log = log; _breaker = breaker;
    }

    /// <summary>Why a run stopped before a verified answer: an i18n notice code (<c>excelAi.notice.&lt;code&gt;</c>).</summary>
    private sealed class RunStop : Exception
    {
        public string Code { get; }
        public IReadOnlyDictionary<string, string>? Params { get; }
        public RunStop(string code, IReadOnlyDictionary<string, string>? p = null) : base(code) { Code = code; Params = p; }
    }

    private sealed class State
    {
        public required ExcelAiRun Run;
        public int NextIdx;
        public readonly List<AgentProtocol.Step> Steps = new();
        public readonly Dictionary<string, ToolEvidence> Evidence = new(StringComparer.Ordinal);
        public readonly NumberLedger Ledger = new();
        public int ToolCalls;
    }

    public async Task ExecuteAsync(Guid runId, AccessContext caller, CancellationToken stop)
    {
        var run = await _db.ExcelAiRuns.FirstOrDefaultAsync(r => r.Id == runId, stop);
        if (run is null || run.Status != "QUEUED") return;

        var userCancel = _registry.Register(runId);
        using var timeLimit = new CancellationTokenSource(RunTimeLimit);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, userCancel, timeLimit.Token);
        var ct = linked.Token;
        var state = new State { Run = run };
        try
        {
            run.Status = "RUNNING";
            run.StartedAt = DateTimeOffset.UtcNow;
            try { await _db.SaveChangesAsync(stop); }
            catch (DbUpdateConcurrencyException) { return; } // cancelled before it started
            _registry.Pulse(runId);

            try
            {
                await LoopAsync(state, caller, ct);
            }
            catch (OperationCanceledException)
            {
                if (userCancel.IsCancellationRequested || await StatusAsync(runId) == "CANCELLED") await FinishCancelledAsync(state);
                else if (timeLimit.IsCancellationRequested && !stop.IsCancellationRequested)
                    await FinishStoppedAsync(state, new RunStop("time_limit", P(("seconds", ((int)RunTimeLimit.TotalSeconds).ToString()))));
                else await FinishStoppedAsync(state, new RunStop("interrupted"));
            }
            catch (RunStop s)
            {
                await FinishStoppedAsync(state, s);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Excel AI run {RunId} failed.", runId);
                await FinishStoppedAsync(state, new RunStop("internal_error"));
            }
        }
        finally
        {
            _registry.Done(runId);
        }
    }

    private async Task LoopAsync(State s, AccessContext caller, CancellationToken ct)
    {
        var run = s.Run;
        var session = await _db.ExcelAiSessions.AsNoTracking().FirstAsync(x => x.Id == run.SessionId, ct);
        var factory = await _db.Factories.AsNoTracking().FirstAsync(f => f.Id == run.FactoryId, ct);
        var settings = await ExcelAiAccess.LoadSettingsAsync(_db, run.FactoryId, ct);
        var perms = ExcelAiPolicy.Effective(caller, settings.DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiRunAnalysis)) throw new RunStop("permission_revoked");
        var clock = await FactoryClock.LoadAsync(_db, run.FactoryId, ct);
        var today = clock.Today(DateTimeOffset.UtcNow);

        var message = run.MessageId is { } mid ? await _db.ExcelAiMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mid, ct) : null;
        var request = message is null ? "" : TextOf(message);
        var earlier = message is null ? new List<ExcelAiMessage>() : await _db.ExcelAiMessages.AsNoTracking()
            .Where(m => m.SessionId == session.Id && m.CreatedAt < message.CreatedAt).OrderByDescending(m => m.CreatedAt).Take(HistoryMessages).ToListAsync(ct);
        var turns = earlier.OrderBy(m => m.CreatedAt).Select(m => new AgentProtocol.Turn(m.Role == "USER" ? "user" : "assistant", Clip(TextOf(m), MaxHistoryChars)))
            .Where(t => t.Text.Length > 0).ToList();

        // What a number in the answer may come from, besides tool results: the person's words and today's date.
        s.Ledger.AddText(request);
        foreach (var t in turns.Where(t => t.Role == "user")) s.Ledger.AddText(t.Text);
        s.Ledger.AddDate(today);

        var context = new AgentProtocol.Context(factory.Name, clock.ZoneId, today, caller.Roles, caller.IsLineScoped ? caller.LineIds.OrderBy(x => x, StringComparer.Ordinal).ToList() : null,
            perms.Contains(Permissions.ExcelAiQueryInternal));
        var system = ExcelAiPrompt.Render(factory.Name, caller.PrimaryRole, today, clock.ZoneId);
        var toolbox = new ExcelAiToolbox(_db, _catalog, _store, caller, session);
        var limits = settings.Limits;

        IReadOnlyList<BlockError>? feedback = null;
        var repaired = false;
        var retried = false;
        for (var reply = 1; reply <= limits.MaxSteps; reply++)
        {
            await ThrowIfCancelledAsync(run.Id, ct);
            await CheckBudgetAsync(run.FactoryId, clock, limits.DailyTokenBudget, ct);

            var files = new JsonArray();
            foreach (var d in await _db.ExcelAiDatasets.AsNoTracking()
                         .Where(d => d.SessionId == session.Id && d.Origin == ExcelAiUploadService.External && d.DeletedAt == null && (d.Status == "READY" || d.Status == "MAPPING_NEEDED"))
                         .OrderBy(d => d.CreatedAt).ToListAsync(ct))
                files.Add(ExcelAiToolbox.DatasetSummary(d));
            var envelope = AgentProtocol.Envelope(context, turns, request, files, s.Steps, limits.MaxSteps - reply + 1, limits.MaxToolCalls - s.ToolCalls, feedback);

            var sw = Stopwatch.StartNew();
            ExcelAiModelReply answer;
            // The model keeps failing: stop now instead of waiting on it (circuit breaker, section 18).
            if (!_breaker.Allow())
            {
                await AddStepAsync(s, "ERROR", null, new JsonObject { ["reply"] = reply }, new JsonObject { ["error"] = "circuit_open" }, "ERROR", sw, Label("error"));
                throw new RunStop("model_unavailable", P(("reason", "circuit_open")));
            }
            try
            {
                answer = await _model.CompleteAsync(system, envelope, MaxReplyTokens, run.FactoryId, run.Id, run.UserId, ct);
                _breaker.Success();
            }
            catch (DocumentExtractionException ex) when (ex.Code == DocumentExtractionException.InvalidOutput && !repaired)
            {
                repaired = true;
                await AddStepAsync(s, "ERROR", null, new JsonObject { ["reply"] = reply }, new JsonObject { ["error"] = "invalid_output" }, "ERROR", sw, Label("error"));
                feedback = new[] { new BlockError("invalid_reply", "Your last reply was not one JSON object. Reply with exactly one JSON object as described.") };
                continue;
            }
            catch (DocumentExtractionException ex)
            {
                if (ex.Code != DocumentExtractionException.NotConfigured && _breaker.Failure())
                    _log.LogWarning("Excel AI model calls failed {Count} times in a row ({Code}); new questions are refused for {Seconds} s.",
                        ExcelAiModelBreaker.FailureThreshold, ex.Code, (int)ExcelAiModelBreaker.OpenFor.TotalSeconds);
                await AddStepAsync(s, "ERROR", null, new JsonObject { ["reply"] = reply }, new JsonObject { ["error"] = ex.Code }, "ERROR", sw, Label("error"));
                throw new RunStop(ex.Code == DocumentExtractionException.NotConfigured ? "model_not_configured" : "model_unavailable", P(("reason", ex.Code)));
            }
            run.ModelProvider = Clip(answer.Provider, 40);
            run.ModelName = Clip(answer.Model, 120);

            var parsed = AgentProtocol.Parse(answer.Json);
            await AddStepAsync(s, "PLAN", null, new JsonObject { ["reply"] = reply }, answer.Json, parsed.Error is null ? "OK" : "ERROR", sw,
                Label(parsed.ToolCalls is not null ? "planning" : parsed.Answer is not null ? "writing" : "error"));
            if (parsed.Error is not null)
            {
                if (repaired) throw new RunStop("invalid_reply");
                repaired = true;
                feedback = new[] { new BlockError("invalid_reply", parsed.Error) };
                continue;
            }

            if (parsed.ToolCalls is { } calls)
            {
                feedback = null;
                foreach (var call in calls)
                {
                    if (s.ToolCalls >= limits.MaxToolCalls) throw new RunStop("tool_limit", P(("max", limits.MaxToolCalls.ToString())));
                    await ThrowIfCancelledAsync(run.Id, ct);
                    s.ToolCalls++;
                    var id = $"t{s.ToolCalls}";
                    var tsw = Stopwatch.StartNew();
                    var outcome = await toolbox.RunAsync(call, id, ct);
                    if (toolbox.UsedRuleset is { Id: { } rulesetId } used) { run.RulesetId = rulesetId; run.RulesetVersion = used.Version; }
                    var stored = outcome.Stored.ToJsonString();
                    using var doc = JsonDocument.Parse(stored);
                    JsonNode? view = null;
                    if (outcome.Status == "ok")
                    {
                        // The run reads its own results back from the stored form: the same path a replay takes.
                        s.Evidence[id] = EvidenceCodec.Evidence(id, call.Tool, doc.RootElement);
                        s.Ledger.AddJson(doc.RootElement);
                        view = EvidenceCodec.ModelView(doc.RootElement);
                    }
                    s.Ledger.AddJson(JsonDocument.Parse(outcome.RedactedArgs.ToJsonString()).RootElement);
                    s.Steps.Add(new AgentProtocol.Step(id, call.Tool, outcome.RedactedArgs, outcome.Status, view, outcome.Error));
                    await AddStepAsync(s, "TOOL", call.Tool, new JsonObject { ["id"] = id, ["args"] = outcome.RedactedArgs.DeepClone() }, outcome.Stored,
                        outcome.Status switch { "ok" => "OK", "denied" => "DENIED", _ => "ERROR" }, tsw, outcome.Label);
                }
                continue;
            }

            // The validation step.
            var vsw = Stopwatch.StartNew();
            var built = AnswerBuilder.Build(parsed.Answer!, s.Evidence, s.Ledger);
            var errors = built.Errors.Concat(AnswerBuilder.Reconcile(s.Evidence.Values)).ToList();
            await AddStepAsync(s, "VALIDATE", null, new JsonObject { ["reply"] = reply },
                new JsonObject { ["ok"] = errors.Count == 0, ["errors"] = JsonSerializer.SerializeToNode(errors, Json) }, errors.Count == 0 ? "OK" : "ERROR", vsw, Label("checking"));
            if (errors.Count > 0 && !retried)
            {
                retried = true;
                feedback = errors;
                continue;
            }

            if (errors.Count == 0)
            {
                var blocks = built.Blocks.ToList();
                var sources = AnswerBuilder.Sources(s.Evidence.Values);
                if (sources.Internal.Count + sources.External.Count > 0) blocks.Add(sources);
                await FinishAsync(s, "SUCCEEDED", null, built.Language, WithActions(blocks, s, caller, perms), verified: true, parsed.Answer!);
            }
            else
            {
                await FinishAsync(s, "SUCCEEDED", null, built.Language,
                    WithActions(AnswerBuilder.Fallback("could_not_verify", null, s.Evidence.Values.ToList()), s, caller, perms), verified: false, parsed.Answer!);
            }
            return;
        }
        throw new RunStop("step_limit", P(("max", limits.MaxSteps.ToString())));
    }

    // ── Finishing ───────────────────────────────────────────────────────────

    /// <summary>The answer's blocks with the actions the person may take on it (section 10).</summary>
    private static IReadOnlyList<AnswerBlock> WithActions(IReadOnlyList<AnswerBlock> blocks, State s, AccessContext caller, IReadOnlySet<string> perms) =>
        AnswerActions.For(blocks, s.Evidence.Values, perms, caller.Permissions, ExcelAiPolicy.IsReadOnlyViewer(caller.Roles)) is { } actions
            ? blocks.Append(actions).ToList()
            : blocks;

    private async Task FinishAsync(State s, string status, string? errorCode, string language, IReadOnlyList<AnswerBlock> blocks, bool verified, JsonObject? modelAnswer)
    {
        var run = s.Run;
        var clarify = blocks.Any(b => b is ClarificationBlock);
        var content = new AnswerContent(run.Id, language, blocks, true, run.ModelProvider, run.ModelName, run.PromptVersion,
            run.RulesetId is null ? null : $"{run.RulesetId}:{run.RulesetVersion}",
            blocks.OfType<SourcesBlock>().SelectMany(b => b.Internal).Select(i => i.AsOf).Where(a => a is not null).Max(), verified);
        var contentJson = JsonSerializer.Serialize(content, Json);

        var output = new JsonObject { ["verified"] = verified, ["blocks"] = JsonNode.Parse(JsonSerializer.Serialize(blocks, Json)) };
        if (modelAnswer is not null) output["model"] = modelAnswer.DeepClone();
        await AddStepAsync(s, clarify ? "CLARIFY" : "ANSWER", null, new JsonObject { ["status"] = status }, output, verified ? "OK" : "ERROR", Stopwatch.StartNew(),
            Label(clarify ? "clarifying" : "answering"));

        var now = DateTimeOffset.UtcNow;
        var msg = new ExcelAiMessage { SessionId = run.SessionId, FactoryId = run.FactoryId, Role = "ASSISTANT", ContentJson = contentJson, RunId = run.Id, CreatedAt = now };
        _db.ExcelAiMessages.Add(msg);
        run.Status = status;
        run.ErrorCode = errorCode;
        run.EndedAt = now;
        run.StepCount = s.NextIdx;
        await SetTokensAsync(run);
        try { await _db.SaveChangesAsync(CancellationToken.None); }
        catch (DbUpdateConcurrencyException)
        {
            // Cancelled while finishing: the person's Stop wins, the answer is not shown.
            _db.Entry(msg).State = EntityState.Detached;
        }
        // One structured line per run for monitoring (section 18): outcome, latency, steps, tools, tokens. No content.
        _log.LogInformation("Excel AI run {RunId} {Status} {ErrorCode} in {DurationMs} ms: {Steps} steps, {ToolCalls} tool calls, {InputTokens} input / {OutputTokens} output tokens, verified {Verified}.",
            run.Id, status, errorCode ?? "-", (long)(now - run.StartedAt).TotalMilliseconds, run.StepCount, s.ToolCalls, run.InputTokens ?? 0, run.OutputTokens ?? 0, verified);
        _registry.Pulse(run.Id);
    }

    private Task FinishStoppedAsync(State s, RunStop stop) =>
        FinishAsync(s, "FAILED", stop.Code, "en", AnswerBuilder.Fallback(stop.Code, stop.Params, s.Evidence.Values.ToList()), verified: false, null);

    private async Task FinishCancelledAsync(State s)
    {
        var run = s.Run;
        try { await _db.Entry(run).ReloadAsync(CancellationToken.None); } catch (Exception ex) { _log.LogWarning(ex, "Could not reload cancelled run {RunId}.", run.Id); }
        if (run.Status is "QUEUED" or "RUNNING") { run.Status = "CANCELLED"; run.ErrorCode = "cancelled"; run.EndedAt = DateTimeOffset.UtcNow; }
        run.StepCount = s.NextIdx;
        await SetTokensAsync(run);
        try { await _db.SaveChangesAsync(CancellationToken.None); } catch (DbUpdateConcurrencyException) { }
        _registry.Pulse(run.Id);
    }

    private async Task SetTokensAsync(ExcelAiRun run)
    {
        var id = run.Id.ToString();
        var usage = await _db.AiApiUsage.AsNoTracking().Where(u => u.EntityType == DocumentAiExcelModel.EntityRun && u.EntityId == id)
            .GroupBy(_ => 1).Select(g => new { In = g.Sum(u => u.InputTokens), Out = g.Sum(u => u.OutputTokens) }).FirstOrDefaultAsync(CancellationToken.None);
        run.InputTokens = usage?.In;
        run.OutputTokens = usage?.Out;
    }

    // ── Steps, budgets, cancellation ────────────────────────────────────────

    private async Task AddStepAsync(State s, string type, string? tool, JsonObject input, JsonNode? output, string status, Stopwatch sw, ExcelAiStepLabel label)
    {
        input["label"] = JsonSerializer.SerializeToNode(label, Json);
        _db.ExcelAiRunSteps.Add(new ExcelAiRunStep
        {
            RunId = s.Run.Id, Idx = s.NextIdx++, Type = type, ToolName = tool, InputRedactedJson = input.ToJsonString(),
            OutputJson = output?.ToJsonString(), DurationMs = (int)Math.Min(int.MaxValue, sw.ElapsedMilliseconds), Status = status, CreatedAt = DateTimeOffset.UtcNow,
        });
        // Only the step is inserted here; the run row is written at the end (a Stop in between must not be overwritten).
        // Marking the run Unchanged rejects its pending changes (EF puts the stored values back), so they are kept aside
        // and restored after the save, still pending.
        var runEntry = _db.Entry(s.Run);
        var pending = runEntry.State == EntityState.Modified ? runEntry.CurrentValues.Clone() : null;
        if (pending is not null) runEntry.State = EntityState.Unchanged;
        await _db.SaveChangesAsync(CancellationToken.None);
        if (pending is not null) runEntry.CurrentValues.SetValues(pending);
        _registry.Pulse(s.Run.Id);
    }

    private async Task ThrowIfCancelledAsync(Guid runId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (await StatusAsync(runId) == "CANCELLED") throw new OperationCanceledException("Cancelled by the person.");
    }

    private async Task<string?> StatusAsync(Guid runId) =>
        await _db.ExcelAiRuns.AsNoTracking().Where(r => r.Id == runId).Select(r => r.Status).FirstOrDefaultAsync(CancellationToken.None);

    /// <summary>The factory's tokens for Excel AI today (factory time) must stay under its daily budget (section 18).</summary>
    private async Task CheckBudgetAsync(Guid factoryId, FactoryClock clock, int budget, CancellationToken ct)
    {
        var used = await TokensTodayAsync(_db, factoryId, clock, DateTimeOffset.UtcNow, ct);
        if (used >= budget) throw new RunStop("token_budget", P(("budget", budget.ToString())));
    }

    internal static async Task<long> TokensTodayAsync(BunonBrainDbContext db, Guid factoryId, FactoryClock clock, DateTimeOffset now, CancellationToken ct)
    {
        var today = clock.Today(now);
        var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(today.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), clock.Zone), TimeSpan.Zero);
        return await db.AiApiUsage.AsNoTracking()
            .Where(u => u.Purpose == DocumentAiExcelModel.Purpose && u.FactoryId == factoryId && u.OccurredAt >= start)
            .SumAsync(u => (long)((u.InputTokens ?? 0) + (u.OutputTokens ?? 0)), ct);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>The words of a stored message: the person's text, or the assistant's summary and question.</summary>
    internal static string TextOf(ExcelAiMessage m)
    {
        try
        {
            using var doc = JsonDocument.Parse(m.ContentJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String) return text.GetString() ?? "";
            if (!root.TryGetProperty("blocks", out var blocks) || blocks.ValueKind != JsonValueKind.Array) return "";
            var parts = new List<string>();
            foreach (var b in blocks.EnumerateArray())
            {
                var type = b.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (type == BlockTypes.Summary && b.TryGetProperty("text", out var st)) parts.Add(st.GetString() ?? "");
                if (type == BlockTypes.Clarification && b.TryGetProperty("question", out var q)) parts.Add(q.GetString() ?? "");
            }
            return string.Join(" ", parts);
        }
        catch (JsonException) { return ""; }
    }

    private static ExcelAiStepLabel Label(string code) => new(code, new Dictionary<string, string>());

    private static IReadOnlyDictionary<string, string> P(params (string Key, string Value)[] p) => p.ToDictionary(x => x.Key, x => x.Value);

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
