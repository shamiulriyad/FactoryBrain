namespace BunonBrain.Application.Dtos.Rag;

/// <summary>
/// One measured quantity for a month: <c>pdfs</c>, <c>pages</c>, <c>figures</c>
/// (charts, diagrams, pictures) or <c>scannedPages</c>.
/// <c>State</c>: <c>ok</c>, <c>warning</c> (at or above the warning share of the
/// limit), <c>reached</c> (at or above the limit) or <c>unlimited</c> (limit 0).
/// </summary>
public sealed record KnowledgeUsageMetric(string Key, string Label, int Used, int Limit, int? Percent, string State);

/// <summary>A company's own limits: null uses the deployment default, 0 is no limit.</summary>
public sealed record KnowledgeUsageLimitsDto(int? MaxPdfs, int? MaxPages, int? MaxFigures, int? MaxScannedPages, bool? Enforce);

/// <summary>One company's Knowledge usage for one month, with its limits.</summary>
public sealed record KnowledgeUsageReport(
    Guid FactoryId,
    string FactoryCode,
    string FactoryName,
    /// <summary>yyyy-MM, in the deployment's local time (Asia/Dhaka by default).</summary>
    string Month,
    /// <summary>True: new PDFs are refused while a limit is reached. False: warnings only.</summary>
    bool Enforced,
    int WarnPercent,
    List<KnowledgeUsageMetric> Metrics,
    List<string> Warnings,
    bool UploadsBlocked,
    /// <summary>PDFs Ask hasn't read yet: their figures and scanned pages aren't counted until it has.</summary>
    int PendingPdfs,
    KnowledgeUsageLimitsDto Overrides);

/// <summary>PUT /api/rag/usage/limits/{factoryId}: every field optional; null clears it back to the default.</summary>
public sealed record KnowledgeUsageLimitsRequest(int? MaxPdfs, int? MaxPages, int? MaxFigures, int? MaxScannedPages, bool? Enforce);
