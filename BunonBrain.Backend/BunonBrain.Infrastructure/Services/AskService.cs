using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Ask;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Rag;

namespace BunonBrain.Infrastructure.Services;

/// <summary>
/// POST /api/ask. Every answer comes from the Python RAG service
/// (<see cref="IPyRagClient"/>): it retrieves from Qdrant, has Gemini answer
/// from those chunks only, and returns the chunks the answer cites. Nothing
/// here writes answer text, figures or advice of its own; when the service
/// can't answer, <see cref="PyRagUnavailableException"/> reaches the caller
/// instead of a substitute answer.
/// </summary>
public sealed class AskService : IAskService
{
    private readonly IPyRagClient _rag;
    private readonly BunonBrainDbContext _db;
    private readonly ILogger<AskService> _log;

    public AskService(IPyRagClient rag, BunonBrainDbContext db, ILogger<AskService> log)
    { _rag = rag; _db = db; _log = log; }

    /// <exception cref="KnowledgeScopeException">The company asked for is out of reach, or one must be chosen.</exception>
    public async Task<AskAnswerResponse> AskAsync(AccessContext caller, AskRequest req, CancellationToken ct)
    {
        // The Python service has no department/category metadata, so a filter can't narrow it.
        if (req.Filter is not null)
            _log.LogInformation("Ask filter ignored: the RAG service does not support metadata filters.");

        // The company's own store plus the shared library; never another company's documents.
        var factoryId = await KnowledgeScope.ResolveAsync(_db, caller, req.FactoryId, forDocument: false, ct);
        var scope = _rag.Options.ScopeFor(factoryId);
        var result = await _rag.QueryAsync(req.Query, scope, ct, useCache: req.Fresh != true);
        var citations = BuildCitations(result.Sources, scope.Collection, _rag.Options);

        // The service only returns sources the answer actually cited; an
        // answer citing nothing is the model saying the documents don't cover it
        // (or replying to small talk), so it gets no score.
        var cited = citations.Count > 0;
        return new AskAnswerResponse(
            TaskId: $"ask-{Guid.NewGuid():N}",
            Analyzed: Array.Empty<AskAnalyzedDomain>(),
            Finding: result.Answer,
            // Gemini replies in the language of the question, so one text serves both locales.
            FindingBn: result.Answer,
            Factors: Array.Empty<AskFactor>(),
            Evidence: Array.Empty<EvidenceRefDto>(),
            Citations: citations,
            Recommendation: null,
            CreatedAt: DateTime.UtcNow,
            Confidence: cited ? citations.Max(c => c.Confidence) : 0.0,
            RagHits: Array.Empty<AskRagHit>(),
            Mode: cited ? AskModes.Live : AskModes.NoSource,
            Warning: null,
            Cached: result.Cached,
            CachedQuestion: result.Cached ? result.CachedQuestion : null,
            CachedAt: result.Cached ? result.CachedAt : null);
    }

    /// <summary>
    /// One citation per cited chunk. <c>Confidence</c> is the chunk's
    /// similarity score from Qdrant, clamped to [0,1]. A chunk read from a
    /// table, chart, diagram, picture or scanned page says so in its title and
    /// <c>Kind</c>, and links its picture when the service stored one.
    /// </summary>
    internal static IReadOnlyList<CitationDto> BuildCitations(IReadOnlyList<PyRagSource> sources, string collection, PyRagOptions options)
        => sources.Select((s, i) =>
        {
            var kind = string.IsNullOrWhiteSpace(s.ElementType) ? "text" : s.ElementType.Trim().ToLowerInvariant();
            var title = s.Page is { } page ? $"{s.Source} · page {page}" : s.Source;
            if (kind != "text" && KindLabels.TryGetValue(kind, out var label)) title += $" · {label}";
            return new CitationDto(
                // Chunk ids restart at 0 in every document, so qualify them.
                Id: $"{s.DocumentId ?? s.Source}:{s.ChunkId ?? (i + 1).ToString()}",
                Title: title,
                Snippet: s.Excerpt,
                Confidence: Math.Clamp(s.Score, 0.0, 1.0),
                Source: collection,
                Url: string.Empty,
                Kind: kind,
                ImageUrl: ImageUrl(s, collection, options));
        }).ToList();

    private static readonly Dictionary<string, string> KindLabels = new(StringComparer.Ordinal)
    {
        ["table"] = "table", ["chart"] = "chart", ["diagram"] = "diagram",
        ["image"] = "picture", ["figure"] = "figure", ["page_scan"] = "scanned page",
    };

    /// <summary>
    /// <c>/api/ask/images/{store}/{assetId}</c>, where store is "shared" or the
    /// company id the picture is kept under. Null without a picture, or when the
    /// collection is not one the API knows how to check access for.
    /// </summary>
    internal static string? ImageUrl(PyRagSource s, string askedCollection, PyRagOptions options)
    {
        if (s.AssetId is not { } asset || !IsAssetId(asset)) return null;
        var store = options.StoreOf(s.Collection ?? askedCollection);
        return store is null ? null : $"/api/ask/images/{store}/{asset}";
    }

    /// <summary>A picture id as the RAG service makes them: 32 lowercase hex characters.</summary>
    public static bool IsAssetId(string? id) =>
        id is { Length: 32 } && id.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}
