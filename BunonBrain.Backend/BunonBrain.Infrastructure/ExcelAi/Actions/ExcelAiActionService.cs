using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Approvals;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.Dtos.Planning;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Application.ExcelAi.Skills;
using BunonBrain.Application.Planning;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.ExcelAi.Runtime;
using BunonBrain.Application.Production;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using BunonBrain.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Actions;

/// <summary>
/// Excel AI actions (phase E7, sections 11.1–11.2).
/// <para><b>Export</b>: the answer's tables, assumptions and rules, sources and run info as .xlsx (see <see cref="ExcelAiWorkbook"/>);
/// audited.</para>
/// <para><b>Apply to plan</b> (D-3): a preview (dry run) lists exactly the allocations an allocation proposal of the caller's own
/// answer would create for a production order, with conflicts. Sending it stores the proposal (<c>excel_ai_actions</c>,
/// PENDING_APPROVAL) and raises an item in the Approvals queue; nothing reaches <c>production_allocations</c>. When another
/// person who may create allocations approves it, the allocations are created <i>as that person</i> through the Planning
/// module (every check: scope, active line, order quantity, overlap). The proposer can't approve it. Sending needs an
/// idempotency key: repeating the request returns the same proposal. Preview, proposal and decision are audited.</para>
/// </summary>
public sealed class ExcelAiActionService : IExcelAiActionService, IExcelAiProposalDecider
{
    public const string ActionExport = "EXPORT";
    public const string ActionApply = "APPLY_DRAFT";
    public const string TargetAllocations = "planning.allocations";
    public const string AgentId = "excel-ai";
    public const string AgentLabel = "Excel AI Assistant";
    public const int MaxKey = 100;
    public const int MaxOrders = 200;

    private const string Pending = "PENDING_APPROVAL", Approved = "APPROVED", Rejected = "REJECTED";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly BunonBrainDbContext _db;
    private readonly IAllocationService _allocations;

    public ExcelAiActionService(BunonBrainDbContext db, IAllocationService allocations) { _db = db; _allocations = allocations; }

