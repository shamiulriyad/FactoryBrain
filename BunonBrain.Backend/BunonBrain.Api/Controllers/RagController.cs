using BunonBrain.Api.Authorization;
using BunonBrain.Application.Access;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Application.Dtos.Rag;
using BunonBrain.Application.Validation;
using BunonBrain.Infrastructure.Merchandising;
using BunonBrain.Api.Middleware;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Dtos.Settings;
using BunonBrain.Application.Settings;
using BunonBrain.Infrastructure.Rag;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Admin endpoints for the RAG index.
/// <list type="bullet">
///   <item>
///     <c>GET /api/rag/reindex/plan</c> (Admin) reports what a reindex with
///     the current settings would do — documents, chunks, column
///     dimensions, size and cost — without calling any provider.
///     <c>POST /api/rag/reindex</c> (Admin) runs it only with
///     <c>{ confirmPlanId }</c> matching that plan (428 without it, 409 when
///     the plan is stale). A provider failure aborts before any write; a
///     database failure rolls everything back.
///   </item>
///   <item>
///     <c>POST /api/rag/ingest</c> validates the body with
///     <see cref="Validators.RagIngestRequestValidator"/>, chunks with
///     the domain-aware <see cref="TextChunker"/>, embeds with the
///     active configured embedder, and stores the row + chunks under
///     <c>manual_documents</c>. In degraded mode the chunks are stored
///     with <c>EmbeddingProvider = "pending"</c> so a subsequent reindex
///     can fill them in; the response surfaces
///     <c>embedded = false</c> + a <c>warning</c>.
///   </item>
///   <item>
///     <c>GET /api/rag/documents</c> returns the manual-doc index without
///     embedding vectors. Supports <c>?source=</c> filtering.
///   </item>
///   <item>
///     <c>GET /api/rag/status</c> returns
///     <c>{ configuredProvider, activeProvider, model, dims, storedDims, degraded, lastProbeAt, lastProbeOk, pendingCount }</c>.
///     No key or key fragment is ever exposed. <c>activeProvider</c>
///     always reports <c>"local"</c> when <c>degraded</c> is true.
///   </item>
/// </list>
/// </summary>
[ApiController]
[Route("api/rag")]
public class RagController : ControllerBase
{
    private readonly IRagService _rag;
    private readonly EmbeddingProviderResolver _resolver;
    private readonly EmbeddingColumnAdmin _admin;
    private readonly EmbeddingReindexService _reindex;
    private readonly IAiSettingsProvider _settings;
    private readonly BunonBrainDbContext _db;
    private readonly KnowledgeAskSync _askSync;
    private readonly IKnowledgeFileStore _files;
    private readonly KnowledgeFileOptions _fileOptions;
    private readonly ILogger<RagController> _log;

    public RagController(
        IRagService rag,
        EmbeddingProviderResolver resolver,
        EmbeddingColumnAdmin admin,
        EmbeddingReindexService reindex,
        IAiSettingsProvider settings,
        BunonBrainDbContext db,
        KnowledgeAskSync askSync,
        IKnowledgeFileStore files,
        KnowledgeFileOptions fileOptions,
        ILogger<RagController> log)
    {
        _rag = rag; _resolver = resolver; _admin = admin;
        _reindex = reindex; _settings = settings;
        _db = db; _askSync = askSync; _files = files; _fileOptions = fileOptions; _log = log;
    }

    /// <summary>
    /// GET /api/rag/reindex/plan — what a reindex with the current embedding
    /// settings would embed, and what it would cost. No provider calls.
    /// </summary>
    [HttpGet("reindex/plan")]
    [RequirePermission(Permissions.KnowledgeManage)]
    public async Task<IActionResult> ReindexPlan(CancellationToken ct)
        => SettingsResults.ToResult(this, await _reindex.PlanAsync(null, ct));

