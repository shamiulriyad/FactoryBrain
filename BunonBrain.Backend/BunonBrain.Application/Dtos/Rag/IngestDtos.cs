namespace BunonBrain.Application.Dtos.Rag;

/// <summary>
/// POST /api/rag/ingest body. The C# RAG ingest pipeline replaces the
/// frontend seed path: every doc the API receives here becomes a
/// <see cref="BunonBrain.Domain.Entities.ManualDocument"/> row
/// with one or more <see cref="BunonBrain.Domain.Entities.DocumentChunk"/>
/// children.
/// </summary>
public record RagIngestRequest(
    string Title,
    string? TitleBn,
    /// <summary>One of <c>manual | sop | compliance | faq</c>.</summary>
    string Source,
    List<string>? Tags,
    /// <summary>Plain text or markdown body. Max 200 KB.</summary>
    string Content,
    /// <summary>Optional canonical URL where this content is sourced from.</summary>
    string? Url,
    /// <summary>
    /// The company the document is for. Optional when the caller has one
    /// company. Left out by a platform administrator: the shared library,
    /// which every company's Ask searches.
    /// </summary>
    Guid? FactoryId = null
);

/// <summary>
/// 201 Created body for POST /api/rag/ingest. In degraded mode the
/// chunks are stored with <c>Embedding = null</c> /
/// <c>EmbeddingProvider = "pending"</c> and the response surfaces
/// <c>embedded = false</c> plus a <c>warning</c> field. The next
/// non-degraded startup or POST /api/rag/reindex embeds every
/// "pending" row.
/// </summary>
public record RagIngestResponse(
    string DocumentId,
    int Chunks,
    string Provider,
    string Model,
    int Dims,
    bool Embedded,
    string? Warning,
    /// <summary>A PDF upload to a company near or at its monthly Knowledge limits (warnings only unless enforced).</summary>
    List<string>? UsageWarnings = null
);

/// <summary>
/// One row of GET /api/rag/documents. Deliberately omits the
/// embedding vector — the column is a 384/–1536-d pgvector payload
/// and would balloon the list response for no UI use.
/// </summary>
public record DocumentListItem(
    string Id,
    string Title,
    string? TitleBn,
    string Source,
    List<string> Tags,
    int Chunks,
    string EmbeddingProvider,
    string EmbeddingModel,
    int Dims,
    bool IsDemo,
    DateTime CreatedAt,
    /// <summary>The owning company; null for the shared library.</summary>
    Guid? FactoryId = null,
    string? FactoryName = null,
    /// <summary>Copy in the Python RAG service that Ask searches: pending | synced | failed.</summary>
    string AskStatus = "pending",
    string? AskError = null,
    DateTime? AskSyncedAt = null,
    /// <summary>The uploaded PDF's file name; null for a text document.</summary>
    string? FileName = null,
    /// <summary>What the RAG service read from the PDF (null until it has).</summary>
    int? AskTables = null,
    int? AskFigures = null,
    int? AskScannedPages = null
);

public static class RagSources
{
    public const string Manual     = "manual";
    public const string Sop        = "sop";
    public const string Compliance = "compliance";
    public const string Faq        = "faq";

    public static bool IsValid(string? source) =>
        source is Manual or Sop or Compliance or Faq;
}