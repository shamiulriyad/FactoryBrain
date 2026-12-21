using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BunonBrain.Infrastructure.Rag;

/// <summary>
/// Copies Knowledge page documents into the Python RAG service, which is what
/// Ask and agents search. A company's document goes to that company's own
/// store; a shared-library document (no company) to the shared store every
/// company's questions search too. Each document carries its own status
/// (<see cref="ManualDocument.AskStatus"/>), so a failure (the free-plan
/// service asleep, a quota) is simply retried later. An uploaded PDF is sent as
/// the PDF itself (from <see cref="IKnowledgeFileStore"/>), so the service also
/// reads its tables, figures and scanned pages; a text document as its text.
/// </summary>
public sealed class KnowledgeAskSync
{
    /// <summary>Documents sent per pass; the rest wait for the next one.</summary>
    public const int BatchSize = 20;
    private const int MaxErrorLength = 500;

    private readonly IPyRagClient _rag;
    private readonly IKnowledgeFileStore _files;
    private readonly ILogger<KnowledgeAskSync> _log;
    private readonly KnowledgeUsageOptions _usage;
    private readonly SemaphoreSlim _nudge = new(0, 1);

    public KnowledgeAskSync(IPyRagClient rag, IKnowledgeFileStore files, KnowledgeUsageOptions usage, ILogger<KnowledgeAskSync> log)
    { _rag = rag; _files = files; _usage = usage; _log = log; }

    /// <summary>Wake the worker now (a document was just added) instead of at its next sweep.</summary>
    public void Nudge()
    {
        if (_nudge.CurrentCount == 0)
        {
            try { _nudge.Release(); } catch (SemaphoreFullException) { }
        }
    }

    /// <summary>Waits for <see cref="Nudge"/> or <paramref name="timeout"/>, whichever comes first.</summary>
    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _nudge.WaitAsync(timeout, ct);

    /// <summary>
    /// One pass: sends every document not yet in the service whose retry time
    /// has come. Returns how many were sent successfully.
    /// </summary>
    public async Task<int> SyncDueAsync(BunonBrainDbContext db, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var due = await db.ManualDocuments
            .Where(d => d.AskStatus != KnowledgeAskStatus.Synced && (d.AskNextAttemptAt == null || d.AskNextAttemptAt <= now))
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var doc in due)
        {
            var collection = _rag.Options.CollectionFor(doc.FactoryId);
            var title = string.IsNullOrWhiteSpace(doc.TitleEn) ? doc.TitleBn : doc.TitleEn;
            var text = string.Join("\n\n", new[] { doc.BodyEn, doc.BodyBn }.Where(b => !string.IsNullOrWhiteSpace(b)));
            var unreachable = false;
            try
            {
                if (doc.FileKey is { } key)
                {
                    var pdf = await _files.ReadAsync(key, ct)
                        // Gone from the store: resending can't help, so wait as for a refused document.
                        ?? throw new PyRagUnavailableException("The uploaded PDF is missing from the file store; upload it again.", 404);
                    var result = await _rag.PutPdfDocumentAsync(collection, doc.Id, doc.FileName ?? $"{doc.Id}.pdf", pdf, shared: doc.FactoryId is null, ct);
                    doc.AskChunks = result.Chunks;
                    doc.AskTables = result.Tables;
                    doc.AskFigures = result.Figures;
                    doc.AskScannedPages = result.ScannedPages;
                    // The company's monthly usage: what Ask actually read from it.
                    await KnowledgeUsageService.ApplyProcessedAsync(db, _usage, doc, result, ct);
                }
                else
                {
                    doc.AskChunks = await _rag.PutTextDocumentAsync(collection, doc.Id, title ?? doc.Id, text, shared: doc.FactoryId is null, ct);
                }
                doc.AskStatus = KnowledgeAskStatus.Synced;
                doc.AskError = null;
                doc.AskNextAttemptAt = null;
                doc.AskSyncedAt = DateTime.UtcNow;
                sent++;
            }
            catch (PyRagUnavailableException ex)
            {
                doc.AskAttempts++;
                doc.AskStatus = KnowledgeAskStatus.Failed;
                doc.AskError = ex.Message.Length > MaxErrorLength ? ex.Message[..MaxErrorLength] : ex.Message;
                doc.AskNextAttemptAt = DateTime.UtcNow + RetryDelay(ex.Status, doc.AskAttempts);
                // Down or unreachable: the other documents would fail the same way now.
                unreachable = ex.Status is null;
                _log.LogWarning("Knowledge document {DocId} not copied to the RAG service (attempt {Attempt}): {Reason}", doc.Id, doc.AskAttempts, doc.AskError);
            }
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Deleted on the Knowledge page while it was being copied: the delete
                // removed Ask's copy before this upload finished, so remove it again.
                db.Entry(doc).State = EntityState.Detached;
                if (doc.AskStatus == KnowledgeAskStatus.Synced) sent--;
                await RemoveOrphanAsync(collection, doc.Id, doc.FactoryId is null, ct);
            }
            if (unreachable) break;
        }
        if (sent > 0) _log.LogInformation("Copied {Count} Knowledge document(s) to the RAG service.", sent);
        return sent;
    }

    private async Task RemoveOrphanAsync(string collection, string documentId, bool shared, CancellationToken ct)
    {
        try
        {
            await _rag.DeleteDocumentAsync(collection, documentId, shared, ct);
            _log.LogInformation("Knowledge document {DocId} was deleted while it was copied to Ask; its copy was removed.", documentId);
        }
        catch (PyRagUnavailableException ex)
        {
            _log.LogWarning("Knowledge document {DocId} was deleted while it was copied to Ask, and its copy could not be removed: {Reason}", documentId, ex.Message);
        }
    }

    /// <summary>
    /// 1, 2, 4 … minutes, at most an hour. A document the service refuses
    /// outright (bad request, too large) waits a week: sending the same text
    /// again won't change the answer.
    /// </summary>
    internal static TimeSpan RetryDelay(int? status, int attempts)
    {
        if (status is 400 or 404 or 413 or 422) return TimeSpan.FromDays(7);
        var minutes = Math.Min(60, Math.Pow(2, Math.Max(0, attempts - 1)));
        return TimeSpan.FromMinutes(minutes);
    }
}

/// <summary>Runs <see cref="KnowledgeAskSync"/> every few minutes, and at once when a document is added.</summary>
public sealed class KnowledgeAskSyncWorker : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Sweep = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopes;
    private readonly KnowledgeAskSync _sync;
    private readonly ILogger<KnowledgeAskSyncWorker> _log;

    public KnowledgeAskSyncWorker(IServiceScopeFactory scopes, KnowledgeAskSync sync, ILogger<KnowledgeAskSyncWorker> log)
    { _scopes = scopes; _sync = sync; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartDelay, stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
                // A full batch means more are waiting: go again straight away.
                while (await _sync.SyncDueAsync(db, stoppingToken) == KnowledgeAskSync.BatchSize) { }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _log.LogError(ex, "Knowledge copy to the RAG service failed; trying again at the next sweep.");
            }
            try { await _sync.WaitAsync(Sweep, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