    /// <summary>
    /// POST /api/rag/reindex — re-embeds the documents in a reviewed plan
    /// with the current settings. Requires <c>{ "confirmPlanId": "…" }</c>.
    /// All-or-nothing: a provider failure stops before any write, and a
    /// database failure rolls the column, vectors and audit record back.
    /// </summary>
    [HttpPost("reindex")]
    [RequirePermission(Permissions.KnowledgeManage)]
    public async Task<IActionResult> Reindex([FromBody] ReindexRequest? body, CancellationToken ct)
    {
        try
        {
            var result = await _reindex.ReindexAsync(body?.ConfirmPlanId, SettingsResults.Actor(User), SettingsResults.TraceId(HttpContext), ct);
            return SettingsResults.ToResult(this, result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AiSettingsUnavailableException)
        {
            // Database error: logged with the exception; the response carries
            // only a stable message and the trace id to look it up with.
            _log.LogError(ex, "Reindex failed and was rolled back.");
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                error = "DatabaseError",
                details = "Reindex failed and was rolled back; no stored vectors or settings were changed. See the server log for this trace id.",
                traceId = SettingsResults.TraceId(HttpContext)
            });
        }
    }

    /// <summary>
    /// POST /api/rag/ingest — validate the body, chunk it with the
    /// domain-aware chunker, embed each chunk with the configured
    /// embedder, and persist a new <c>ManualDocument</c> row + its
    /// <c>DocumentChunk</c> children.
    ///
    /// <para>
    /// In degraded mode the chunks are stored with
    /// <c>EmbeddingProvider = "pending"</c> and <c>Embedding = null</c>
    /// so a later Admin-confirmed reindex (POST /api/rag/reindex) can fill
    /// them in. The response surfaces <c>embedded = false</c> + a
    /// human-readable <c>warning</c>.
    /// </para>
    /// </summary>
    [HttpPost("ingest")]
    [RequirePermission(Permissions.KnowledgeManage, Permissions.KnowledgeCompanyManage)]
    public async Task<IActionResult> Ingest([FromBody] RagIngestRequest body, CancellationToken ct)
    {
        // Step 51: body validation runs in the global FluentValidationFilter
        // (registered in Program.cs); on failure it short-circuits with a
        // 400 ValidationProblemDetails (RFC 7807 with an errors map) before
        // this method runs.
        // The caller's company (or the one chosen); only a platform
        // administrator can add to the shared library every company reads.
        var (factoryId, scopeError) = await DocumentScopeAsync(body!.FactoryId, ct);
        if (scopeError is not null) return scopeError;

        var outcome = await _rag.IngestAsync(new IngestInput(
            Title:   body!.Title.Trim(),
            TitleBn: string.IsNullOrWhiteSpace(body.TitleBn) ? null : body.TitleBn.Trim(),
            Source:  body.Source.Trim().ToLowerInvariant(),
            Tags:    body.Tags ?? new List<string>(),
            Content: body.Content,
            Url:     string.IsNullOrWhiteSpace(body.Url) ? null : body.Url.Trim(),
            IsDemo:  false,
            FactoryId: factoryId), ct);
        // Copy it to the store Ask searches now rather than at the next sweep.
        _askSync.Nudge();

        _log.LogInformation(
            "Ingested {DocId}: {Chunks} chunks (provider={Provider} model={Model} dims={Dims} embedded={Embedded}).",
            outcome.DocumentId, outcome.Chunks, outcome.Provider, outcome.Model, outcome.Dims, outcome.Embedded);

        return StatusCode(StatusCodes.Status201Created, new RagIngestResponse(
            outcome.DocumentId,
            outcome.Chunks,
            outcome.Provider,
            outcome.Model,
            outcome.Dims,
            outcome.Embedded,
            outcome.Warning));
    }

    /// <summary>Pages read from an uploaded PDF's text layer, for the page preview and the legacy index.</summary>
    private const int MaxPdfPages = 2000;

    /// <summary>
    /// POST /api/rag/ingest-pdf (multipart: <c>file</c>, <c>title</c>?, <c>titleBn</c>?,
    /// <c>source</c>?, <c>tags</c>? comma-separated, <c>url</c>?, <c>factoryId</c>?) — add a PDF
    /// to the Knowledge library. The original is kept in the knowledge file store and sent
    /// to the Python RAG service, which reads its text, tables, charts, diagrams, pictures
    /// and scanned pages for Ask. The PDF's own text layer becomes the document body here
    /// (a placeholder for a scan, which only the RAG service can read).
    /// </summary>
    [HttpPost("ingest-pdf")]
    [RequirePermission(Permissions.KnowledgeManage, Permissions.KnowledgeCompanyManage)]
    [RequestSizeLimit(510L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 510L * 1024 * 1024)]
    // One form model, not loose IFormFile parameters: those make [ApiController] add a
    // multipart routing constraint that answers 415 before the permission check runs.
    public async Task<IActionResult> IngestPdf([FromForm] KnowledgePdfForm form, [FromServices] KnowledgeUsageService usage, CancellationToken ct)
    {
        var (file, title, titleBn, source, tags, url, factoryId) =
            (form.File, form.Title, form.TitleBn, form.Source, form.Tags, form.Url, form.FactoryId);
        IActionResult Bad(string field, string message) =>
            BadRequest(new { error = "validation_failed", message, errors = new Dictionary<string, string[]> { [field] = new[] { message } } });

        if (file is null || file.Length == 0) return Bad("file", "Choose a PDF file.");
        if (file.Length > _fileOptions.MaxPdfBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new
            {
                error = "file_too_large",
                message = $"The PDF is larger than {_fileOptions.MaxPdfBytes / (1024 * 1024)} MB.",
            });
        var fileName = Path.GetFileName(file.FileName ?? "");
        if (!fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return Bad("file", "Only .pdf files can be uploaded here.");
        if (fileName.Length > 255) fileName = fileName[^255..];

        var docTitle = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fileName).Trim() : title.Trim();
        if (docTitle.Length is 0 or > 280) return Bad("title", "The title must be 1 to 280 characters.");
        if (titleBn is { Length: > 280 }) return Bad("titleBn", "The Bangla title can be at most 280 characters.");
        var docSource = string.IsNullOrWhiteSpace(source) ? RagSources.Manual : source.Trim().ToLowerInvariant();
        if (!RagSources.IsValid(docSource)) return Bad("source", "source must be one of: manual, sop, compliance, faq");
        var tagList = (tags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (tagList.Count > 32 || tagList.Any(t => t.Length > 64)) return Bad("tags", "At most 32 tags of up to 64 characters.");
        var docUrl = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        if (docUrl is not null && (docUrl.Length > 2048 || !Uri.TryCreate(docUrl, UriKind.Absolute, out _)))
            return Bad("url", "url: must be an absolute URL");

        var (scope, scopeError) = await DocumentScopeAsync(factoryId, ct);
        if (scopeError is not null) return scopeError;

        // The company's monthly limits: a warning near them; refused only when enforced and reached.
        List<string>? usageWarnings = null;
        if (scope is { } company && await usage.CheckUploadAsync(company, ct) is { } check)
        {
            if (check.UploadsBlocked)
                return StatusCode(StatusCodes.Status429TooManyRequests, new
                {
                    error = "usage_limit_reached",
                    message = "This company has reached a monthly Knowledge limit, so new PDFs are refused until next month. " + string.Join(" ", check.Warnings),
                    usage = check,
                });
            if (check.Warnings.Count > 0) usageWarnings = check.Warnings;
        }

        byte[] bytes;
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await file.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
            return Bad("file", "That file is not a valid PDF.");

        // The text layer, for the document body. A scan has none: Ask's service reads it with its vision model.
        string text;
        var pageCount = 0;
        try
        {
            var parsed = DocumentTextParser.Parse(bytes, "pdf", MaxPdfPages, RagIngestRequestValidator.MaxContentBytes);
            text = string.Join("\n\n", parsed.Pages.Select(p => p.Text.Trim()).Where(t => t.Length > 0));
            pageCount = parsed.PageCount;
        }
        catch (DocumentParseException ex) when (ex.Code is DocumentParseException.NoText or DocumentParseException.OcrRequired)
        {
            text = "";
        }
        catch (DocumentParseException ex)
        {
            return UnprocessableEntity(new { error = ex.Code, message = ex.Message });
        }
        if (string.IsNullOrWhiteSpace(text))
            text = $"{docTitle}: a scanned PDF. Its pages are read for Ask by the RAG service.";

        var key = await _files.SaveAsync(bytes, ct);
        IngestOutcome outcome;
        try
        {
            outcome = await _rag.IngestAsync(new IngestInput(
                Title: docTitle, TitleBn: string.IsNullOrWhiteSpace(titleBn) ? null : titleBn.Trim(),
                Source: docSource, Tags: tagList, Content: text, Url: docUrl, IsDemo: false, FactoryId: scope,
                FileName: fileName, FileKey: key, FileBytes: bytes.LongLength), ct);
        }
        catch
        {
            await _files.DeleteAsync(key, CancellationToken.None);
            throw;
        }
        // Counted before the sync is woken, so its reading updates this entry instead of racing it.
        try
        {
            await usage.RecordUploadAsync(outcome.DocumentId, scope, pageCount, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The document is stored; a missed count must not turn that into an error.
            _log.LogWarning(ex, "Knowledge usage for PDF {DocId} not recorded at upload; the sync records it.", outcome.DocumentId);
        }
        _askSync.Nudge();

        _log.LogInformation("Ingested PDF {DocId} ({Bytes} bytes, {Chunks} text chunks); queued for the RAG service.",
            outcome.DocumentId, bytes.Length, outcome.Chunks);
        return StatusCode(StatusCodes.Status201Created, new RagIngestResponse(
            outcome.DocumentId, outcome.Chunks, outcome.Provider, outcome.Model, outcome.Dims, outcome.Embedded, outcome.Warning, usageWarnings));
    }

    /// <summary>
    /// The company a new document is for (see <see cref="KnowledgeScope"/>), or the
    /// error to answer. Only a holder of <c>knowledge.manage</c> (platform) adds to the
    /// shared library every company reads; a company manager always adds to a company.
    /// </summary>
    private async Task<(Guid? Scope, IActionResult? Error)> DocumentScopeAsync(Guid? wanted, CancellationToken ct)
    {
        var caller = this.Caller();
        try
        {
            var scope = await KnowledgeScope.ResolveAsync(_db, caller, wanted, forDocument: true, ct);
            if (scope is null && !caller.Has(Permissions.KnowledgeManage))
                return (null, StatusCode(StatusCodes.Status403Forbidden, new
                {
                    error = "shared_library",
                    message = "Only BunonBrain's platform administrators add to the shared library. Choose your company.",
                }));
            return (scope, null);
        }
        catch (KnowledgeScopeException ex)
        {
            return (null, StatusCode(ex.Status, new { error = ex.Code, message = ex.Message }));
        }
    }

    /// <summary>
    /// DELETE /api/rag/documents/{id}: removes a Knowledge document everywhere: Ask's
    /// copy (chunks, pictures, cached answers), the row and its chunks, and the PDF.
    /// A company manager deletes only their own company's documents (another
    /// company's answers 404); the shared library needs <c>knowledge.manage</c> (403).
    /// 503 when Ask's copy can't be removed: then nothing is deleted.
    /// </summary>
    [HttpDelete("documents/{id}")]
    [RequirePermission(Permissions.KnowledgeManage, Permissions.KnowledgeCompanyManage)]
    public async Task<IActionResult> DeleteDocument(string id, [FromServices] KnowledgeDocumentRemover remover, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128)
            return NotFound(new { error = "document_not_found", message = "That document was not found." });
        var result = await remover.RemoveAsync(this.Caller(), id, System.Diagnostics.Activity.Current?.Id ?? HttpContext.TraceIdentifier, ct);
        return result.Outcome switch
        {
            KnowledgeRemoveOutcome.Removed => NoContent(),
            KnowledgeRemoveOutcome.SharedLibrary => StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "shared_library",
                message = "This document is in the shared library every company reads; only BunonBrain's platform administrators can remove it.",
            }),
            KnowledgeRemoveOutcome.Unavailable => StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "rag_unavailable",
                message = result.Message,
            }),
            _ => NotFound(new { error = "document_not_found", message = "That document was not found." }),
        };
    }

    /// <summary>
    /// GET /api/rag/documents — the shared library plus the caller's own
    /// companies' documents (every company's for a platform administrator),
    /// optionally filtered by <c>?source=</c>. Embedding vectors are never
    /// returned. Newest rows first. Readable by Ask users and by company
    /// document managers (who may not use Ask themselves).
    /// </summary>
    [HttpGet("documents")]
    [RequirePermission(Permissions.KnowledgeView, Permissions.KnowledgeCompanyManage)]
    public async Task<IActionResult> ListDocuments([FromQuery] string? source, CancellationToken ct)
    {
        var caller = this.Caller();
        var docs = await _rag.ListDocumentsAsync(source, caller.IsPlatform ? null : caller.FactoryIds.ToList(), ct);
        return Ok(docs);
    }

    /// <summary>
    /// GET /api/rag/status — shows the active and configured embedder
    /// config plus the most-recent probe state and the number of rows
    /// that would be re-embedded by the next reindex. Never includes
    /// the API key or a key fragment.
    /// </summary>
    [HttpGet("status")]
    [RequirePermission(Permissions.KnowledgeView, Permissions.KnowledgeCompanyManage)]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        await _settings.GetAsync(ct);
        var r   = _resolver.Resolve();
        var cfg = r.Configured;
        var act = r.Active;
        var isDegraded = _resolver.IsDegraded;
        var activeProviderForStatus = isDegraded ? "local" : act.Provider;
        int storedDims;
        try
        {
            storedDims = _admin.ProbeLiveColumnDim() ?? act.Dims;
        }
        catch
        {
            storedDims = act.Dims;
        }
        int pendingCount = ComputePendingCount(cfg);
        return Ok(new
        {
            configuredProvider = cfg.Provider,
            activeProvider     = activeProviderForStatus,
            model              = act.Model,
            dims               = act.Dims,
            storedDims         = storedDims,
            degraded           = isDegraded,
            lastProbeAt        = _resolver.LastProbeAtUtc,
            lastProbeOk        = _resolver.LastProbeOk,
            pendingCount       = pendingCount
        });
    }

    private int ComputePendingCount(EmbeddingConfig configured)
    {
        // Count every document that the next non-degraded reindex would
        // touch: stored provider is "pending", stored provider/model/dims
        // disagrees with the active configured embedder, OR any chunk has
        // a null Embedding (the reindex pipeline will fill those in).
        //
        // When the resolver is degraded we still emit a count: any doc
        // stamped "pending" or with a null chunk embedding is a backlog
        // item the next healthy reindex will process. Docs whose stored
        // metadata matches the configured embedder (the only thing a
        // healthy run could compare against) simply don't match those
        // first three clauses and fall out of the count — same as before.
        try
        {
            return _db.ManualDocuments.AsNoTracking()
                .Where(d => d.EmbeddingProvider == "pending"
                         || d.EmbeddingProvider != configured.Provider
                         || d.EmbeddingModel    != configured.Model
                         || d.Dims              != configured.Dims
                         || d.Chunks.Any(c => c.Embedding == null))
                .Count();
        }
        catch
        {
            return 0;
        }
    }
}

/// <summary>The multipart form of POST /api/rag/ingest-pdf.</summary>
public sealed class KnowledgePdfForm
{
    public IFormFile? File { get; set; }
    public string? Title { get; set; }
    public string? TitleBn { get; set; }
    public string? Source { get; set; }
    /// <summary>Comma-separated.</summary>
    public string? Tags { get; set; }
    public string? Url { get; set; }
    public Guid? FactoryId { get; set; }
}
