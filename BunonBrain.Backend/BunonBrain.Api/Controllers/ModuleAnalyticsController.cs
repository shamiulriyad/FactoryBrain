using BunonBrain.Api.Authorization;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Dtos.Access;
using Microsoft.AspNetCore.Mvc;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Analytics of every module in one shape: figures with their comparison, charts, tables, a statistical estimate
/// where the history allows one, and the records behind them. The attribute lets in anybody who may open at least one
/// module; the service then checks the module's own permission and keeps to the caller's factories and lines.
/// </summary>
[ApiController]
[Route("api/analytics")]
[RequirePermission(Permissions.ProductionView, Permissions.PlanningView, Permissions.QcView, Permissions.DocCatMaintenance, Permissions.DevicesView, Permissions.MerchandisingView,
    Permissions.InventoryView, Permissions.DocCatProcurement, Permissions.DocCatAccounts, Permissions.DocCatCommercial, Permissions.WorkersView, Permissions.AttendanceView,
    Permissions.DocCatCompliance, Permissions.MedicalReportsAggregate, Permissions.DocumentsView, Permissions.MonitoringView, Permissions.ApprovalsView, Permissions.ExcelAiView,
    Permissions.DocumentsControl, Permissions.AuditView)]
public sealed class ModuleAnalyticsController : ControllerBase
{
    private readonly IModuleAnalytics _modules;
    public ModuleAnalyticsController(IModuleAnalytics modules) { _modules = modules; }

    /// <summary>GET /api/analytics/modules — the analytics modules your role may open.</summary>
    [HttpGet("modules")]
    public IActionResult Modules() => Ok(_modules.Catalog(this.Caller()));

    /// <summary>GET /api/analytics/filters?factoryId= — the factories, departments, lines, styles and buyers you may filter by.</summary>
    [HttpGet("filters")]
    public async Task<IActionResult> Filters([FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _modules.OptionsAsync(this.Caller(), factoryId, ct));

    /// <summary>GET /api/analytics/summary?factoryId=&amp;from=&amp;to=&amp;compare= — the headline figures of every module you may open.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] ModuleQuery q, CancellationToken ct) =>
        AccessResults.From(this, await _modules.SummaryAsync(this.Caller(), q.Filter(), ct));

    /// <summary>
    /// GET /api/analytics/modules/{module}?factoryId=&amp;departmentId=&amp;lineId=&amp;styleId=&amp;buyer=&amp;from=&amp;to=&amp;source=REAL|SIMULATED
    /// &amp;compare=NONE|PREVIOUS|YEAR|CUSTOM&amp;compareFrom=&amp;compareTo=&amp;grain=DAY|WEEK|MONTH|QUARTER|YEAR — one module.
    /// </summary>
    [HttpGet("modules/{module}")]
    public async Task<IActionResult> Module([FromRoute] string module, [FromQuery] ModuleQuery q, CancellationToken ct) =>
        AccessResults.From(this, await _modules.ModuleAsync(this.Caller(), module, q.Filter(), ct));

    /// <summary>GET /api/analytics/modules/{module}/records?kind=&amp;page=&amp;pageSize=&amp;… — the source records behind the charts, a page at a time.</summary>
    [HttpGet("modules/{module}/records")]
    public async Task<IActionResult> Records([FromRoute] string module, [FromQuery] string? kind, [FromQuery] ModuleQuery q, CancellationToken ct,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25) =>
        AccessResults.From(this, await _modules.RecordsAsync(this.Caller(), module, kind ?? "", q.Filter(), page, pageSize, ct));

    /// <summary>GET /api/analytics/modules/{module}/export?format=csv|pdf&amp;… — the module page as a file (audited; same scope and filters).</summary>
    [HttpGet("modules/{module}/export")]
    public async Task<IActionResult> Export([FromRoute] string module, [FromQuery] string? format, [FromQuery] ModuleQuery q, CancellationToken ct)
    {
        var r = await _modules.ExportAsync(this.Caller(), module, format, q.Filter(), AccessResults.TraceId(this), ct);
        if (r.Outcome != AccessOutcome.Ok) return AccessResults.From(this, r);
        Response.Headers.CacheControl = "no-store";
        return File(r.Value!.Content, r.Value.ContentType, r.Value.FileName);
    }
}

/// <summary>The query string of the module analytics endpoints.</summary>
public sealed class ModuleQuery
{
    public Guid? FactoryId { get; set; }
    public Guid? DepartmentId { get; set; }
    public string? LineId { get; set; }
    public Guid? StyleId { get; set; }
    public string? Buyer { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Compare { get; set; }
    public DateOnly? CompareFrom { get; set; }
    public DateOnly? CompareTo { get; set; }
    public string? Grain { get; set; }
    public string? Source { get; set; }

    internal ModuleFilter Filter() => new(FactoryId, DepartmentId, LineId, StyleId, Buyer, From, To, Compare, CompareFrom, CompareTo, Grain, Source);
}
