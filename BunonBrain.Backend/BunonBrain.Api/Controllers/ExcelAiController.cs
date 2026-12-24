using BunonBrain.Api.Authorization;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Answers 404 <c>feature_disabled</c> for every Excel AI route while
/// <c>EXCEL_AI_ENABLED</c> is off, after authentication and permission checks.
/// </summary>
public sealed class ExcelAiEnabledFilter : IAsyncActionFilter
{
    private readonly ExcelAiOptions _options;
    public ExcelAiEnabledFilter(ExcelAiOptions options) { _options = options; }

    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (_options.Enabled) return next();
        context.Result = AccessResults.Problem((ControllerBase)context.Controller, StatusCodes.Status404NotFound, "Not found",
            "feature_disabled", "Excel AI Analysis is not switched on for this server.");
        return Task.CompletedTask;
    }
}

/// <summary>
/// Excel AI Analysis: status, sessions, settings and the data catalog. Every route
/// needs a permission; the service adds factory scope, session ownership and
/// the factory's role switches. See docs/excel-ai/.
/// </summary>
[ApiController]
[Route("api/excel-ai")]
[TypeFilter(typeof(ExcelAiEnabledFilter))]
public class ExcelAiController : ControllerBase
{
    private readonly IExcelAiService _svc;
    private readonly IExcelAiCatalogService _catalog;
    private readonly IExcelAiUploadService _uploads;
    private readonly IExcelAiRunService _runs;
    public ExcelAiController(IExcelAiService svc, IExcelAiCatalogService catalog, IExcelAiUploadService uploads, IExcelAiRunService runs)
    {
        _svc = svc; _catalog = catalog; _uploads = uploads; _runs = runs;
    }

    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The API's largest accepted upload body: the highest file size a factory may allow (25 MB), plus one byte.</summary>
    public const long MaxUploadBody = 25L * 1024 * 1024 + 1;

    private string Trace => AccessResults.TraceId(this);
    private IActionResult BadId() => AccessResults.Problem(this, StatusCodes.Status404NotFound, "Not found", "session_not_found", "Session not found.");
    private IActionResult BadDataset() => AccessResults.Problem(this, StatusCodes.Status404NotFound, "Not found", "dataset_not_found", "Dataset not found.");
    private IActionResult BadRun() => AccessResults.Problem(this, StatusCodes.Status404NotFound, "Not found", "run_not_found", "Run not found.");

    /// <summary>
    /// <see cref="AccessResults.From{T}"/>, plus the upload statuses: 413 file too large,
    /// 429 upload quota reached, 503 file storage unreachable.
    /// </summary>
    private IActionResult Out<T>(AccessResult<T> r, Func<T, string>? location = null) => r.Code switch
    {
        "file_too_large" when r.Outcome == AccessOutcome.Invalid =>
            AccessResults.Problem(this, StatusCodes.Status413PayloadTooLarge, "File too large", r.Code, r.Message),
        "session_file_limit" or "daily_upload_limit" =>
            AccessResults.Problem(this, StatusCodes.Status429TooManyRequests, "Upload limit reached", r.Code, r.Message),
        "storage_unavailable" =>
            AccessResults.Problem(this, StatusCodes.Status503ServiceUnavailable, "Storage unavailable", r.Code, r.Message),
        "too_many_runs" or "token_budget" when r.Outcome == AccessOutcome.Invalid =>
            AccessResults.Problem(this, StatusCodes.Status429TooManyRequests, "Limit reached", r.Code, r.Message),
        "model_not_configured" or "model_unavailable" or "busy" when r.Outcome == AccessOutcome.Invalid =>
            AccessResults.Problem(this, StatusCodes.Status503ServiceUnavailable, "Assistant unavailable", r.Code, r.Message),
        _ => AccessResults.From(this, r, location),
    };

