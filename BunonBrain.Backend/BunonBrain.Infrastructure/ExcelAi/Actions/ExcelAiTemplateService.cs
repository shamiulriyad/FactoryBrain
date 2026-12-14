using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.ExcelAi.Runtime;
using BunonBrain.Infrastructure.ExcelAi.Upload;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Actions;

/// <summary>
/// Saved analyses (section 11.5, decision 2026-12-14: templates now, scheduling later). A template keeps the question and
/// the calculations (tool calls) behind an answer. Running it replays those calls as its owner, with every date moved by
/// the days since the answer, through the same tools and permission checks — without the language model, so it costs
/// nothing and gives the same kind of answer every time. The result opens as a new analysis (export, simulate and apply
/// work on it as on any answer). Templates over uploaded files are refused: the files expire.
/// </summary>
public sealed partial class ExcelAiTemplateService : IExcelAiTemplateService
{
    public const string EntityTemplate = "excel_ai_template";
    public const int MaxName = 80;
    public const int MaxTemplates = 100;
    private const int MaxAnswerTables = 5;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> FileTools = new(StringComparer.Ordinal) { AgentTools.ListDatasets, AgentTools.DescribeDataset, AgentTools.QueryDataset };

    private readonly BunonBrainDbContext _db;
    private readonly IExcelAiCatalogService _catalog;
    private readonly IExcelAiFileStore _store;

    public ExcelAiTemplateService(BunonBrainDbContext db, IExcelAiCatalogService catalog, IExcelAiFileStore store) { _db = db; _catalog = catalog; _store = store; }

    private sealed record Step(string Id, string Tool, JsonObject Args);
    private sealed record Definition(string Question, List<Step> Steps, DateOnly BaseDate, Guid SourceRunId);

