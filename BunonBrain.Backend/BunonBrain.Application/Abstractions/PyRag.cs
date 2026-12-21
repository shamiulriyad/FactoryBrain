namespace BunonBrain.Application.Abstractions.Interfaces;

/// <summary>
/// Client for the Python RAG service in <c>rag/</c> (LangChain + Qdrant +
/// Gemini, served by <c>rag/main.py</c>). It is the only source of answers
/// for Ask and agent runs: retrieval, generation and citation selection all
/// happen in that service.
/// </summary>
public interface IPyRagClient
{
    /// <summary>
    /// POST /api/kb/{collection}/query, searching <paramref name="scope"/>'s
    /// collection and its extra ones. Throws <see cref="PyRagUnavailableException"/>
    /// when the service can't be reached or returns an error.
    /// </summary>
    /// <param name="useCache">False: never reuse an earlier answer (the service asks its model again).</param>
    Task<PyRagAnswer> QueryAsync(string question, PyRagScope scope, CancellationToken ct, bool useCache = true);

    /// <summary>
    /// PUT /api/kb/{collection}/documents/{documentId}: store one plain-text
    /// document, replacing an earlier copy. Returns the number of chunks.
    /// Throws <see cref="PyRagUnavailableException"/> on any failure.
    /// </summary>
    /// <param name="shared">The shared library: the service then forgets every company's cached answers.</param>
    Task<int> PutTextDocumentAsync(string collection, string documentId, string title, string text, bool shared, CancellationToken ct);

    /// <summary>
    /// POST /api/kb/{collection}/ingest?replace=true: store one PDF, replacing an
    /// earlier copy. The service reads its text, tables, figures and scanned
    /// pages. Throws <see cref="PyRagUnavailableException"/> on any failure.
    /// </summary>
    Task<PyRagPdfResult> PutPdfDocumentAsync(string collection, string documentId, string fileName, byte[] pdf, bool shared, CancellationToken ct);

    /// <summary>
    /// GET /api/kb/{collection}/assets/{assetId}: the picture behind a table or
    /// figure source. Null when that collection has no such picture.
    /// Throws <see cref="PyRagUnavailableException"/> when the service fails.
    /// </summary>
    Task<PyRagAsset?> GetAssetAsync(string collection, string assetId, CancellationToken ct);

    /// <summary>
    /// DELETE /api/kb/{collection}/documents/{documentId}: removes the document's
    /// chunks and pictures, and the cached answers that could cite it (every
    /// company's when <paramref name="shared"/>). Succeeds also when the document
    /// was never stored. Throws <see cref="PyRagUnavailableException"/> on any failure.
    /// </summary>
    Task DeleteDocumentAsync(string collection, string documentId, bool shared, CancellationToken ct);

    /// <summary>GET /health. Never throws.</summary>
    Task<PyRagHealth> HealthAsync(CancellationToken ct);

    PyRagOptions Options { get; }
}

/// <summary>
/// The collection a question is asked in (its cached answers are kept there)
/// and the other collections searched with it.
/// </summary>
public sealed record PyRagScope(string Collection, IReadOnlyList<string> Extra);

/// <summary>
/// <c>Answer</c> is the model's text with the [S1] markers stripped;
/// <c>Sources</c> holds only the chunks the model actually cited.
/// </summary>
/// <param name="Cached">The service reused its stored answer to an earlier, equivalent question.</param>
public sealed record PyRagAnswer(string Answer, IReadOnlyList<PyRagSource> Sources,
    bool Cached = false, string? CachedQuestion = null, DateTimeOffset? CachedAt = null);

/// <param name="ElementType">What the chunk was read from: text (default), table, chart, diagram, image, figure or page_scan.</param>
/// <param name="AssetId">The picture behind a table/figure/scan chunk (<see cref="IPyRagClient.GetAssetAsync"/>).</param>
/// <param name="Collection">The collection the chunk came from; null from older services.</param>
public sealed record PyRagSource(
    string? DocumentId, string? ChunkId, int? Page, string Source, double Score, string Excerpt,
    string? ElementType = null, string? AssetId = null, string? Collection = null);

/// <summary>What the service made of one PDF.</summary>
public sealed record PyRagPdfResult(int Pages, int Chunks, int Tables, int Figures, int ScannedPages, int VisualsSkipped);

/// <summary>A stored picture and its media type.</summary>
public sealed record PyRagAsset(byte[] Content, string ContentType);

/// <param name="LlmProvider">The answering model's provider as the service reports it; null for older services.</param>
/// <param name="LlmModel">The answering model as the service reports it; null for older services.</param>
public sealed record PyRagHealth(bool Reachable, bool Ready, string Qdrant, string? Error,
    string? LlmProvider = null, string? LlmModel = null);