    // ── Export (11.1) ───────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiExportFile>> ExportAsync(AccessContext caller, ExcelAiExportRequest body, string? traceId, CancellationToken ct)
    {
        if (body?.RunId is not { } runId) return AccessResult<ExcelAiExportFile>.Invalid("run_required", "Name the answer to export (runId).");
        var (run, session, error) = await VisibleRunAsync(caller, runId, ct);
        if (error is not null) return error.As<ExcelAiExportFile>();
        var open = await ExcelAiAccess.OpenAsync(_db, caller, run!.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiExportFile>();
        if (!open.Permissions!.Contains(Permissions.ExcelAiExport)) return AccessResult<ExcelAiExportFile>.Forbidden("permission_denied", "Your role can't export.");
        var answer = await _db.ExcelAiMessages.AsNoTracking().FirstOrDefaultAsync(m => m.RunId == runId && m.Role == "ASSISTANT", ct);
        if (answer is null) return AccessResult<ExcelAiExportFile>.Conflict("no_answer", "This question has no answer to export yet.");
        var question = await QuestionAsync(runId, ct);
        var steps = await _db.ExcelAiRunSteps.AsNoTracking().Where(s => s.RunId == runId && s.Type == "TOOL" && s.Status == "OK").OrderBy(s => s.Idx).ToListAsync(ct);
        var ruleset = await ExcelAiRulesets.OfRunAsync(_db, run.FactoryId, run.RulesetId, ct);
        var factory = await _db.Factories.AsNoTracking().FirstAsync(f => f.Id == run.FactoryId, ct);
        var clock = await FactoryClock.LoadAsync(_db, run.FactoryId, ct);
        var now = DateTimeOffset.UtcNow;

        var content = JsonNode.Parse(answer.ContentJson) as JsonObject ?? new JsonObject();
        var tables = new List<ExportTable>();
        var assumptions = new List<string>();
        var sources = new List<ExportSource>();
        foreach (var b in content["blocks"] as JsonArray ?? new JsonArray())
        {
            switch (Str(b?["type"]))
            {
                case BlockTypes.Table:
                    tables.Add(Table(b!.AsObject()));
                    break;
                case BlockTypes.Decision:
                    assumptions.AddRange(Strings(b!["assumptions"]));
                    break;
                case BlockTypes.Sources:
                    foreach (var s in b!["internal"] as JsonArray ?? new JsonArray())
                        sources.Add(new ExportSource("Factory data", Str(s?["title"]) ?? "",
                            $"{Str(s?["from"])} – {Str(s?["to"])}; scope: {Str(s?["scope"])}; data as of {Str(s?["asOf"]) ?? "no data"}{(Str(s?["dataSource"]) == "SIMULATED" ? "; simulated data" : "")}"));
                    foreach (var s in b!["external"] as JsonArray ?? new JsonArray())
                        sources.Add(new ExportSource("Uploaded file", Str(s?["file"]) ?? "", $"sheet {Str(s?["sheet"])}"));
                    break;
            }
        }
        // What the calculations assumed, in their own words.
        foreach (var s in steps)
        {
            if (s.OutputJson is null || JsonNode.Parse(s.OutputJson)?["extra"] is not JsonObject extra) continue;
            if (Str(extra["formula"]) is { } f) assumptions.Add($"Formula: {f}");
            if (Str(extra["method"]) is { } m) assumptions.Add($"Method: {m}");
            assumptions.AddRange(Strings(extra["assumptions"]));
            assumptions.AddRange(Strings(extra["warnings"]).Select(w => $"Warning: {w}"));
        }
        if (assumptions.Count == 0) assumptions.Add("No assumptions were recorded for this answer.");

        var rules = new List<(string, string)>
        {
            ("Rules", ruleset.Label),
            ("Highest planned line utilisation", $"{ruleset.MaxUtilizationPct}%"),
            ("Efficiency during overtime", ruleset.OvertimeEfficiencyPct is { } oe ? $"{oe}%" : "each line's own efficiency"),
            ("Capacity lost to a style changeover", $"{ruleset.ChangeoverLossPct}%"),
            ("Minimum batch per line", $"{ruleset.MinBatch} pieces"),
            ("At-risk margin", $"{ruleset.AtRiskMarginPct}%"),
            ("DHU threshold", $"{ruleset.DhuThresholdPct}%"),
            ("Reconciliation tolerance", $"{ruleset.ReconcileTolerancePct}%"),
        };
        var verified = content["verified"] is JsonValue v && v.TryGetValue<bool>(out var ok) && ok;
        var info = new List<(string, string)>
        {
            ("Analysis", session!.Title),
            ("Question", question ?? ""),
            ("Factory", $"{factory.Name} ({factory.Code})"),
            ("Run", run.Id.ToString()),
            ("Asked by", session.UserEmail),
            ("Asked at (UTC)", run.StartedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Exported by", caller.Email),
            ("Exported at (UTC)", now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Model", run.ModelName is null ? "none" : $"{run.ModelProvider} {run.ModelName}".Trim()),
            ("Agent rules (prompt)", run.PromptVersion),
            ("Analysis rules", ruleset.Version is { } rv ? $"{ruleset.Label} (id {ruleset.Id}, version {rv})" : ruleset.Label),
            ("Numbers checked", verified ? "yes: every figure in the text was found in the data" : "no: the text was not shown, only the data"),
            ("AI-generated", "The wording is AI-generated; every figure comes from the server's calculations."),
        };
        var bytes = ExcelAiWorkbook.Build(new ExportModel(tables, assumptions.Distinct().ToList(), rules, sources, info));
        var fileName = $"{Slug(session.Title)}_{Slug(factory.Code)}_{clock.Today(now):yyyy-MM-dd}.xlsx";

        _db.ExcelAiActions.Add(new ExcelAiAction
        {
            RunId = run.Id, FactoryId = run.FactoryId, Type = ActionExport, Status = "DONE", CreatedByUserId = caller.UserId, CreatedByEmail = caller.Email, CreatedAt = now,
            PayloadJson = new JsonObject { ["fileName"] = fileName, ["tables"] = tables.Count, ["rows"] = tables.Sum(t => t.Rows.Count), ["bytes"] = bytes.Length }.ToJsonString(),
        });
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.exported", ExcelAiRunService.EntityRun, run.Id.ToString(), null, null,
            $"{fileName}: {tables.Count} table(s), {tables.Sum(t => t.Rows.Count)} row(s)", traceId, run.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiExportFile>.Ok(new ExcelAiExportFile(fileName, bytes));
    }

    private static ExportTable Table(JsonObject b)
    {
        var columns = (b["columns"] as JsonArray ?? new JsonArray()).Select(c => new ExportColumn(Str(c?["key"]) ?? "", Str(c?["label"]) ?? Str(c?["key"]) ?? "",
            Str(c?["type"]) ?? "string", Str(c?["unit"]))).ToList();
        var rows = (b["rows"] as JsonArray ?? new JsonArray()).Select(r => (r as JsonArray ?? new JsonArray()).Select(Cell).ToArray()).ToList();
        var totals = b["totals"] is JsonArray ta ? ta.Select(Cell).ToArray() : null;
        var truncated = b["truncated"] is JsonValue tv && tv.TryGetValue<bool>(out var t) && t;
        var hidden = b["hiddenGroups"] is JsonValue hv && hv.TryGetValue<int>(out var h) ? h : 0;
        var total = b["totalRows"] is JsonValue rv && rv.TryGetValue<int>(out var n) ? n : rows.Count;
        return new ExportTable(Str(b["title"]) ?? "Result", columns, rows, totals, !truncated && hidden == 0 && total == rows.Count, Strings(b["notes"]).ToList(), Str(b["sourceLabel"]) ?? "");
    }

    private static object? Cell(JsonNode? n) => n switch
    {
        null => null,
        JsonValue v when v.TryGetValue<decimal>(out var d) && v.GetValueKind() == JsonValueKind.Number => d,
        JsonValue v when v.GetValueKind() is JsonValueKind.True or JsonValueKind.False => v.GetValue<bool>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => n.ToJsonString(),
    };

    /// <summary>A file-name part: letters (any script) and digits kept, the rest as "_".</summary>
    internal static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.Trim())
        {
            if (char.IsLetterOrDigit(ch) || char.GetUnicodeCategory(ch) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
            if (sb.Length >= 60) break;
        }
        var slug = sb.ToString().Trim('_');
        return slug.Length == 0 ? "analysis" : slug;
    }

    // ── Apply to plan (11.2, D-3) ───────────────────────────────────────────

    private sealed record Payload(
        Guid RunId, Guid SessionId, string Base, string Question, Guid OrderId, string OrderNumber, List<ExcelAiApplyItemDto> Items, int Proposed,
        List<string> Assumptions, List<string> Sources, string Ruleset, string? Note, List<Guid> AllocationIds);

    private sealed record Plan(ExcelAiRun Run, ExcelAiSession Session, string Base, PlanInput Input, SkillRuleset Ruleset, List<ExcelAiApplyItemDto> Items,
        List<string> Assumptions, List<string> Sources, string Question);

    public async Task<AccessResult<ExcelAiApplyPreviewDto>> ApplyAsync(AccessContext caller, ExcelAiApplyRequest body, bool dryRun, string? idempotencyKey, string? traceId, CancellationToken ct)
    {
        AccessResult<ExcelAiApplyPreviewDto> Fail(ExcelAiProblem p) => p.As<ExcelAiApplyPreviewDto>();
        if (body?.RunId is not { } runId) return AccessResult<ExcelAiApplyPreviewDto>.Invalid("run_required", "Name the answer (runId).");
        if (body.OrderId is not { } orderId) return AccessResult<ExcelAiApplyPreviewDto>.Invalid("order_required", "Choose the production order the pieces are for.");
        if (body.Note is { Length: > 500 }) return AccessResult<ExcelAiApplyPreviewDto>.Invalid("note_too_long", "A note has at most 500 characters.");
        var key = idempotencyKey?.Trim();
        if (!dryRun && (string.IsNullOrEmpty(key) || key.Length > MaxKey))
            return AccessResult<ExcelAiApplyPreviewDto>.Invalid("idempotency_key_required", $"Send an Idempotency-Key header (1 to {MaxKey} characters).");

        var (plan, problem) = await PlanAsync(caller, runId, body.Base, ct);
        if (problem is not null) return Fail(problem);
        var order = await PlanningScope.Orders(_db, caller).AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return AccessResult<ExcelAiApplyPreviewDto>.NotFound("order_not_found", "Order not found in your scope.");

        // Same request again (a double click, a retry): the same proposal, nothing new.
        if (!dryRun)
        {
            var earlier = await _db.ExcelAiActions.AsNoTracking()
                .FirstOrDefaultAsync(a => a.FactoryId == plan!.Run.FactoryId && a.CreatedByUserId == caller.UserId && a.IdempotencyKey == key, ct);
            if (earlier is not null) return await ReplayAsync(earlier, plan!, orderId, ct);
        }

        var (allocated, conflicts) = await CheckAsync(caller, plan!, order, ct);
        var preview = Preview(dryRun, plan!, order, allocated, conflicts, null);
        if (dryRun)
        {
            _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.apply_previewed", ExcelAiRunService.EntityRun, runId.ToString(), null, null,
                $"{plan!.Base} → {order.OrderNumber}: {plan.Items.Sum(i => i.Quantity)} pcs on {plan.Items.Count} line(s); {conflicts.Count(c => c.Blocking)} blocking problem(s)", traceId, plan.Run.FactoryId));
            await _db.SaveChangesAsync(ct);
            return AccessResult<ExcelAiApplyPreviewDto>.Ok(preview);
        }
        if (conflicts.FirstOrDefault(c => c.Blocking) is { } blocking)
            return AccessResult<ExcelAiApplyPreviewDto>.Conflict(blocking.Code, blocking.Message);

        var now = DateTimeOffset.UtcNow;
        var proposed = plan!.Items.Sum(i => i.Quantity);
        var title = $"Excel AI allocation proposal: {proposed:N0} pcs of {order.OrderNumber} on {plan.Items.Count} line(s)";
        var lines = string.Join("; ", plan.Items.Select(i => $"{i.LineName} {i.Quantity:N0} pcs {i.PlannedStart:yyyy-MM-dd}–{i.PlannedEnd:yyyy-MM-dd}"));
        var insight = new Insight
        {
            Id = $"ins-xai-{Guid.NewGuid():N}", FactoryId = plan.Run.FactoryId, AgentId = AgentId, AgentLabel = AgentLabel,
            Title = title, TitleBn = title,
            Finding = $"{lines}. Proposed by {caller.Email} from an Excel AI answer ({plan.Ruleset.Label}). Nothing changes in the plan until another person approves it.",
            FindingBn = lines,
            Recommendation = new InsightRecommendation
            {
                Title = "Create these allocations", TitleBn = "Create these allocations",
                Action = $"Approve to create the allocations as yourself through Planning: {lines}.", ActionBn = lines,
                RiskTier = RiskTier.Medium, TargetStage = Stage.Approved,
            },
            Stage = Stage.PendingApproval, Confidence = 1, CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime,
        };
        var approval = new ApprovalRequest
        {
            Id = $"apr-xai-{Guid.NewGuid():N}", FactoryId = plan.Run.FactoryId, InsightId = insight.Id, Title = title, TitleBn = title,
            Reason = $"Excel AI proposal by {caller.Email}. On approval the allocations are created as the approver, with every Planning check; the proposer can't approve it.",
            RiskTier = RiskTier.Medium, Stage = Stage.PendingApproval, CreatedAt = now.UtcDateTime,
        };
        var payload = new Payload(plan.Run.Id, plan.Session.Id, plan.Base, plan.Question, order.Id, order.OrderNumber, plan.Items, proposed, plan.Assumptions, plan.Sources,
            plan.Ruleset.Label, string.IsNullOrWhiteSpace(body.Note) ? null : body.Note.Trim(), new List<Guid>());
        var action = new ExcelAiAction
        {
            RunId = plan.Run.Id, FactoryId = plan.Run.FactoryId, Type = ActionApply, TargetModule = TargetAllocations, TargetId = approval.Id, IdempotencyKey = key,
            Status = Pending, PayloadJson = JsonSerializer.Serialize(payload, Json), CreatedByUserId = caller.UserId, CreatedByEmail = caller.Email, CreatedAt = now,
        };
        _db.Insights.Add(insight);
        _db.Approvals.Add(approval);
        _db.ExcelAiActions.Add(action);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.apply_proposed", "excel_ai_action", action.Id.ToString(), null, Pending,
            $"{title} → approval {approval.Id} (run {plan.Run.Id}, {plan.Base})", traceId, plan.Run.FactoryId));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (key is not null)
        {
            // Two identical requests at once: the other one won; answer with its proposal.
            _db.ChangeTracker.Clear();
            var winner = await _db.ExcelAiActions.AsNoTracking()
                .FirstOrDefaultAsync(a => a.FactoryId == plan.Run.FactoryId && a.CreatedByUserId == caller.UserId && a.IdempotencyKey == key, ct);
            if (winner is null) throw;
            return await ReplayAsync(winner, plan, orderId, ct);
        }
        return AccessResult<ExcelAiApplyPreviewDto>.Created(preview with { DryRun = false, Proposal = ToDto(action, false) });
    }

    private async Task<AccessResult<ExcelAiApplyPreviewDto>> ReplayAsync(ExcelAiAction earlier, Plan plan, Guid orderId, CancellationToken ct)
    {
        var p = JsonSerializer.Deserialize<Payload>(earlier.PayloadJson, Json)!;
        if (earlier.Type != ActionApply || p.RunId != plan.Run.Id || p.Base != plan.Base || p.OrderId != orderId)
            return AccessResult<ExcelAiApplyPreviewDto>.Conflict("idempotency_key_reused", "This idempotency key was already used for a different request.");
        var order = await _db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == orderId, ct);
        return AccessResult<ExcelAiApplyPreviewDto>.Ok(new ExcelAiApplyPreviewDto(false, p.RunId, p.Base, p.OrderId, p.OrderNumber, order.Quantity,
            await AllocatedAsync(orderId, ct), p.Proposed, p.Items, Array.Empty<ExcelAiApplyConflictDto>(), p.Assumptions, p.Ruleset, ToDto(earlier, true)));
    }

    private static ExcelAiApplyPreviewDto Preview(bool dryRun, Plan plan, ProductionOrder order, int allocated, List<ExcelAiApplyConflictDto> conflicts, ExcelAiProposalDto? proposal) =>
        new(dryRun, plan.Run.Id, plan.Base, order.Id, order.OrderNumber, order.Quantity, allocated, plan.Items.Sum(i => i.Quantity), plan.Items, conflicts,
            plan.Assumptions, plan.Ruleset.Label, proposal);

    /// <summary>The caller's own run, their rights to apply, and the allocations the proposal would create (from its stored inputs and the run's rules).</summary>
    private async Task<(Plan? Plan, ExcelAiProblem? Problem)> PlanAsync(AccessContext caller, Guid runId, string? baseId, CancellationToken ct)
    {
        var (run, session, error) = await VisibleRunAsync(caller, runId, ct);
        if (error is not null) return (null, error);
        if (run!.UserId != caller.UserId) return (null, new ExcelAiProblem(AccessOutcome.Forbidden, "not_run_owner", "Only the person who asked can send this answer for approval."));
        var open = await ExcelAiAccess.OpenAsync(_db, caller, run.FactoryId, ct);
        if (open.Error is not null) return (null, open.Error);
        if (!open.Permissions!.Contains(Permissions.ExcelAiApplyDraft))
            return (null, new ExcelAiProblem(AccessOutcome.Forbidden, ExcelAiPolicy.IsReadOnlyViewer(caller.Roles) ? "viewer_read_only" : "permission_denied",
                ExcelAiPolicy.IsReadOnlyViewer(caller.Roles) ? "The Management Viewer works read-only." : "Your role can't send answers for approval."));
        if (!caller.Has(Permissions.PlanningAllocationsManage))
            return (null, new ExcelAiProblem(AccessOutcome.Forbidden, "planning_right_required", "Your role can't create allocations in Planning."));

        var id = baseId?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length is < 2 or > 8 || id[0] != 't' || !id[1..].All(char.IsAsciiDigit))
            return (null, new ExcelAiProblem(AccessOutcome.Invalid, "base_required", "Name the proposal, e.g. t2."));
        var steps = await _db.ExcelAiRunSteps.AsNoTracking()
            .Where(s => s.RunId == runId && s.Type == "TOOL" && s.Status == "OK" && (s.ToolName == AgentTools.ProposeAllocation || s.ToolName == AgentTools.Simulate)).ToListAsync(ct);
        var step = steps.FirstOrDefault(s => JsonNode.Parse(s.InputRedactedJson)?["id"]?.GetValue<string>() == id);
        if (step?.OutputJson is null || JsonNode.Parse(step.OutputJson) is not JsonObject stored || stored["state"]?["input"] is not JsonObject inputJson)
            return (null, new ExcelAiProblem(AccessOutcome.NotFound, "base_not_found", "That allocation proposal is not part of this answer."));
        // Figures given in the question are not the factory's own lines: they can't go into the plan.
        if (stored["internal"] is null)
            return (null, new ExcelAiProblem(AccessOutcome.Conflict, "given_numbers", "These figures came from the question, not from the factory's own lines, so they can't be put into the plan."));

        var input = PlanInputJson.Read(inputJson);
        var ruleset = await ExcelAiRulesets.OfRunAsync(_db, run.FactoryId, run.RulesetId, ct);
        var result = Allocator.Allocate(input, ruleset);
        var items = result.Lines.Where(l => l.Added > 0)
            .Select(l => new ExcelAiApplyItemDto(l.Capacity.Line.Id, l.Capacity.Line.Name, l.Added, input.From, input.To)).ToList();
        if (items.Count == 0) return (null, new ExcelAiProblem(AccessOutcome.Conflict, "nothing_to_apply", "The proposal places no pieces on any line."));
        var sources = new List<string>();
        if (stored["internal"] is JsonObject src)
            sources.Add($"{Str(src["title"])}, {Str(src["from"])} – {Str(src["to"])} ({Str(src["scope"])}), read {Str(src["asOf"])}");
        var assumptions = result.Assumptions.Concat(result.Warnings.Select(w => $"Warning: {w}")).ToList();
        return (new Plan(run, session!, id, input, ruleset, items, assumptions, sources, await QuestionAsync(runId, ct) ?? ""), null);
    }

    private async Task<int> AllocatedAsync(Guid orderId, CancellationToken ct) =>
        await _db.ProductionAllocations.AsNoTracking().Where(a => a.OrderId == orderId && a.Status != AllocationStatuses.Cancelled).SumAsync(a => a.Quantity, ct);

    /// <summary>What would stop (or should be checked before) creating the allocations as <paramref name="who"/>, as the Planning module would see it.</summary>
    private async Task<(int Allocated, List<ExcelAiApplyConflictDto> Conflicts)> CheckAsync(AccessContext who, Plan plan, ProductionOrder order, CancellationToken ct)
    {
        var conflicts = new List<ExcelAiApplyConflictDto>();
        void Add(string code, string message, bool blocking = true) => conflicts.Add(new ExcelAiApplyConflictDto(code, message, blocking));
        if (order.FactoryId != plan.Run.FactoryId) Add("order_other_factory", "The order belongs to another factory.");
        if (!OrderLifecycle.IsLive(order.Status)) Add("order_not_allocatable", $"Only planned or in-progress orders can be allocated; {order.OrderNumber} is {ProductionWire.OrderStatus(order.Status)}.");
        var others = await _db.ProductionAllocations.AsNoTracking().Where(a => a.OrderId == order.Id && a.Status != AllocationStatuses.Cancelled).ToListAsync(ct);
        var allocated = others.Sum(a => a.Quantity);
        var proposed = plan.Items.Sum(i => i.Quantity);
        if (allocated + proposed > order.Quantity)
            Add("allocation_exceeds_order", $"Allocations would total {allocated + proposed:N0} pieces for an order of {order.Quantity:N0} ({allocated + proposed - order.Quantity:N0} over).");
        var ids = plan.Items.Select(i => i.LineId).ToList();
        var lines = await _db.ProductionLines.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        foreach (var item in plan.Items)
        {
            if (!lines.TryGetValue(item.LineId, out var line) || line.FactoryId != order.FactoryId) { Add("line_not_found", $"{item.LineName} is not a line of the order's factory."); continue; }
            if (!line.IsActive) Add("line_inactive", $"{item.LineName} is deactivated.");
            if (!who.CanAccessLine(line.Id, line.FactoryId)) Add("line_out_of_scope", $"{item.LineName} is outside {who.Email}'s lines.");
            if (others.Any(a => a.LineId == item.LineId && AllocationRules.Overlaps(a.PlannedStart, a.PlannedEnd, item.PlannedStart, item.PlannedEnd)))
                Add("allocation_overlaps", $"{order.OrderNumber} already has an allocation on {item.LineName} in these dates.");
        }
        var style = await _db.ProductionStyles.AsNoTracking().Where(s => s.Id == order.StyleId).Select(s => s.Code).FirstOrDefaultAsync(ct);
        if (style is not null && plan.Input.SmvSource.StartsWith("style ", StringComparison.Ordinal) && !plan.Input.SmvSource.StartsWith($"style {style},", StringComparison.OrdinalIgnoreCase)
            && !plan.Input.SmvSource.StartsWith($"style {style} ", StringComparison.OrdinalIgnoreCase))
            Add("style_differs", $"The proposal was worked out with {plan.Input.SmvSource}; {order.OrderNumber} is style {style}. Check the capacity before approving.", blocking: false);
        return (allocated, conflicts);
    }

    public async Task<AccessResult<IReadOnlyList<ExcelAiOrderOptionDto>>> OrdersAsync(AccessContext caller, Guid runId, CancellationToken ct)
    {
        var (run, _, error) = await VisibleRunAsync(caller, runId, ct);
        if (error is not null) return error.As<IReadOnlyList<ExcelAiOrderOptionDto>>();
        var orders = await PlanningScope.Orders(_db, caller).AsNoTracking()
            .Where(o => o.FactoryId == run!.FactoryId && (o.Status == ProductionOrderStatus.Planned || o.Status == ProductionOrderStatus.InProgress))
            .OrderBy(o => o.DueDate).ThenBy(o => o.OrderNumber).Take(MaxOrders).ToListAsync(ct);
        var ids = orders.Select(o => o.Id).ToList();
        var allocated = await _db.ProductionAllocations.AsNoTracking().Where(a => ids.Contains(a.OrderId) && a.Status != AllocationStatuses.Cancelled)
            .GroupBy(a => a.OrderId).Select(g => new { g.Key, Sum = g.Sum(a => a.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var styleIds = orders.Select(o => o.StyleId).Distinct().ToList();
        var styles = await _db.ProductionStyles.AsNoTracking().Where(s => styleIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Code, ct);
        return AccessResult<IReadOnlyList<ExcelAiOrderOptionDto>>.Ok(orders.Select(o => new ExcelAiOrderOptionDto(o.Id, o.OrderNumber, o.Buyer,
            styles.GetValueOrDefault(o.StyleId), o.Quantity, allocated.GetValueOrDefault(o.Id), o.DueDate)).ToList());
    }

    public async Task<AccessResult<ExcelAiProposalDto>> ProposalAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var a = await _db.ExcelAiActions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Type == ActionApply, ct);
        // The proposer, and the people who may decide it (approvers who reach the factory).
        if (a is null || !caller.CanAccessFactory(a.FactoryId) || (a.CreatedByUserId != caller.UserId && !caller.Has(Permissions.ApprovalsView)))
            return AccessResult<ExcelAiProposalDto>.NotFound("proposal_not_found", "Proposal not found.");
        return AccessResult<ExcelAiProposalDto>.Ok(ToDto(a, false));
    }

    private static ExcelAiProposalDto ToDto(ExcelAiAction a, bool replayed)
    {
        var p = JsonSerializer.Deserialize<Payload>(a.PayloadJson, Json)!;
        return new ExcelAiProposalDto(a.Id, a.Status, a.TargetId ?? "", p.RunId, p.SessionId, p.Question, p.OrderId, p.OrderNumber, p.Items, p.Proposed, p.Assumptions,
            p.Sources, p.Ruleset, p.Note, a.CreatedByEmail, a.CreatedAt, a.DecidedByEmail, a.DecidedAt, p.AllocationIds, replayed);
    }

    // ── The approval hook (D-3) ─────────────────────────────────────────────

    public async Task<IReadOnlyDictionary<string, ExcelAiProposalDto>> ForApprovalsAsync(IReadOnlyCollection<string> approvalIds, CancellationToken ct)
    {
        if (approvalIds.Count == 0) return new Dictionary<string, ExcelAiProposalDto>();
        var ids = approvalIds.ToList();
        var actions = await _db.ExcelAiActions.AsNoTracking().Where(a => a.Type == ActionApply && a.TargetId != null && ids.Contains(a.TargetId)).ToListAsync(ct);
        return actions.ToDictionary(a => a.TargetId!, a => ToDto(a, false));
    }

    public async Task<ApprovalDecisionResult?> DecideAsync(AccessContext caller, string approvalId, bool approve, string? reason, ApprovalActor actor, string? traceId, CancellationToken ct)
    {
        var action = await _db.ExcelAiActions.AsNoTracking().FirstOrDefaultAsync(a => a.Type == ActionApply && a.TargetId == approvalId, ct);
        if (action is null) return null;
        var approval = await _db.Approvals.AsNoTracking().FirstOrDefaultAsync(a => a.Id == approvalId, ct);
        if (approval is null || !OpsScope.CanReach(caller, approval.FactoryId)) return new ApprovalDecisionResult(ApprovalDecisionOutcome.NotFound, null);
        var note = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (approval.Stage != Stage.PendingApproval || action.Status != Pending || action.DecidedByUserId is not null) return await ResultAsync(ApprovalDecisionOutcome.AlreadyDecided, approvalId, ct);
        if (!approve && note is null) return await ResultAsync(ApprovalDecisionOutcome.ReasonRequired, approvalId, ct);
        // Separation of duties: the person who proposed it can't approve it (they may withdraw it by rejecting).
        if (approve && action.CreatedByUserId == caller.UserId)
            return await ResultAsync(ApprovalDecisionOutcome.CreatorCannotDecide, approvalId, ct, "creator_cannot_approve", "You proposed this; another person must approve it.");
        if (approve && !caller.Has(Permissions.PlanningAllocationsManage))
            return await ResultAsync(ApprovalDecisionOutcome.NotAllowed, approvalId, ct, "planning_right_required", "Approving creates allocations: it needs the right to create allocations in Planning.");

        // Claim it: the decider is written while it is still pending and undecided, so only one decision ever runs
        // (a second approver, or a double click, gets "already decided"). The status changes when the decision is done.
        var claimed = await _db.ExcelAiActions.Where(a => a.Id == action.Id && a.Status == Pending && a.DecidedByUserId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DecidedByUserId, (Guid?)caller.UserId).SetProperty(a => a.DecidedByEmail, caller.Email), ct);
        if (claimed == 0) return await ResultAsync(ApprovalDecisionOutcome.AlreadyDecided, approvalId, ct);

        var payload = JsonSerializer.Deserialize<Payload>(action.PayloadJson, Json)!;
        var created = new List<AllocationDto>();
        if (approve)
        {
            var failure = await ApplyItemsAsync(caller, action, payload, created, traceId, ct);
            if (failure is not null)
            {
                // Nothing stays applied: undo what was created, put the proposal back, and say why.
                await UndoAsync(caller, created, failure.Value.Message, traceId, ct);
                await _db.ExcelAiActions.Where(a => a.Id == action.Id && a.Status == Pending).ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.DecidedByUserId, (Guid?)null).SetProperty(a => a.DecidedByEmail, (string?)null), ct);
                _db.ChangeTracker.Clear();
                _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.proposal_not_applied", "excel_ai_action", action.Id.ToString(), Pending, Pending,
                    $"{failure.Value.Code}: {failure.Value.Message}", traceId, action.FactoryId));
                await _db.SaveChangesAsync(ct);
                return await ResultAsync(ApprovalDecisionOutcome.CannotApply, approvalId, ct, failure.Value.Code, failure.Value.Message);
            }
        }

        var now = DateTime.UtcNow;
        var to = approve ? Stage.Approved : Stage.Rejected;
        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await _db.Approvals.Where(a => a.Id == approvalId && a.Stage == Stage.PendingApproval).ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Stage, to).SetProperty(a => a.DecidedAt, now).SetProperty(a => a.DecidedByUserId, actor.UserId)
                .SetProperty(a => a.DecidedByEmail, actor.Email).SetProperty(a => a.DecisionReason, note), ct);
            await _db.Insights.Where(i => i.Id == approval.InsightId).ExecuteUpdateAsync(s => s.SetProperty(i => i.Stage, to).SetProperty(i => i.UpdatedAt, now), ct);
            var final = payload with { AllocationIds = created.Select(c => c.Id).ToList() };
            await _db.ExcelAiActions.Where(a => a.Id == action.Id).ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, approve ? Approved : Rejected).SetProperty(a => a.DecidedByUserId, caller.UserId)
                .SetProperty(a => a.DecidedByEmail, caller.Email).SetProperty(a => a.DecidedAt, (DateTimeOffset)now)
                .SetProperty(a => a.PayloadJson, JsonSerializer.Serialize(final, Json)), ct);
            _db.AuditLog.Add(new AuditLogEntry
            {
                OccurredAt = now, ActorUserId = actor.UserId, ActorEmail = actor.Email, ActorRole = actor.Role,
                Action = approve ? "approval.approved" : "approval.rejected", EntityType = "approval", EntityId = approvalId,
                FromState = StageNames.ToWire(Stage.PendingApproval), ToState = StageNames.ToWire(to), Reason = note, TraceId = traceId, FactoryId = approval.FactoryId,
            });
            _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, approve ? "excel_ai.proposal_applied" : "excel_ai.proposal_rejected", "excel_ai_action", action.Id.ToString(),
                Pending, approve ? Approved : Rejected,
                approve ? $"{created.Count} allocation(s) created for {payload.OrderNumber}: {string.Join(", ", created.Select(c => $"{c.LineName} {c.Quantity}"))}" : note ?? "Rejected",
                traceId, action.FactoryId));
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return await ResultAsync(ApprovalDecisionOutcome.Ok, approvalId, ct);
    }

    /// <summary>Creates the proposal's allocations as the approver, through the Planning module. Stops at the first refusal.</summary>
    private async Task<(string Code, string Message)?> ApplyItemsAsync(AccessContext caller, ExcelAiAction action, Payload p, List<AllocationDto> created, string? traceId, CancellationToken ct)
    {
        foreach (var item in p.Items)
        {
            _db.ChangeTracker.Clear();
            var r = await _allocations.CreateAsync(caller, new AllocationWrite(p.OrderId, item.LineId, item.Quantity, item.PlannedStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                item.PlannedEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null, null,
                $"From Excel AI proposal {action.Id} (proposed by {action.CreatedByEmail}, approved by {caller.Email}).", false, null,
                "Excel AI proposal approved", null), traceId, ct);
            if (r.Outcome != AccessOutcome.Created || r.Value is null) return (r.Code ?? "allocation_refused", $"{item.LineName}: {r.Message ?? "Planning refused the allocation."}");
            created.Add(r.Value.Allocation);
        }
        return null;
    }

    private async Task UndoAsync(AccessContext caller, List<AllocationDto> created, string why, string? traceId, CancellationToken ct)
    {
        foreach (var a in created)
        {
            _db.ChangeTracker.Clear();
            await _allocations.SetStatusAsync(caller, a.Id, new AllocationStatusRequest(AllocationStatuses.Cancelled,
                $"Excel AI proposal could not be applied completely: {why}", a.Version), traceId, ct);
        }
    }

    private async Task<ApprovalDecisionResult> ResultAsync(ApprovalDecisionOutcome outcome, string approvalId, CancellationToken ct, string? code = null, string? message = null)
    {
        _db.ChangeTracker.Clear();
        var a = await _db.Approvals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == approvalId, ct);
        var insight = a is null ? null : await _db.Insights.AsNoTracking().FirstOrDefaultAsync(i => i.Id == a.InsightId, ct);
        var proposal = (await ForApprovalsAsync(new[] { approvalId }, ct)).GetValueOrDefault(approvalId);
        return new ApprovalDecisionResult(outcome, a is null ? null : ApprovalService.ToDto(a, insight, proposal), code, message);
    }

    // ── Shared ──────────────────────────────────────────────────────────────

    /// <summary>The run, when the caller may read it: its owner, or someone who may see every session of the factory.</summary>
    private async Task<(ExcelAiRun? Run, ExcelAiSession? Session, ExcelAiProblem? Error)> VisibleRunAsync(AccessContext caller, Guid runId, CancellationToken ct)
    {
        var notFound = new ExcelAiProblem(AccessOutcome.NotFound, "run_not_found", "Run not found.");
        var run = await _db.ExcelAiRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null || !caller.CanAccessFactory(run.FactoryId)) return (null, null, notFound);
        var session = await _db.ExcelAiSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == run.SessionId, ct);
        if (session is null || session.Status != "ACTIVE") return (null, null, notFound);
        var settings = await ExcelAiAccess.LoadSettingsAsync(_db, run.FactoryId, ct);
        var perms = ExcelAiPolicy.Effective(caller, settings.DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return (null, null, notFound);
        if (run.UserId != caller.UserId && !perms.Contains(Permissions.ExcelAiViewAllSessions)) return (null, null, notFound);
        return (run, session, null);
    }

    private async Task<string?> QuestionAsync(Guid runId, CancellationToken ct)
    {
        var json = await _db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == runId && m.Role == "USER").Select(m => m.ContentJson).FirstOrDefaultAsync(ct);
        return json is null ? null : Str(JsonNode.Parse(json)?["text"]);
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static IEnumerable<string> Strings(JsonNode? n) =>
        (n as JsonArray ?? new JsonArray()).Select(Str).OfType<string>();
}