    public async Task<AccessResult<IReadOnlyList<ExcelAiTemplateDto>>> ListAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var open = await ExcelAiAccess.OpenAsync(_db, caller, factoryId, ct);
        if (open.Error is not null) return open.Error.As<IReadOnlyList<ExcelAiTemplateDto>>();
        var fid = open.Factory!.Id;
        var rows = await _db.ExcelAiTemplates.AsNoTracking().Where(t => t.FactoryId == fid && t.OwnerUserId == caller.UserId && t.IsActive)
            .OrderByDescending(t => t.CreatedAt).Take(MaxTemplates).ToListAsync(ct);
        return AccessResult<IReadOnlyList<ExcelAiTemplateDto>>.Ok(rows.Select(Dto).ToList());
    }

    public async Task<AccessResult<ExcelAiTemplateDto>> CreateAsync(AccessContext caller, ExcelAiTemplateWrite body, string? traceId, CancellationToken ct)
    {
        if (body?.RunId is not { } runId) return AccessResult<ExcelAiTemplateDto>.Invalid("run_required", "Name the answer to save (runId).");
        var name = body.Name?.Trim();
        if (string.IsNullOrEmpty(name)) return AccessResult<ExcelAiTemplateDto>.Invalid("name_required", "Give the template a name.");
        if (name.Length > MaxName) return AccessResult<ExcelAiTemplateDto>.Invalid("name_too_long", $"A name has at most {MaxName} characters.");
        var run = await _db.ExcelAiRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId && r.UserId == caller.UserId, ct);
        if (run is null || !caller.CanAccessFactory(run.FactoryId)) return AccessResult<ExcelAiTemplateDto>.NotFound("run_not_found", "Run not found.");
        var open = await ExcelAiAccess.OpenAsync(_db, caller, run.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiTemplateDto>();
        if (!open.Permissions!.Contains(Permissions.ExcelAiScheduleReport))
            return AccessResult<ExcelAiTemplateDto>.Forbidden(ExcelAiPolicy.IsReadOnlyViewer(caller.Roles) ? "viewer_read_only" : "permission_denied", "Your role can't save templates.");
        if (run.Status != "SUCCEEDED") return AccessResult<ExcelAiTemplateDto>.Conflict("run_not_finished", "Only a finished answer can be saved as a template.");
        if (await _db.ExcelAiTemplates.CountAsync(t => t.FactoryId == run.FactoryId && t.OwnerUserId == caller.UserId && t.IsActive, ct) >= MaxTemplates)
            return AccessResult<ExcelAiTemplateDto>.Conflict("template_limit", $"You have {MaxTemplates} templates; delete one first.");

        var steps = new List<Step>();
        foreach (var s in await _db.ExcelAiRunSteps.AsNoTracking().Where(s => s.RunId == runId && s.Type == "TOOL" && s.Status == "OK").OrderBy(s => s.Idx).ToListAsync(ct))
        {
            var input = JsonNode.Parse(s.InputRedactedJson) as JsonObject;
            if (input?["id"]?.GetValue<string>() is not { } id || input["args"] is not JsonObject args || s.ToolName is null) continue;
            if (FileTools.Contains(s.ToolName) || UsesFile(args))
                return AccessResult<ExcelAiTemplateDto>.Conflict("template_needs_files", "This answer reads uploaded files, which expire; templates work on factory data only.");
            steps.Add(new Step(id, s.ToolName, (JsonObject)args.DeepClone()));
        }
        if (steps.Count == 0) return AccessResult<ExcelAiTemplateDto>.Conflict("template_without_data", "This answer read no data, so there is nothing to run again.");
        var question = await _db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == runId && m.Role == "USER").Select(m => m.ContentJson).FirstOrDefaultAsync(ct);
        var clock = await FactoryClock.LoadAsync(_db, run.FactoryId, ct);
        var definition = new Definition(JsonNode.Parse(question ?? "{}")?["text"]?.GetValue<string>() ?? "", steps, clock.Today(run.StartedAt), runId);
        var t = new ExcelAiTemplate
        {
            FactoryId = run.FactoryId, OwnerUserId = caller.UserId, OwnerEmail = caller.Email, Name = name, DefinitionJson = JsonSerializer.Serialize(definition, Json),
            ScheduleJson = null, IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
        };
        _db.ExcelAiTemplates.Add(t);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.template_saved", EntityTemplate, t.Id.ToString(), null, "ACTIVE",
            $"{name}: {steps.Count} calculation(s) from run {runId}", traceId, run.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiTemplateDto>.Created(Dto(t));
    }

    public async Task<AccessResult<ExcelAiTemplateDto>> RenameAsync(AccessContext caller, Guid id, string? name, string? traceId, CancellationToken ct)
    {
        var clean = name?.Trim();
        if (string.IsNullOrEmpty(clean)) return AccessResult<ExcelAiTemplateDto>.Invalid("name_required", "Give the template a name.");
        if (clean.Length > MaxName) return AccessResult<ExcelAiTemplateDto>.Invalid("name_too_long", $"A name has at most {MaxName} characters.");
        var t = await OwnAsync(caller, id, ct);
        if (t is null) return AccessResult<ExcelAiTemplateDto>.NotFound("template_not_found", "Template not found.");
        var before = t.Name;
        t.Name = clean;
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.template_renamed", EntityTemplate, t.Id.ToString(), before, clean, "Renamed", traceId, t.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiTemplateDto>.Ok(Dto(t));
    }

    public async Task<AccessResult<ExcelAiTemplateDto>> DeleteAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        var t = await OwnAsync(caller, id, ct);
        if (t is null) return AccessResult<ExcelAiTemplateDto>.NotFound("template_not_found", "Template not found.");
        t.IsActive = false;
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.template_deleted", EntityTemplate, t.Id.ToString(), "ACTIVE", "DELETED", t.Name, traceId, t.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiTemplateDto>.Ok(Dto(t));
    }

    public async Task<AccessResult<ExcelAiTemplateRunDto>> RunAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        var t = await OwnAsync(caller, id, ct);
        if (t is null) return AccessResult<ExcelAiTemplateRunDto>.NotFound("template_not_found", "Template not found.");
        var open = await ExcelAiAccess.OpenAsync(_db, caller, t.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiTemplateRunDto>();
        if (!open.Permissions!.Contains(Permissions.ExcelAiRunAnalysis)) return AccessResult<ExcelAiTemplateRunDto>.Forbidden("permission_denied", "Your role can't run analyses.");
        var def = JsonSerializer.Deserialize<Definition>(t.DefinitionJson, Json)!;
        var clock = await FactoryClock.LoadAsync(_db, t.FactoryId, ct);
        var now = DateTimeOffset.UtcNow;
        var today = clock.Today(now);
        var shift = today.DayNumber - def.BaseDate.DayNumber;

        var session = new ExcelAiSession
        {
            FactoryId = t.FactoryId, UserId = caller.UserId, UserEmail = caller.Email, Title = Cut($"{t.Name} · {today:yyyy-MM-dd}", ExcelAiService.MaxTitle),
            Status = "ACTIVE", CreatedAt = now, LastActiveAt = now,
        };
        var question = new ExcelAiMessage
        {
            SessionId = session.Id, FactoryId = t.FactoryId, Role = "USER", CreatedAt = now,
            ContentJson = new JsonObject { ["text"] = $"Template “{t.Name}”: {def.Question}", ["datasetIds"] = new JsonArray(), ["templateId"] = t.Id.ToString() }.ToJsonString(),
        };
        var run = new ExcelAiRun
        {
            SessionId = session.Id, FactoryId = t.FactoryId, UserId = caller.UserId, MessageId = question.Id, ModelProvider = null, ModelName = null,
            PromptVersion = ExcelAiOptions.PromptVersion, Status = "RUNNING", StartedAt = now,
        };
        question.RunId = run.Id;
        _db.ExcelAiSessions.Add(session);
        _db.ExcelAiMessages.Add(question);
        _db.ExcelAiRuns.Add(run);
        await _db.SaveChangesAsync(ct);

        // The saved calculations, as the owner, on dates moved to today.
        var toolbox = new ExcelAiToolbox(_db, _catalog, _store, caller, session);
        var evidence = new List<ToolEvidence>();
        var idx = 0;
        var failed = 0;
        foreach (var step in def.Steps)
        {
            var sw = Stopwatch.StartNew();
            var outcome = await toolbox.RunAsync(new ToolCall(step.Tool, Shift((JsonObject)step.Args.DeepClone(), shift)), step.Id, ct);
            if (toolbox.UsedRuleset is { Id: { } rid } used) { run.RulesetId = rid; run.RulesetVersion = used.Version; }
            var status = outcome.Status switch { "ok" => "OK", "denied" => "DENIED", _ => "ERROR" };
            if (status != "OK") failed++;
            else
            {
                using var doc = JsonDocument.Parse(outcome.Stored.ToJsonString());
                evidence.Add(EvidenceCodec.Evidence(step.Id, step.Tool, doc.RootElement));
            }
            var input = new JsonObject { ["id"] = step.Id, ["args"] = outcome.RedactedArgs.DeepClone(), ["label"] = JsonSerializer.SerializeToNode(outcome.Label, Json) };
            _db.ExcelAiRunSteps.Add(new ExcelAiRunStep
            {
                RunId = run.Id, Idx = idx++, Type = "TOOL", ToolName = step.Tool, InputRedactedJson = input.ToJsonString(), OutputJson = outcome.Stored.ToJsonString(),
                DurationMs = (int)sw.ElapsedMilliseconds, Status = status, CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        // The answer, built by the server from the results (no model text, so nothing to verify beyond the data itself).
        var blocks = new List<AnswerBlock>
        {
            new SummaryBlock($"Template “{t.Name}” run again on {today:yyyy-MM-dd} without the AI model: the same calculations on current data" +
                (shift != 0 ? $", with every date moved {shift} day(s) from the saved answer of {def.BaseDate:yyyy-MM-dd}." : ".") +
                (failed > 0 ? $" {failed} calculation(s) could not run: see How I got this." : ""), "high", evidence.Any(e => e.QualityNotes.Count > 0) ? "warnings" : "ok"),
        };
        blocks.AddRange(evidence.Where(e => e.Table is not null).TakeLast(MaxAnswerTables).Select(e => (AnswerBlock)AnswerBuilder.Plain(e.Table!, e.Id)));
        var sources = AnswerBuilder.Sources(evidence);
        if (sources.Internal.Count + sources.External.Count > 0) blocks.Add(sources);
        if (AnswerActions.For(blocks, evidence, open.Permissions, caller.Permissions, ExcelAiPolicy.IsReadOnlyViewer(caller.Roles)) is { } actions) blocks.Add(actions);
        var content = new AnswerContent(run.Id, "en", blocks, false, null, null, run.PromptVersion,
            run.RulesetId is null ? null : $"{run.RulesetId}:{run.RulesetVersion}", sources.Internal.Select(s => s.AsOf).Where(a => a is not null).Max(), true);
        var contentJson = JsonSerializer.Serialize(content, Json);
        _db.ExcelAiRunSteps.Add(new ExcelAiRunStep
        {
            RunId = run.Id, Idx = idx++, Type = "ANSWER", InputRedactedJson = new JsonObject { ["template"] = t.Id.ToString(), ["label"] = JsonSerializer.SerializeToNode(new ExcelAiStepLabel("answering", new Dictionary<string, string>()), Json) }.ToJsonString(),
            OutputJson = new JsonObject { ["verified"] = true, ["blocks"] = JsonNode.Parse(JsonSerializer.Serialize<IReadOnlyList<AnswerBlock>>(blocks, Json)) }.ToJsonString(),
            Status = "OK", CreatedAt = DateTimeOffset.UtcNow,
        });
        _db.ExcelAiMessages.Add(new ExcelAiMessage { SessionId = session.Id, FactoryId = t.FactoryId, Role = "ASSISTANT", ContentJson = contentJson, RunId = run.Id, CreatedAt = DateTimeOffset.UtcNow });
        run.Status = "SUCCEEDED";
        run.EndedAt = DateTimeOffset.UtcNow;
        run.StepCount = idx;
        t.LastRunAt = now;
        _db.ExcelAiTemplates.Update(t);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.template_run", EntityTemplate, t.Id.ToString(), null, null,
            $"{t.Name}: {def.Steps.Count} calculation(s), {failed} failed, dates moved {shift} day(s) → run {run.Id}", traceId, t.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiTemplateRunDto>.Ok(new ExcelAiTemplateRunDto(session.Id, run.Id, shift, def.Steps.Count, failed));
    }

    private Task<ExcelAiTemplate?> OwnAsync(AccessContext caller, Guid id, CancellationToken ct) =>
        _db.ExcelAiTemplates.FirstOrDefaultAsync(t => t.Id == id && t.OwnerUserId == caller.UserId && t.IsActive, ct)!;

    private static ExcelAiTemplateDto Dto(ExcelAiTemplate t)
    {
        var def = JsonSerializer.Deserialize<Definition>(t.DefinitionJson, Json)!;
        return new ExcelAiTemplateDto(t.Id, t.FactoryId, t.Name, def.Question, def.Steps.Select(s => s.Tool).ToList(), def.BaseDate, t.CreatedAt, t.LastRunAt);
    }

    /// <summary>Every yyyy-MM-dd value in the arguments moved by <paramref name="days"/>.</summary>
    internal static JsonObject Shift(JsonObject args, int days)
    {
        if (days == 0) return args;
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o:
                    foreach (var key in o.Select(kv => kv.Key).ToList())
                    {
                        if (o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.String && IsoDate().IsMatch(v.GetValue<string>())
                            && DateOnly.TryParseExact(v.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                            o[key] = d.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        else Walk(o[key]);
                    }
                    break;
                case JsonArray a:
                    for (var i = 0; i < a.Count; i++)
                    {
                        if (a[i] is JsonValue v && v.GetValueKind() == JsonValueKind.String && IsoDate().IsMatch(v.GetValue<string>())
                            && DateOnly.TryParseExact(v.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                            a[i] = d.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        else Walk(a[i]);
                    }
                    break;
            }
        }
        Walk(args);
        return args;
    }

    private static bool UsesFile(JsonObject args) => args.ToJsonString().Contains("\"dataset\"", StringComparison.Ordinal);

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex IsoDate();
}