/// <summary>
/// Where the service is and which collection to query, from the repo-root
/// .env shared with <c>rag/config.py</c>. The model names are read only to
/// show them; the Python service is what uses them.
/// </summary>
public sealed record PyRagOptions(
    Uri BaseUrl,
    string? ApiKey,
    string Collection,
    string LlmModel,
    string EmbeddingProvider,
    string EmbeddingModel,
    TimeSpan Timeout,
    TimeSpan? IngestTimeout = null)
{
    /// <summary>The token for the shared library in picture links.</summary>
    public const string SharedStore = "shared";

    /// <summary>
    /// How long a PDF upload may take: the service reads every figure and
    /// scanned page with a vision model. <c>PYRAG_INGEST_TIMEOUT_SECONDS</c>, default 10 minutes.
    /// </summary>
    public TimeSpan PdfTimeout => IngestTimeout ?? TimeSpan.FromMinutes(10);

    /// <summary>
    /// The store a collection is, for a picture link: <see cref="SharedStore"/>,
    /// a company id (32 hex), or null for any other collection.
    /// </summary>
    public string? StoreOf(string? collection)
    {
        if (collection is null) return null;
        if (collection == Collection) return SharedStore;
        var prefix = Collection + "_";
        return collection.StartsWith(prefix, StringComparison.Ordinal)
               && Guid.TryParseExact(collection[prefix.Length..], "N", out var id)
            ? id.ToString("N") : null;
    }

    public const string DefaultUrl = "http://localhost:8000";

    /// <summary>A company's own store in the service: <c>{Collection}_{company id}</c>.</summary>
    public string CompanyCollection(Guid factoryId) => $"{Collection}_{factoryId:N}";

    /// <summary>
    /// What a question searches: a company's own store plus the shared
    /// library (<see cref="Collection"/>), or the shared library alone when
    /// no company is given. Never another company's store.
    /// </summary>
    public PyRagScope ScopeFor(Guid? factoryId) => factoryId is { } id
        ? new PyRagScope(CompanyCollection(id), new[] { Collection })
        : new PyRagScope(Collection, Array.Empty<string>());

    /// <summary>Where a Knowledge document is stored: its company's store, or the shared library.</summary>
    public string CollectionFor(Guid? factoryId) => factoryId is { } id ? CompanyCollection(id) : Collection;

    public static PyRagOptions FromEnvironment(Func<string, string?> env)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

        var rawUrl = Clean(env("PYRAG_SERVICE_URL")) ?? DefaultUrl;
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            url = new Uri(DefaultUrl);

        var provider = (Clean(env("PYRAG_EMBEDDING_PROVIDER")) ?? "google").ToLowerInvariant();
        var seconds = int.TryParse(Clean(env("PYRAG_TIMEOUT_SECONDS")), out var s) && s > 0 ? s : 90;
        var ingestSeconds = int.TryParse(Clean(env("PYRAG_INGEST_TIMEOUT_SECONDS")), out var i) && i > 0 ? i : 600;

        // Defaults mirror rag/config.py so the label matches what the service runs.
        return new PyRagOptions(
            BaseUrl: url,
            ApiKey: Clean(env("PYRAG_API_KEY")),
            Collection: Clean(env("PYRAG_COLLECTION_NAME")) ?? "pdf_rag",
            LlmModel: Clean(env("PYRAG_LLM_MODEL")) ?? "gemini-2.5-flash",
            EmbeddingProvider: provider,
            EmbeddingModel: Clean(env("PYRAG_EMBEDDING_MODEL"))
                ?? (provider == "huggingface" ? "sentence-transformers/all-MiniLM-L6-v2" : "gemini-embedding-001"),
            Timeout: TimeSpan.FromSeconds(seconds),
            IngestTimeout: TimeSpan.FromSeconds(ingestSeconds));
    }
}

/// <summary>
/// The RAG service answered an agent's question without citing any indexed
/// chunk, so there is no document-backed finding to store. <c>Answer</c> is
/// the service's reply (usually that the documents don't cover it).
/// </summary>
public sealed class AgentNoSourceException : Exception
{
    public string Answer { get; }
    public AgentNoSourceException(string answer)
        : base("The indexed documents do not cover this agent's question, so no insight was stored.") { Answer = answer; }
}

/// <summary>The Python RAG service could not answer (down, misconfigured, or returned an error).</summary>
public sealed class PyRagUnavailableException : Exception
{
    public int? Status { get; }
    public PyRagUnavailableException(string message, int? status = null, Exception? inner = null)
        : base(message, inner) { Status = status; }
}
