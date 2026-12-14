using BunonBrain.Api.Authorization;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using Microsoft.AspNetCore.Mvc;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Excel AI actions (phase E7): export an answer as Excel, send an allocation proposal for approval (preview first; the real
/// call needs an <c>Idempotency-Key</c>), the analysis ruleset's versions (propose, approve, reject; the proposer can't
/// approve), and saved templates (run again without the language model). Every route needs a permission; the services add
/// factory scope, ownership and the factory's role switches. Proposals are decided in the Approvals queue
/// (POST /api/approvals/{id}/approve|reject), which hands them to Excel AI (D-3).
/// </summary>
[ApiController]
[Route("api/excel-ai")]
[TypeFilter(typeof(ExcelAiEnabledFilter))]
public class ExcelAiActionsController : ControllerBase
{
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly IExcelAiActionService _actions;
    private readonly IExcelAiRulesetService _rulesets;
    private readonly IExcelAiTemplateService _templates;
    private readonly IExcelAiMetricsService _metrics;

    public ExcelAiActionsController(IExcelAiActionService actions, IExcelAiRulesetService rulesets, IExcelAiTemplateService templates, IExcelAiMetricsService metrics)
    {
        _actions = actions; _rulesets = rulesets; _templates = templates; _metrics = metrics;
    }

    // ── Feedback and metrics (E8) ───────────────────────────────────────────

    /// <summary>Thumbs up or down on an answer you can see, with an optional reason (kept for evaluation).</summary>
    [HttpPost("runs/{id}/feedback")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Feedback([FromRoute] string id, [FromBody] ExcelAiFeedbackWrite body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _metrics.FeedbackAsync(this.Caller(), g, body, ct)) : NotFoundCode("run_not_found", "Run not found.");

    /// <summary>The factory's usage and quality numbers and alerts (administrators).</summary>
    [HttpGet("metrics")]
    [RequirePermission(Permissions.ExcelAiManageSettings)]
    public async Task<IActionResult> Metrics([FromQuery] Guid? factoryId, [FromQuery] int? days, CancellationToken ct) =>
        AccessResults.From(this, await _metrics.MetricsAsync(this.Caller(), factoryId, days, ct));

    private string Trace => AccessResults.TraceId(this);
    private IActionResult NotFoundCode(string code, string message) => AccessResults.Problem(this, StatusCodes.Status404NotFound, "Not found", code, message);

    // ── Export ──────────────────────────────────────────────────────────────

    /// <summary>The answer of a run as .xlsx: Result sheet(s), Assumptions &amp; Rules, Sources &amp; Freshness, Run Info. Audited.</summary>
    [HttpPost("actions/export")]
    [RequirePermission(Permissions.ExcelAiExport)]
    public async Task<IActionResult> Export([FromBody] ExcelAiExportRequest body, CancellationToken ct)
    {
        var r = await _actions.ExportAsync(this.Caller(), body, Trace, ct);
        return r.Outcome == AccessOutcome.Ok ? File(r.Value!.Content, XlsxType, r.Value.FileName) : AccessResults.From(this, r);
    }

    // ── Apply to plan (draft for approval) ──────────────────────────────────

    /// <summary>
    /// Preview (<c>dryRun=true</c>, the default) or send an allocation proposal of your own answer for approval. Sending needs the
    /// <c>Idempotency-Key</c> header; the same key returns the same proposal (200) instead of a new one (201).
    /// </summary>
    [HttpPost("actions/apply-draft")]
    [RequirePermission(Permissions.ExcelAiApplyDraft)]
    public async Task<IActionResult> ApplyDraft([FromBody] ExcelAiApplyRequest body, [FromQuery] bool? dryRun, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        AccessResults.From(this, await _actions.ApplyAsync(this.Caller(), body, dryRun ?? true, key, Trace, ct), x => $"/api/excel-ai/proposals/{x.Proposal?.Id}");

    /// <summary>The open production orders of the run's factory you can allocate (the preview's order picker).</summary>
    [HttpGet("runs/{id}/orders")]
    [RequirePermission(Permissions.ExcelAiApplyDraft)]
    public async Task<IActionResult> Orders([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _actions.OrdersAsync(this.Caller(), g, ct)) : NotFoundCode("run_not_found", "Run not found.");

    /// <summary>A proposal: its proposer, and people who see approvals in its factory, may read it.</summary>
    [HttpGet("proposals/{id}")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Proposal([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _actions.ProposalAsync(this.Caller(), g, ct)) : NotFoundCode("proposal_not_found", "Proposal not found.");

    // ── Rulesets ────────────────────────────────────────────────────────────

    /// <summary>The analysis rules in force and every version.</summary>
    [HttpGet("rulesets")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Rulesets([FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _rulesets.ListAsync(this.Caller(), factoryId, ct));

    /// <summary>Propose new analysis rules (with a reason); another administrator approves them.</summary>
    [HttpPost("rulesets")]
    [RequirePermission(Permissions.ExcelAiManageSettings)]
    public async Task<IActionResult> ProposeRuleset([FromBody] ExcelAiRulesetWrite body, CancellationToken ct) =>
        AccessResults.From(this, await _rulesets.ProposeAsync(this.Caller(), body, Trace, ct), _ => "/api/excel-ai/rulesets");

    [HttpPost("rulesets/{id}/approve")]
    [RequirePermission(Permissions.ExcelAiManageSettings)]
    public async Task<IActionResult> ApproveRuleset([FromRoute] string id, [FromBody] ExcelAiDecisionNote? body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _rulesets.DecideAsync(this.Caller(), g, true, body?.Note, Trace, ct)) : NotFoundCode("ruleset_not_found", "Ruleset version not found.");

    [HttpPost("rulesets/{id}/reject")]
    [RequirePermission(Permissions.ExcelAiManageSettings)]
    public async Task<IActionResult> RejectRuleset([FromRoute] string id, [FromBody] ExcelAiDecisionNote? body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _rulesets.DecideAsync(this.Caller(), g, false, body?.Note, Trace, ct)) : NotFoundCode("ruleset_not_found", "Ruleset version not found.");

    // ── Templates ───────────────────────────────────────────────────────────

    /// <summary>Your saved templates in the factory.</summary>
    [HttpGet("templates")]
    [RequirePermission(Permissions.ExcelAiScheduleReport)]
    public async Task<IActionResult> Templates([FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _templates.ListAsync(this.Caller(), factoryId, ct));

    /// <summary>Save one of your answers (factory data only) as a template.</summary>
    [HttpPost("templates")]
    [RequirePermission(Permissions.ExcelAiScheduleReport)]
    public async Task<IActionResult> CreateTemplate([FromBody] ExcelAiTemplateWrite body, CancellationToken ct) =>
        AccessResults.From(this, await _templates.CreateAsync(this.Caller(), body, Trace, ct), x => $"/api/excel-ai/templates/{x.Id}");

    [HttpPut("templates/{id}")]
    [RequirePermission(Permissions.ExcelAiScheduleReport)]
    public async Task<IActionResult> RenameTemplate([FromRoute] string id, [FromBody] ExcelAiSessionRename body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _templates.RenameAsync(this.Caller(), g, body?.Title, Trace, ct)) : NotFoundCode("template_not_found", "Template not found.");

    [HttpDelete("templates/{id}")]
    [RequirePermission(Permissions.ExcelAiScheduleReport)]
    public async Task<IActionResult> DeleteTemplate([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _templates.DeleteAsync(this.Caller(), g, Trace, ct)) : NotFoundCode("template_not_found", "Template not found.");

    /// <summary>Run a template now on today's data, without the language model: opens as a new analysis.</summary>
    [HttpPost("templates/{id}/run")]
    [RequirePermission(Permissions.ExcelAiRunAnalysis)]
    public async Task<IActionResult> RunTemplate([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _templates.RunAsync(this.Caller(), g, Trace, ct)) : NotFoundCode("template_not_found", "Template not found.");
}
