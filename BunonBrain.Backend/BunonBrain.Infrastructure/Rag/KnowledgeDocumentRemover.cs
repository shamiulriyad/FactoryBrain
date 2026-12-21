using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BunonBrain.Infrastructure.Rag;

/// <summary>How a request to delete a Knowledge document ended.</summary>
public enum KnowledgeRemoveOutcome
{
    Removed,
    /// <summary>No such document, or it belongs to a company the caller can't reach.</summary>
    NotFound,
    /// <summary>A shared-library document, and the caller may only manage their own company's.</summary>
    SharedLibrary,
    /// <summary>Ask's copy could not be removed (the RAG service is down); nothing was deleted.</summary>
    Unavailable,
}

public sealed record KnowledgeRemoveResult(KnowledgeRemoveOutcome Outcome, string? Title = null, string? Message = null);

/// <summary>
/// Deletes one Knowledge document everywhere it lives: Ask's copy in the RAG
/// service (chunks, pictures, cached answers), the database row with its
/// chunks, and the uploaded PDF.
/// <para>
/// Who may delete what follows <see cref="KnowledgeScope"/>: a company
/// document only by someone who reaches that company; the shared library every
/// company reads only by a holder of <see cref="Permissions.KnowledgeManage"/>
/// (platform). Another company's document answers "not found", so its
/// existence isn't revealed.
/// </para>
/// <para>
/// Ask's copy goes first: if the RAG service can't be reached nothing is
/// deleted and the caller tries again, so Ask never keeps answering from a
/// document that is gone from the Knowledge page.
/// </para>
/// </summary>
public sealed class KnowledgeDocumentRemover
{
    private readonly BunonBrainDbContext _db;
    private readonly IPyRagClient _rag;
    private readonly IKnowledgeFileStore _files;
    private readonly ILogger<KnowledgeDocumentRemover> _log;

    public KnowledgeDocumentRemover(BunonBrainDbContext db, IPyRagClient rag, IKnowledgeFileStore files, ILogger<KnowledgeDocumentRemover> log)
    { _db = db; _rag = rag; _files = files; _log = log; }

    public async Task<KnowledgeRemoveResult> RemoveAsync(AccessContext caller, string documentId, string? traceId, CancellationToken ct)
    {
        var doc = await _db.ManualDocuments.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (doc is null) return new(KnowledgeRemoveOutcome.NotFound);
        if (doc.FactoryId is { } companyId)
        {
            if (!OpsScope.CanReach(caller, companyId)) return new(KnowledgeRemoveOutcome.NotFound);
        }
        else if (!caller.Has(Permissions.KnowledgeManage))
        {
            return new(KnowledgeRemoveOutcome.SharedLibrary, doc.TitleEn);
        }

        var shared = doc.FactoryId is null;
        try
        {
            await _rag.DeleteDocumentAsync(_rag.Options.CollectionFor(doc.FactoryId), doc.Id, shared, ct);
        }
        catch (PyRagUnavailableException ex)
        {
            _log.LogWarning("Knowledge document {DocId} not deleted: Ask's copy could not be removed ({Reason}).", doc.Id, ex.Message);
            return new(KnowledgeRemoveOutcome.Unavailable, doc.TitleEn,
                "Ask's copy of this document could not be removed right now, so nothing was deleted. Try again in a minute.");
        }

        var fileKey = doc.FileKey;
        _db.ManualDocuments.Remove(doc);   // its chunks go with it (cascade)
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "knowledge.document.deleted", "knowledge_document", doc.Id,
            from: shared ? "shared" : "company", to: null,
            reason: $"Deleted \"{doc.TitleEn}\"{(doc.FileName is { } f ? $" ({f})" : "")}.",
            traceId: traceId, factoryId: doc.FactoryId));
        await _db.SaveChangesAsync(ct);

        // After the row is gone: a file left behind is only storage, never an answer.
        if (fileKey is not null)
        {
            try { await _files.DeleteAsync(fileKey, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Knowledge document {DocId} deleted, but its PDF {Key} could not be removed from the file store.", doc.Id, fileKey);
            }
        }
        _log.LogInformation("Knowledge document {DocId} deleted ({Store}).", doc.Id, shared ? "shared library" : "company store");
        return new(KnowledgeRemoveOutcome.Removed, doc.TitleEn);
    }
}
