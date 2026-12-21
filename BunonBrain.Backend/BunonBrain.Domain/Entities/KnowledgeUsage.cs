namespace BunonBrain.Domain.Entities;

/// <summary>
/// One PDF added to a company's Knowledge (or the shared library), counted
/// for that company's monthly usage. Not tied to the document row: deleting
/// the document keeps its usage, so deleting and adding again can't reset the
/// month. The page count comes from the PDF's text layer at upload; pages,
/// figures, tables and scanned pages are replaced by what the RAG service
/// actually read once it has processed the PDF (<see cref="Processed"/>).
/// </summary>
public class KnowledgeUsageEntry
{
    public long Id { get; set; }
    /// <summary>The Knowledge document this was (one entry per document).</summary>
    public string DocumentId { get; set; } = default!;
    /// <summary>The company; null for the shared library (counted, never limited).</summary>
    public Guid? FactoryId { get; set; }
    /// <summary>First day of the month it counts in (local time, Asia/Dhaka by default).</summary>
    public DateOnly Month { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    public int Pages { get; set; }
    public int Figures { get; set; }
    public int Tables { get; set; }
    public int ScannedPages { get; set; }
    /// <summary>True once the RAG service's own counts are in.</summary>
    public bool Processed { get; set; }
}

/// <summary>
/// A company's own monthly Knowledge limits, set by a platform administrator.
/// A null value uses the deployment's default (KNOWLEDGE_LIMIT_* settings);
/// 0 means no limit.
/// </summary>
public class KnowledgeUsageLimit
{
    public Guid FactoryId { get; set; }
    public int? MaxPdfs { get; set; }
    public int? MaxPages { get; set; }
    public int? MaxFigures { get; set; }
    public int? MaxScannedPages { get; set; }
    /// <summary>True: refuse new PDFs once a limit is reached. Null: the default (KNOWLEDGE_LIMITS_ENFORCE).</summary>
    public bool? Enforce { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string UpdatedBy { get; set; } = default!;
}
