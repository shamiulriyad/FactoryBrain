using System.Net;
using System.Text;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Infrastructure.Rag;
using BunonBrain.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Multimodal Knowledge PDFs on the API side: picture links on Ask citations,
/// the wire format to the Python RAG service (PDF upload, picture download,
/// the new source fields) and where uploaded PDFs are kept. No database, no network.
/// </summary>
public sealed class MultimodalRagUnitTests
{
    private static readonly PyRagOptions Options = PyRagOptions.FromEnvironment(n => n switch
    {
        "PYRAG_SERVICE_URL" => "http://rag.test",
        "PYRAG_COLLECTION_NAME" => "kb",
        _ => null,
    });

    private static readonly Guid Company = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private const string Asset = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void A_store_is_the_shared_library_or_a_company_and_nothing_else()
    {
        Assert.Equal("shared", Options.StoreOf("kb"));
        Assert.Equal(Company.ToString("N"), Options.StoreOf(Options.CompanyCollection(Company)));
        Assert.Null(Options.StoreOf("kb_not-a-guid"));
        Assert.Null(Options.StoreOf("other_" + Company.ToString("N")));
        Assert.Null(Options.StoreOf(null));
    }

    [Fact]
    public void Ingest_timeout_defaults_to_ten_minutes_and_can_be_set()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), Options.PdfTimeout);
        var custom = PyRagOptions.FromEnvironment(n => n == "PYRAG_INGEST_TIMEOUT_SECONDS" ? "900" : null);
        Assert.Equal(TimeSpan.FromSeconds(900), custom.PdfTimeout);
    }

    [Fact]
    public void A_text_source_gives_the_same_citation_as_before()
    {
        var c = Assert.Single(AskService.BuildCitations(
            new[] { new PyRagSource("doc-1", "3", 4, "manual.pdf", 0.8, "Change the needle.") }, "kb", Options));
        Assert.Equal("doc-1:3", c.Id);
        Assert.Equal("manual.pdf · page 4", c.Title);
        Assert.Equal("text", c.Kind);
        Assert.Null(c.ImageUrl);
        Assert.Equal(string.Empty, c.Url);
    }

    [Fact]
    public void A_chart_source_says_so_and_links_its_picture_in_the_store_it_came_from()
    {
        var companyStore = Options.CompanyCollection(Company);
        var citations = AskService.BuildCitations(new[]
        {
            new PyRagSource("doc-1", "7", 2, "manual.pdf", 0.9, "Chart on page 2", "chart", Asset, companyStore),
            new PyRagSource("doc-2", "1", 5, "library.pdf", 0.7, "Table 1", "table", Asset, "kb"),
            new PyRagSource("doc-3", "1", 1, "scan.pdf", 0.6, "Scanned", "page_scan", Asset, Collection: null),
        }, companyStore, Options);

        Assert.Equal("manual.pdf · page 2 · chart", citations[0].Title);
        Assert.Equal($"/api/ask/images/{Company:N}/{Asset}", citations[0].ImageUrl);
        Assert.Equal("table", citations[1].Kind);
        Assert.Equal($"/api/ask/images/shared/{Asset}", citations[1].ImageUrl);
        // An older service names no collection: the one asked in is assumed.
        Assert.Equal("scan.pdf · page 1 · scanned page", citations[2].Title);
        Assert.Equal($"/api/ask/images/{Company:N}/{Asset}", citations[2].ImageUrl);
    }

    [Theory]
    [InlineData("../../etc/passwd", "kb")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF", "kb")]   // upper case: not an id the service makes
    [InlineData(Asset, "some_other_collection")]
    public void No_picture_link_for_a_bad_id_or_an_unknown_collection(string asset, string collection)
    {
        var c = Assert.Single(AskService.BuildCitations(
            new[] { new PyRagSource("d", "1", 1, "f.pdf", 0.5, "x", "chart", asset, collection) }, "kb", Options));
        Assert.Null(c.ImageUrl);
    }

    [Fact]
    public async Task Query_reads_the_new_source_fields_and_still_reads_old_responses()
    {
        var handler = new Scripted(_ => Json("""
            {"answer":"M4 is highest.","sources":[
              {"document_id":"d","chunk_id":"1","page":2,"source":"m.pdf","score":0.9,"excerpt":"Chart",
               "element_type":"chart","asset_id":"0123456789abcdef0123456789abcdef","collection":"kb"},
              {"document_id":"e","chunk_id":"2","page":3,"source":"n.pdf","score":0.5,"excerpt":"old"}]}
            """));
        var answer = await Client(handler).QueryAsync("q", Options.ScopeFor(null), default);

        Assert.Equal(("chart", Asset, "kb"), (answer.Sources[0].ElementType, answer.Sources[0].AssetId, answer.Sources[0].Collection));
        Assert.Equal((null, null, null), (answer.Sources[1].ElementType, answer.Sources[1].AssetId, answer.Sources[1].Collection));
    }

    [Fact]
    public async Task A_pdf_is_sent_as_the_raw_body_replacing_any_earlier_copy()
    {
        var handler = new Scripted(_ => Json("""{"pages":4,"chunks":9,"tables":1,"figures":2,"scanned_pages":1,"visuals_skipped":3}"""));
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 test");
        var result = await Client(handler).PutPdfDocumentAsync("kb_x", "doc-1", "Quality manual.pdf", pdf, shared: true, default);

        Assert.Equal(new PyRagPdfResult(4, 9, 1, 2, 1, 3), result);
        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("/api/kb/kb_x/ingest", req.Uri.AbsolutePath);
        Assert.Contains("document_id=doc-1", req.Uri.Query);
        Assert.Contains("filename=Quality%20manual.pdf", req.Uri.Query);
        Assert.Contains("replace=true", req.Uri.Query);
        Assert.Contains("shared=true", req.Uri.Query);
        Assert.Equal("application/pdf", req.ContentType);
        Assert.Equal(pdf, req.Body);
    }

    [Fact]
    public async Task A_refused_pdf_keeps_its_status_for_the_retry_policy()
    {
        var handler = new Scripted(_ => Json("""{"detail":"This PDF could not be read"}""", HttpStatusCode.UnprocessableEntity));
        var ex = await Assert.ThrowsAsync<PyRagUnavailableException>(() =>
            Client(handler).PutPdfDocumentAsync("kb", "doc-1", "a.pdf", new byte[] { 1 }, false, default));
        Assert.Equal(422, ex.Status);
        Assert.Contains("could not be read", ex.Message);
    }

    [Fact]
    public async Task A_picture_is_downloaded_and_a_missing_one_is_null()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 1, 2 };
        var handler = new Scripted(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(jpeg) { Headers = { ContentType = new("image/jpeg") } } },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = Client(handler);

        var asset = await client.GetAssetAsync("kb_x", Asset, default);
        Assert.Equal(jpeg, asset!.Content);
        Assert.Equal("image/jpeg", asset.ContentType);
        Assert.Equal($"/api/kb/kb_x/assets/{Asset}", handler.Requests[0].Uri.AbsolutePath);
        Assert.Null(await client.GetAssetAsync("kb_x", Asset, default));
    }

    [Fact]
    public async Task Uploaded_pdfs_are_kept_under_generated_keys_only()
    {
        var root = Path.Combine(Path.GetTempPath(), "bunonbrain-knowledge-unit", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LocalKnowledgeFileStore(new KnowledgeFileOptions(root, 1024, "b"), NullLogger<LocalKnowledgeFileStore>.Instance);
            var key = await store.SaveAsync(Encoding.ASCII.GetBytes("%PDF-1.4"), default);
            Assert.Matches(@"^\d{4}/\d{2}/[0-9a-f]{32}\.pdf$", key);
            Assert.Equal("%PDF-1.4", Encoding.ASCII.GetString((await store.ReadAsync(key, default))!));
            Assert.Null(await store.ReadAsync("../secret.pdf", default));
            await store.DeleteAsync(key, default);
            Assert.Null(await store.ReadAsync(key, default));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Knowledge_pdf_limits_come_from_the_environment_with_safe_defaults()
    {
        var defaults = KnowledgeFileOptions.FromEnvironment(_ => null, "/app");
        Assert.Equal(50L * 1024 * 1024, defaults.MaxPdfBytes);
        Assert.Equal(Path.Combine("/app", "App_Data", "knowledge-files"), defaults.StoragePath);
        Assert.Equal("knowledge-files", defaults.Bucket);
        var tooBig = KnowledgeFileOptions.FromEnvironment(n => n == "KNOWLEDGE_MAX_PDF_MB" ? "100000" : null, "/app");
        Assert.Equal(50L * 1024 * 1024, tooBig.MaxPdfBytes);
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static PyRagClient Client(HttpMessageHandler handler) =>
        new(new SingleClientFactory(handler), Options, NullLogger<PyRagClient>.Instance);

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record Seen(HttpMethod Method, Uri Uri, string? ContentType, byte[] Body);

    private sealed class Scripted : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage>[] _steps;
        public List<Seen> Requests { get; } = new();
        public Scripted(params Func<HttpRequestMessage, HttpResponseMessage>[] steps) { _steps = steps; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(ct);
            Requests.Add(new Seen(request.Method, request.RequestUri!, request.Content?.Headers.ContentType?.MediaType, body));
            return _steps[Math.Min(Requests.Count - 1, _steps.Length - 1)](request);
        }
    }

    private sealed class SingleClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _h;
        public SingleClientFactory(HttpMessageHandler h) { _h = h; }
        public HttpClient CreateClient(string name) => new(_h, disposeHandler: false);
    }
}
