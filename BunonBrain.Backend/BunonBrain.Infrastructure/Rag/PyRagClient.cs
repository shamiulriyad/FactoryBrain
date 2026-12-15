using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BunonBrain.Application.Abstractions.Interfaces;

namespace BunonBrain.Infrastructure.Rag;

/// <summary>
/// HTTP client for the Python RAG service (<c>rag/main.py</c>). Sends
/// <c>X-Rag-Api-Key</c> when <c>PYRAG_API_KEY</c> is set; the key is never logged.
/// </summary>
public sealed class PyRagClient : IPyRagClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _http;
    private readonly ILogger<PyRagClient> _log;

    public PyRagOptions Options { get; }

    public PyRagClient(IHttpClientFactory http, PyRagOptions options, ILogger<PyRagClient> log)
    { _http = http; Options = options; _log = log; }

    public async Task<PyRagAnswer> QueryAsync(string question, PyRagScope scope, CancellationToken ct, bool useCache = true)
    {
        using var client = Client(Options.Timeout);
        var path = $"api/kb/{Uri.EscapeDataString(scope.Collection)}/query";
        HttpResponseMessage resp;
        try
        {
            resp = await client.PostAsJsonAsync(path, new { question, use_cache = useCache, extra_collections = scope.Extra }, Json, ct);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new PyRagUnavailableException($"The RAG service at {Options.BaseUrl} did not answer within {Options.Timeout.TotalSeconds:F0} seconds.", null, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new PyRagUnavailableException($"The RAG service at {Options.BaseUrl} is not reachable. Start it with `uvicorn main:app --port 8000` in rag/.", null, ex);
        }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                var detail = await DetailAsync(resp, ct);
                _log.LogWarning("RAG service query failed: status={Status}.", (int)resp.StatusCode);
                if (resp.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                    throw new PyRagUnavailableException(
                        "The RAG service rejected this API's key: PYRAG_API_KEY on the API must be exactly the same as PYRAG_API_KEY on the RAG service.",
                        (int)resp.StatusCode);
                throw new PyRagUnavailableException($"The RAG service returned {(int)resp.StatusCode}: {detail}", (int)resp.StatusCode);
            }

            var body = await resp.Content.ReadFromJsonAsync<QueryOut>(Json, ct)
                ?? throw new PyRagUnavailableException("The RAG service returned an empty response.");
            var sources = (body.Sources ?? new())
                .Select(s => new PyRagSource(s.DocumentId, s.ChunkId, s.Page, s.Source ?? "document", s.Score, s.Excerpt ?? ""))
                .ToList();
            return new PyRagAnswer(body.Answer?.Trim() ?? "", sources, body.Cached, body.CachedQuestion, body.CachedAt);
        }
    }

    public async Task<int> PutTextDocumentAsync(string collection, string documentId, string title, string text, bool shared, CancellationToken ct)
    {
        using var client = Client(Options.Timeout);
        var path = $"api/kb/{Uri.EscapeDataString(collection)}/documents/{Uri.EscapeDataString(documentId)}";
        HttpResponseMessage resp;
        try
        {
            resp = await client.PutAsJsonAsync(path, new { title, text, shared }, Json, ct);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new PyRagUnavailableException($"The RAG service did not answer within {Options.Timeout.TotalSeconds:F0} seconds.", null, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new PyRagUnavailableException("The RAG service is not reachable.", null, ex);
        }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                var detail = await DetailAsync(resp, ct);
                _log.LogWarning("RAG service document upload failed: status={Status}.", (int)resp.StatusCode);
                if (resp.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                    throw new PyRagUnavailableException(
                        "The RAG service rejected this API's key: PYRAG_API_KEY on the API must be exactly the same as PYRAG_API_KEY on the RAG service.",
                        (int)resp.StatusCode);
                throw new PyRagUnavailableException($"The RAG service returned {(int)resp.StatusCode}: {detail}", (int)resp.StatusCode);
            }
            var body = await resp.Content.ReadFromJsonAsync<IngestOut>(Json, ct);
            return body?.Chunks ?? 0;
        }
    }

    public async Task<PyRagHealth> HealthAsync(CancellationToken ct)
    {
        try
        {
            using var client = Client(TimeSpan.FromSeconds(3));
            using var resp = await client.GetAsync("health", ct);
            if (!resp.IsSuccessStatusCode) return new PyRagHealth(true, false, "unknown", $"health returned {(int)resp.StatusCode}");
            var body = await resp.Content.ReadFromJsonAsync<HealthOut>(Json, ct);
            return new PyRagHealth(true, body?.Ready ?? false, body?.Qdrant ?? "unknown", null, body?.LlmProvider, body?.LlmModel);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new PyRagHealth(false, false, "unknown", "not reachable");
        }
    }

    private HttpClient Client(TimeSpan timeout)
    {
        var client = _http.CreateClient(nameof(PyRagClient));
        client.BaseAddress = Options.BaseUrl;
        client.Timeout = timeout;
        if (Options.ApiKey is { } key) client.DefaultRequestHeaders.TryAddWithoutValidation("X-Rag-Api-Key", key);
        return client;
    }

    /// <summary>FastAPI's <c>{"detail": "..."}</c>, or the start of a plain-text body.</summary>
    private static async Task<string> DetailAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var text = await resp.Content.ReadAsStringAsync(ct);
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String)
                text = d.GetString() ?? text;
        }
        catch (JsonException) { }
        text = text.Trim();
        return text.Length == 0 ? resp.ReasonPhrase ?? "error" : text.Length > 300 ? text[..300] + "…" : text;
    }

    private sealed class QueryOut
    {
        public string? Answer { get; set; }
        public List<SourceOut>? Sources { get; set; }
        public bool Cached { get; set; }
        [JsonPropertyName("cached_question")] public string? CachedQuestion { get; set; }
        [JsonPropertyName("cached_at")] public DateTimeOffset? CachedAt { get; set; }
    }

    private sealed class SourceOut
    {
        [JsonPropertyName("document_id")] public string? DocumentId { get; set; }
        [JsonPropertyName("chunk_id")] public string? ChunkId { get; set; }
        public int? Page { get; set; }
        public string? Source { get; set; }
        public double Score { get; set; }
        public string? Excerpt { get; set; }
    }

    private sealed class IngestOut
    {
        public int Pages { get; set; }
        public int Chunks { get; set; }
    }

    private sealed class HealthOut
    {
        public bool Ready { get; set; }
        public string? Qdrant { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("llm_provider")]
        public string? LlmProvider { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("llm_model")]
        public string? LlmModel { get; set; }
    }
}
