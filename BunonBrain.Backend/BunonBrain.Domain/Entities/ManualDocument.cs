using Pgvector;

namespace BunonBrain.Domain.Entities;

/// <summary>
/// Manual knowledge doc surfaced to Ask BunonBrain. Mirrors
/// <c>src/data/manuals.ts::ManualDocT</c>.
/// </summary>
public class ManualDocument
{
    public string Id { get; set; } = default!;       // "doc-1"
    public string TitleEn { get; set; } = default!;
    public string TitleBn { get; set; } = default!;
    public List<string> Tags { get; set; } = new();
    public string BodyEn { get; set; } = default!;
    public string BodyBn { get; set; } = default!;
    public string Source { get; set; } = "manual";  // "manual" | "sensor_log" | "sop" | "compliance" | "faq"
    public string Department { get; set; } = "general";
    public string Category { get; set; } = "manuals";

    /// <summary>
    /// Canonical URL where the doc was sourced from (RAG ingest payload).
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// True when the row was inserted by <c>DbInitializer</c> as part of
    /// the demo corpus. The UI uses this to label "Demo" tiles so the
    /// operator can distinguish them from docs that came in via
    /// POST /api/rag/ingest.
    /// </summary>
    public bool IsDemo { get; set; } = false;

    /// <summary>UTC wall-clock ingestion timestamp.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Embedding metadata columns are added by the AddEmbeddingMetadata
    // migration. They're required in the C# model (with safe defaults) so
    // RagService + DbInitializer can stamp them after every reindex.
    public string EmbeddingProvider { get; set; } = "local";
    public string EmbeddingModel { get; set; } = "hash-md5";
    public int Dims { get; set; } = 384;

    /// <summary>
    /// The company this document belongs to. Null: BunonBrain's shared library,
    /// which every company's Ask searches. A company's own document is only
    /// ever searched for that company.
    /// </summary>
    public Guid? FactoryId { get; set; }

    // Copy in the Python RAG service (what Ask and agents search), kept by
    // KnowledgeAskSyncWorker: pending → synced, or failed (retried later).
    public string AskStatus { get; set; } = KnowledgeAskStatus.Pending;
    public int? AskChunks { get; set; }
    public string? AskError { get; set; }
    public int AskAttempts { get; set; }
    public DateTime? AskNextAttemptAt { get; set; }
    public DateTime? AskSyncedAt { get; set; }

    // An uploaded PDF (null for a text document). The original stays in the
    // knowledge file store (IKnowledgeFileStore) so the copy in the RAG service
    // can be resent; that service reads its text, tables, figures and scanned
    // pages. BodyEn then holds the PDF's text layer, for the page preview and
    // the legacy pgvector index.
    public string? FileName { get; set; }
    public string? FileKey { get; set; }
    public long? FileBytes { get; set; }

    // What the RAG service found in the PDF, from its last successful copy.
    public int? AskTables { get; set; }
    public int? AskFigures { get; set; }
    public int? AskScannedPages { get; set; }

    public List<DocumentChunk> Chunks { get; set; } = new();
}

/// <summary>Values of <see cref="ManualDocument.AskStatus"/>.</summary>
public static class KnowledgeAskStatus
{
    public const string Pending = "pending";
    public const string Synced  = "synced";
    public const string Failed  = "failed";
}

public class DocumentChunk
{
    public string Id { get; set; } = default!;       // "doc-1::chunk-1"
    public string DocumentId { get; set; } = default!;
    public string Title { get; set; } = default!;
    public string Department { get; set; } = "general";
    public string Category { get; set; } = "manuals";
    public List<string> Tags { get; set; } = new();
    public string Text { get; set; } = default!;
    // Null when the chunk hasn't been embedded yet — either because the
    // ingest ran in degraded mode (EmbeddingProvider="pending") or because
    // the embedding call failed mid-batch. The reindex pipeline, hybrid
    // search, and /api/rag/status pendingCount all tolerate null. Storing
    // null here keeps pgvector from receiving the zero-length empty vector
    // the old code used to fill in as a sentinel.
    public Vector? Embedding { get; set; }
    public int Ordinal { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}