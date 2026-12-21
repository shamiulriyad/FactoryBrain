using BunonBrain.Api.Authorization;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Rag;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Rag;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Each company's monthly Knowledge usage (PDFs, pages, figures, scanned
/// pages) against its limits. A company's document managers see their own
/// company; a platform administrator sees every company and sets limits.
/// </summary>
[ApiController]
[Route("api/rag/usage")]
public sealed class KnowledgeUsageController : ControllerBase
{
    private readonly KnowledgeUsageService _usage;
    private readonly BunonBrainDbContext _db;

    public KnowledgeUsageController(KnowledgeUsageService usage, BunonBrainDbContext db) { _usage = usage; _db = db; }

    private static IActionResult NotFoundCompany(ControllerBase c) =>
        c.NotFound(new { error = "factory_not_found", message = "That company was not found." });

    private bool TryMonth(string? raw, out DateOnly month, out IActionResult? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            month = _usage.Options.MonthOf(DateTime.UtcNow);
            return true;
        }
        if (KnowledgeUsageService.ParseMonth(raw) is { } m)
        {
            month = m;
            return true;
        }
        month = default;
        error = BadRequest(new { error = "validation_failed", message = "month: use yyyy-MM, e.g. 2026-12." });
        return false;
    }

    /// <summary>
    /// GET /api/rag/usage?factoryId=&amp;month=yyyy-MM: one company's usage (this
    /// month by default). The caller's own company when they have one; a company
    /// out of reach answers 404.
    /// </summary>
    [HttpGet]
    [RequirePermission(Permissions.KnowledgeManage, Permissions.KnowledgeCompanyManage)]
    public async Task<IActionResult> Get([FromQuery] Guid? factoryId, [FromQuery] string? month, CancellationToken ct)
    {
        if (!TryMonth(month, out var m, out var error)) return error!;
        Guid? company;
        try
        {
            company = await KnowledgeScope.ResolveAsync(_db, this.Caller(), factoryId, forDocument: true, ct);
        }
        catch (KnowledgeScopeException ex)
        {
            return StatusCode(ex.Status, new { error = ex.Code, message = ex.Message });
        }
        if (company is null)
            return BadRequest(new { error = "factory_required", message = "Choose the company (factoryId) to see its usage." });
        var report = await _usage.ReportAsync(company.Value, m, ct);
        return report is null ? NotFoundCompany(this) : Ok(report);
    }

    /// <summary>GET /api/rag/usage/companies?month=yyyy-MM: every company's usage, busiest first (platform only).</summary>
    [HttpGet("companies")]
    [RequirePermission(Permissions.KnowledgeManage)]
    public async Task<IActionResult> Companies([FromQuery] string? month, CancellationToken ct)
    {
        if (!TryMonth(month, out var m, out var error)) return error!;
        return Ok(await _usage.ReportAllAsync(m, ct));
    }

    /// <summary>
    /// PUT /api/rag/usage/limits/{factoryId}: a company's own limits (platform only).
    /// Each value: null for the deployment default, 0 for no limit, else at most
    /// <see cref="KnowledgeUsageOptions.MaxLimit"/>. <c>enforce</c>: null default,
    /// true refuses new PDFs once a limit is reached, false warns only.
    /// </summary>
    [HttpPut("limits/{factoryId}")]
    [RequirePermission(Permissions.KnowledgeManage)]
    public async Task<IActionResult> SetLimits(Guid factoryId, [FromBody] KnowledgeUsageLimitsRequest? body, CancellationToken ct)
    {
        if (body is null) return BadRequest(new { error = "validation_failed", message = "A JSON body is required." });
        var errors = new Dictionary<string, string[]>();
        void Check(string name, int? v)
        {
            if (v is < 0 or > KnowledgeUsageOptions.MaxLimit)
                errors[name] = new[] { $"{name}: 0 (no limit) to {KnowledgeUsageOptions.MaxLimit}, or empty for the default." };
        }
        Check("maxPdfs", body.MaxPdfs);
        Check("maxPages", body.MaxPages);
        Check("maxFigures", body.MaxFigures);
        Check("maxScannedPages", body.MaxScannedPages);
        if (errors.Count > 0)
            return BadRequest(new { error = "validation_failed", message = "Some limits are out of range.", errors });
        if (!await _db.Factories.AnyAsync(f => f.Id == factoryId, ct)) return NotFoundCompany(this);

        await _usage.SetLimitsAsync(factoryId, body, this.Caller(), System.Diagnostics.Activity.Current?.Id ?? HttpContext.TraceIdentifier, ct);
        return Ok(await _usage.ReportAsync(factoryId, _usage.Options.MonthOf(DateTime.UtcNow), ct));
    }
}