    /// <summary>The assistant's health, the caller's capabilities in the factory and its limits.</summary>
    [HttpGet("status")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Status([FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _svc.StatusAsync(this.Caller(), factoryId, ct));

    // ── Sessions ────────────────────────────────────────────────────────────

    /// <summary>GET /api/excel-ai/sessions?factoryId=&amp;search=&amp;all=&amp;page=&amp;pageSize=</summary>
    [HttpGet("sessions")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Sessions([FromQuery] Guid? factoryId, [FromQuery] string? search, [FromQuery] bool all = false,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, CancellationToken ct = default) =>
        AccessResults.From(this, await _svc.ListSessionsAsync(this.Caller(), new ExcelAiSessionQuery(factoryId, search, all, page, pageSize, from, to), ct));

    [HttpPost("sessions")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> CreateSession([FromBody] ExcelAiSessionCreate body, CancellationToken ct) =>
        AccessResults.From(this, await _svc.CreateSessionAsync(this.Caller(), body, Trace, ct), s => $"/api/excel-ai/sessions/{s.Session.Id}");

    [HttpGet("sessions/{id}")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Session([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.GetSessionAsync(this.Caller(), g, ct)) : BadId();

    [HttpPut("sessions/{id}")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> RenameSession([FromRoute] string id, [FromBody] ExcelAiSessionRename body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.RenameSessionAsync(this.Caller(), g, body, Trace, ct)) : BadId();

    /// <summary>Soft delete (owner only); the audit log keeps who and when.</summary>
    [HttpDelete("sessions/{id}")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> DeleteSession([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.DeleteSessionAsync(this.Caller(), g, Trace, ct)) : BadId();

    // ── Data catalog ────────────────────────────────────────────────────────

    /// <summary>The internal data sources the caller may query here, with when each was last updated.</summary>
    [HttpGet("catalog")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Catalog([FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _catalog.CatalogAsync(this.Caller(), factoryId, ct));

    /// <summary>A source's allow-listed columns, ratios and fixed definitions.</summary>
    [HttpGet("catalog/{source}")]
    [RequirePermission(Permissions.ExcelAiQueryInternal)]
    public async Task<IActionResult> DescribeSource([FromRoute] string source, [FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _catalog.DescribeAsync(this.Caller(), source, factoryId, ct));

    /// <summary>A scoped, validated, read-only query over one source (metrics, group by, filters, period), run as the caller.</summary>
    [HttpPost("catalog/query")]
    [RequirePermission(Permissions.ExcelAiQueryInternal)]
    public async Task<IActionResult> Query([FromBody] ExcelAiQueryRequest body, CancellationToken ct) =>
        AccessResults.From(this, await _catalog.QueryAsync(this.Caller(), body, Trace, ct));

    // ── Uploads and datasets ────────────────────────────────────────────────

    /// <summary>An upload slot for one .xlsx or .csv file in one of the caller's sessions (permission, name, size and quotas checked).</summary>
    [HttpPost("uploads/init")]
    [RequirePermission(Permissions.ExcelAiUploadExternal)]
    public async Task<IActionResult> InitUpload([FromBody] ExcelAiUploadInit body, CancellationToken ct) =>
        Out(await _uploads.InitAsync(this.Caller(), body, Trace, ct), r => $"/api/excel-ai/datasets/{r.Dataset.Id}");

    /// <summary>The file's bytes as the request body, when the upload slot's mode is <c>api</c>.</summary>
    [HttpPut("uploads/{id}/content")]
    [RequirePermission(Permissions.ExcelAiUploadExternal)]
    [RequestSizeLimit(MaxUploadBody)]
    public async Task<IActionResult> UploadContent([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _uploads.ReceiveAsync(this.Caller(), g, Request.Body, Trace, ct)) : BadDataset();

    /// <summary>Checks, scans, parses and profiles the uploaded file. A refused file comes back with status REJECTED and a reason code.</summary>
    [HttpPost("uploads/{id}/complete")]
    [RequirePermission(Permissions.ExcelAiUploadExternal)]
    public async Task<IActionResult> CompleteUpload([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _uploads.CompleteAsync(this.Caller(), g, Trace, ct)) : BadDataset();

    /// <summary>GET /api/excel-ai/datasets?sessionId= — a session's files and snapshots.</summary>
    [HttpGet("datasets")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Datasets([FromQuery] Guid sessionId, CancellationToken ct) =>
        Out(await _uploads.ListAsync(this.Caller(), sessionId, ct));

    /// <summary>A dataset with its sheets, profile, proposed and confirmed mapping (viewing is audit-logged).</summary>
    [HttpGet("datasets/{id}")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Dataset([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _uploads.GetAsync(this.Caller(), g, Trace, ct)) : BadDataset();

    /// <summary>Confirms or edits one sheet's column mapping (owner only); returns the data-quality report.</summary>
    [HttpPost("datasets/{id}/mapping")]
    [RequirePermission(Permissions.ExcelAiUploadExternal)]
    public async Task<IActionResult> MapDataset([FromRoute] string id, [FromBody] ExcelAiMappingWrite body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _uploads.MapAsync(this.Caller(), g, body, Trace, ct)) : BadDataset();

    /// <summary>Deletes the file and everything derived from it (owner only; audit-logged).</summary>
    [HttpDelete("datasets/{id}")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> DeleteDataset([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _uploads.DeleteAsync(this.Caller(), g, Trace, ct)) : BadDataset();

    // ── Asking the assistant ────────────────────────────────────────────────

    /// <summary>
    /// Ask the assistant in one of the caller's sessions. With <c>Accept: text/event-stream</c> the answer streams as
    /// server-sent events (<c>run</c>, <c>step</c>, <c>block</c>, <c>clarification</c>, <c>error</c>, <c>done</c>; a comment
    /// every 15 s keeps proxies open); otherwise 201 with the run, to follow with GET runs/{id} or runs/{id}/events.
    /// The run goes on if the connection drops. 409 run_in_progress, 429 too_many_runs / token_budget, 503 model_not_configured / busy.
    /// </summary>
    [HttpPost("sessions/{id}/messages")]
    [RequirePermission(Permissions.ExcelAiRunAnalysis)]
    public async Task<IActionResult> Ask([FromRoute] string id, [FromBody] ExcelAiMessageWrite body, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var g)) return BadId();
        var r = await _runs.StartAsync(this.Caller(), g, body, Trace, ct);
        if (r.Outcome != AccessOutcome.Created || !WantsStream()) return Out(r, x => $"/api/excel-ai/runs/{x.Id}");
        await StreamAsync(r.Value!.Id, ct);
        return new EmptyResult();
    }

    /// <summary>Follow a run (again) as server-sent events: everything so far, then live until it ends.</summary>
    [HttpGet("runs/{id}/events")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> RunEvents([FromRoute] string id, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var g)) return BadRun();
        var r = await _runs.FindAsync(this.Caller(), g, ct);
        if (r.Outcome != AccessOutcome.Ok) return Out(r);
        await StreamAsync(g, ct);
        return new EmptyResult();
    }

    /// <summary>The run, its steps ("How I got this") and its answer. Also the polling fallback while it runs.</summary>
    [HttpGet("runs/{id}")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Run([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _runs.TraceAsync(this.Caller(), g, ct)) : BadRun();

    /// <summary>The run's steps with their timing, for the replay animation.</summary>
    [HttpGet("runs/{id}/replay")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> Replay([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _runs.ReplayAsync(this.Caller(), g, ct)) : BadRun();

    /// <summary>Stops a queued or running run (the person who asked only). 409 run_finished when it already ended.</summary>
    [HttpPost("runs/{id}/cancel")]
    [RequirePermission(Permissions.ExcelAiView)]
    public async Task<IActionResult> CancelRun([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _runs.CancelAsync(this.Caller(), g, Trace, ct)) : BadRun();

    /// <summary>The allocation proposal <c>base</c> (t2…) of your own run, for the scenario panel: its lines, window and ruleset.</summary>
    [HttpGet("runs/{id}/scenario")]
    [RequirePermission(Permissions.ExcelAiSimulate)]
    public async Task<IActionResult> ScenarioBase([FromRoute] string id, [FromQuery(Name = "base")] string? baseId, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _runs.ScenarioBaseAsync(this.Caller(), g, baseId, ct)) : BadRun();

    /// <summary>A what-if on that proposal (overtime, efficiency, operators, lines, material delay, quantity, date), worked out without the language model. Nothing is written.</summary>
    [HttpPost("runs/{id}/simulate")]
    [RequirePermission(Permissions.ExcelAiSimulate)]
    public async Task<IActionResult> Simulate([FromRoute] string id, [FromBody] ExcelAiSimulateRequest body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? Out(await _runs.SimulateAsync(this.Caller(), g, body, ct)) : BadRun();

    private bool WantsStream() =>
        Request.Headers.Accept.Any(a => a?.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase) == true);

    private async Task StreamAsync(Guid runId, CancellationToken ct)
    {
        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        // no-transform: proxies (and the Next.js server) must not compress or buffer the stream.
        Response.Headers.CacheControl = "no-cache, no-transform";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        try
        {
            await foreach (var e in _runs.FollowAsync(runId, ct))
            {
                var text = e.Event == "ping" ? ": ping\n\n" : $"event: {e.Event}\ndata: {JsonSerializer.Serialize(e.Data, EventJson)}\n\n";
                await Response.WriteAsync(text, ct);
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The browser left; the run carries on and can be followed again.
        }
    }

    // ── Settings (administrators) ───────────────────────────────────────────

    [HttpGet("settings")]
    [RequirePermission(Permissions.ExcelAiManageSettings)]
    public async Task<IActionResult> Settings([FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _svc.GetSettingsAsync(this.Caller(), factoryId, ct));

    [HttpPut("settings")]
    [RequirePermission(Permissions.ExcelAiManageSettings)]
    public async Task<IActionResult> UpdateSettings([FromBody] ExcelAiSettingsWrite body, CancellationToken ct) =>
        AccessResults.From(this, await _svc.UpdateSettingsAsync(this.Caller(), body, Trace, ct));
}
