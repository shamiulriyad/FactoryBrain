using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BunonBrain.Infrastructure.HostedServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;

namespace BunonBrain.Api.Tests;

/// <summary>Whether a Docker engine is reachable. Checked once per test run.</summary>
public static class DockerProbe
{
    private static readonly Lazy<bool> Available = new(() =>
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("docker", "info --format {{.ServerVersion}}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            return p.WaitForExit(15_000) && p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    });

    public static bool IsAvailable => Available.Value;

    public const string SkipReason =
        "Docker engine not reachable: start Docker Desktop to run the PostgreSQL + pgvector integration tests.";
}

/// <summary>[Fact] that is skipped (not failed) when Docker is unavailable.</summary>
public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute() { if (!DockerProbe.IsAvailable) Skip = DockerProbe.SkipReason; }
}

/// <summary>
/// Disposable local PostgreSQL 16 + pgvector for one test run. Credentials
/// are random and test-only; the container is removed when the run ends.
/// Nothing here ever reads the repo's .env.
/// </summary>
public sealed class PostgresStack : IAsyncLifetime
{
    public const string Image = "pgvector/pgvector:pg16";
    public const string LocalDatabase    = "bunonbrain_test";
    public const string MockedDatabase   = "bunonbrain_test_mocked";
    /// <summary>Used only by the AI settings tests, which save settings and restart hosts on it.</summary>
    public const string SettingsDatabase = "bunonbrain_test_settings";
    /// <summary>Used only by the embedding settings / reindex tests (they resize the vector column).</summary>
    public const string EmbeddingDatabase = "bunonbrain_test_embedding";
    /// <summary>Used only by the QC inspection tests (deterministic test detector).</summary>
    public const string QcDatabase = "bunonbrain_test_qc";
    /// <summary>Used only by the production-planning tests (plant time zone Asia/Dhaka).</summary>
    public const string ProductionDatabase = "bunonbrain_test_production";
    /// <summary>Used only by the merchandising tests whose extractor is the scripted TEST model.</summary>
    public const string MerchDatabase = "bunonbrain_test_merch";
    /// <summary>Used only by the merchandising tests with automatic extraction turned off.</summary>
    public const string MerchManualDatabase = "bunonbrain_test_merch_manual";
    /// <summary>Interactive demo tests: the demo's own database (claimed, seeded and reset).</summary>
    public const string DemoDatabase = "bunonbrain_test_demo";
    /// <summary>Interactive demo tests: the production database of the same host (seeded accounts, never touched by the demo).</summary>
    public const string DemoProductionDatabase = "bunonbrain_test_demo_prod";

    private PostgreSqlContainer? _container;
    private readonly Lazy<DbApiFactory> _local;
    private readonly Lazy<DbApiFactory> _mocked;
    private readonly Lazy<DbApiFactory> _qc;
    private readonly Lazy<DbApiFactory> _production;
    private readonly Lazy<DbApiFactory> _merch;
    private readonly Lazy<DbApiFactory> _merchManual;
    private readonly Lazy<DbApiFactory> _demo;

    public PostgresStack()
    {
        _local  = new(() => Build(DbApiFactory.LocalEmbeddings(ConnectionStringFor(LocalDatabase))));
        _mocked = new(() => Build(DbApiFactory.MockedHostedProviders(ConnectionStringFor(MockedDatabase))));
        _qc     = new(() => Build(DbApiFactory.QcDetector(ConnectionStringFor(QcDatabase))));
        _production = new(() => Build(DbApiFactory.Custom(ConnectionStringFor(ProductionDatabase),
            new() { ["RAG_EMBEDDING_PROVIDER"] = "local", ["PRODUCTION_TIME_ZONE"] = "Asia/Dhaka" })));
        _merch = new(() => Build(DbApiFactory.MerchExtractor(ConnectionStringFor(MerchDatabase))));
        _merchManual = new(() => Build(DbApiFactory.Custom(ConnectionStringFor(MerchManualDatabase),
            new() { ["RAG_EMBEDDING_PROVIDER"] = "local", ["MERCH_EXTRACTION_PROVIDER"] = "none" })));
        // One host, two databases: production (with the seeded accounts) and the demo's own
        // database, which must start EMPTY (the host claims it).
        _demo = new(() => Build(DbApiFactory.Custom(ConnectionStringFor(DemoProductionDatabase), new()
        {
            ["RAG_EMBEDDING_PROVIDER"] = "local", ["PRODUCTION_TIME_ZONE"] = "Asia/Dhaka",
            ["DEMO_MODE"] = "true", ["DEMO_BUNONBRAIN_DB"] = ConnectionStringFor(DemoDatabase),
            ["DEMO_REQUIRE_LOGIN"] = "true", ["DEMO_LOGIN_EMAIL"] = DemoLoginEmail, ["DEMO_LOGIN_PASSWORD"] = DemoLoginPassword,
            ["DEMO_ADMIN_KEY"] = DemoAdminKey,
        })));
    }

    public const string DemoLoginEmail = "judge@demo.bunonbrain.test";
    public static readonly string DemoLoginPassword = TestEnvironment.RandomSecret(16);
    public static readonly string DemoAdminKey = TestEnvironment.RandomSecret(32);

    /// <summary>API host with the interactive demo on (production database + separate demo database).</summary>
    public DbApiFactory Demo => _demo.Value.Activate();

    /// <summary>API host whose vision provider is the deterministic TEST detector (an http provider answered by the guard).</summary>
    public DbApiFactory Qc => _qc.Value.Activate();

    /// <summary>API host for the production-planning tests: its own database, plant time zone Asia/Dhaka (UTC+6).</summary>
    public DbApiFactory Production => _production.Value.Activate();

    /// <summary>API host whose document extractor is the scripted TEST model (an OpenAI-compatible endpoint answered by the guard).</summary>
    public DbApiFactory Merch => _merch.Value.Activate();

    /// <summary>API host with automatic document extraction turned off (MERCH_EXTRACTION_PROVIDER=none).</summary>
    public DbApiFactory MerchManual => _merchManual.Value.Activate();

    /// <summary>API host on its own database, local hash embeddings, no outbound HTTP at all.</summary>
    public DbApiFactory Local => _local.Value.Activate();

    /// <summary>API host on a second database, with OpenAI embeddings + chat answered by local fakes.</summary>
    public DbApiFactory Mocked => _mocked.Value.Activate();

    public async Task InitializeAsync()
    {
        if (!DockerProbe.IsAvailable) return;
        _container = new PostgreSqlBuilder(Image)
            .WithDatabase(LocalDatabase)
            .WithUsername("fb_test")
            .WithPassword(TestEnvironment.RandomSecret(24))
            .WithLabel("bunonbrain.purpose", "integration-tests")
            .Build();
        await _container.StartAsync();

        // Pgvector.EntityFrameworkCore 0.2.x registers the vector type on
        // Npgsql's GlobalTypeMapper, which only affects connection pools
        // created after that call. A plain connection opened here with the
        // API's exact connection string would create the pool first and the
        // API would then fail to read vector columns, so this admin
        // connection uses its own (unpooled, differently named) pool.
        var adminCs = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = "postgres", Pooling = false, ApplicationName = "bunonbrain-tests-admin",
        };
        await using var admin = new NpgsqlConnection(adminCs.ConnectionString);
        await admin.OpenAsync();
        foreach (var name in new[] { MockedDatabase, SettingsDatabase, EmbeddingDatabase, QcDatabase, ProductionDatabase, MerchDatabase, MerchManualDatabase, DemoDatabase, DemoProductionDatabase })
        {
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
    }

    public string ConnectionStringFor(string database)
    {
        if (_container is null) throw new InvalidOperationException(DockerProbe.SkipReason);
        var csb = new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database };
        if (!Program.IsLoopbackDatabase(csb.ConnectionString))
            throw new InvalidOperationException("Test container is not on a loopback address; refusing to continue.");
        return csb.ConnectionString;
    }

    private static DbApiFactory Build(DbApiFactory factory)
    {
        _ = factory.Services; // build the host now: migrations + seed run here
        return factory;
    }

    public async Task DisposeAsync()
    {
        if (_local.IsValueCreated)  await _local.Value.DisposeAsync();
        if (_mocked.IsValueCreated) await _mocked.Value.DisposeAsync();
        if (_qc.IsValueCreated)     await _qc.Value.DisposeAsync();
        if (_production.IsValueCreated) await _production.Value.DisposeAsync();
        if (_merch.IsValueCreated) await _merch.Value.DisposeAsync();
        if (_merchManual.IsValueCreated) await _merchManual.Value.DisposeAsync();
        if (_demo.IsValueCreated) await _demo.Value.DisposeAsync();
        if (_container is not null) await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresStack>
{
    public const string Name = "postgres";
}

/// <summary>
/// API host in the <c>IntegrationTesting</c> environment: skips .env, runs
/// the real startup (pgvector extension, migrations, reindex, seed) against
/// the given loopback database, and refuses any non-loopback database.
/// </summary>
public sealed class DbApiFactory : WebApplicationFactory<Program>
{
    public string AdminEmail { get; } = "admin@bunonbrain.test";
    public string AdminPassword { get; } = TestEnvironment.RandomSecret(18);
    public string ViewerEmail { get; } = "viewer@bunonbrain.test";
    public string ViewerPassword { get; } = TestEnvironment.RandomSecret(18);
    public string OperatorEmail { get; } = "operator@bunonbrain.test";
    public string OperatorPassword { get; } = TestEnvironment.RandomSecret(18);
    public string ProviderKey { get; } = "test-fake-key-" + TestEnvironment.RandomSecret(12);

    /// <summary>This host's AI settings encryption key (null: the host has none).</summary>
    public string? EncryptionKey { get; private set; } = TestEnvironment.RandomEncryptionKey();

    /// <summary>Every log message (formatted, with exception text) this host wrote.</summary>
    public LogCapture Logs { get; } = new();

    /// <summary>Every email this host sent (none leave the process).</summary>
    public CapturingEmailSender Mail { get; } = new();

    /// <summary>When true, the fake OpenAI embeddings endpoint ignores the requested <c>dimensions</c>.</summary>
    public bool FakeEmbeddingIgnoresDimensions { get; set; }

    /// <summary>When set, the fake embeddings endpoint returns HTTP 500 once this many calls have succeeded.</summary>
    public int? FakeEmbeddingFailAfter { get; set; }

    private int _fakeEmbeddingCalls;

    /// <summary>Restart the fake embeddings failure counter.</summary>
    public void ResetFakeEmbeddingCalls() => Interlocked.Exchange(ref _fakeEmbeddingCalls, 0);

    /// <summary>Every outbound HTTP call this host made.</summary>
    public OutboundHttpGuard Http { get; } = new();

    private readonly string _connectionString;
    private readonly Dictionary<string, string?> _overrides;

    private DbApiFactory(string connectionString, Dictionary<string, string?> overrides, Action<DbApiFactory>? fakes)
    {
        _connectionString = connectionString;
        _overrides = overrides;
        InstallRagFake();
        fakes?.Invoke(this);
    }

    // ── Fake Python RAG service (rag/main.py) ───────────────────────────────

    /// <summary>Host of the fake RAG service (PYRAG_SERVICE_URL). Never resolvable.</summary>
    public const string FakeRagHost = "rag.fake-pyrag.invalid";
    public const string FakeRagCollection = "test_kb";
    public const string FakeRagAnswer = "MOCK-RAG-ANSWER: replace the bearing above 4.5 mm/s";
    public const string FakeRagNoSourceAnswer = "The documents do not cover this.";
    public const string FakeRagSourceFile = "maintenance-manual.pdf";
    public const double FakeRagScore = 0.81;
    /// <summary>A question containing this gets an answer that cites nothing.</summary>
    public const string RagNoSourceMarker = "zzqx";
    /// <summary>A question containing this makes the fake RAG service return HTTP 500.</summary>
    public const string ForceRagFailure = "FORCE-RAG-FAILURE";
    public static readonly string FakeRagKey = "rag-key-" + TestEnvironment.RandomSecret(12);

    /// <summary>Questions the fake RAG service received, with the X-Rag-Api-Key each carried.</summary>
    public ConcurrentQueue<(string Question, string? ApiKey)> RagQuestions { get; } = new();

    /// <summary>The use_cache flag of every query the fake RAG service received.</summary>
    public ConcurrentQueue<bool> RagUseCache { get; } = new();

    /// <summary>A question containing this gets a reused ("cached") answer while use_cache is true.</summary>
    public const string RagCachedMarker = "REUSE-EARLIER-ANSWER";

    /// <summary>Every question's collection (the URL's) and the extra collections it asked to search too.</summary>
    public ConcurrentQueue<(string Question, string Collection, string[] Extra)> RagQueryScopes { get; } = new();

    /// <summary>Every document the fake RAG service was sent: its collection, id, title, text and shared flag.</summary>
    public ConcurrentQueue<(string Collection, string DocumentId, string Title, string Text, bool Shared)> RagDocuments { get; } = new();

    /// <summary>A document whose title contains this is refused with 503 (the service down or out of quota).</summary>
    public const string RagUploadFailureMarker = "FAIL-RAG-UPLOAD";

    /// <summary>Every PDF the fake RAG service was sent: collection, id, file name, replace and shared flags, and whether it began with %PDF-.</summary>
    public ConcurrentQueue<(string Collection, string DocumentId, string FileName, bool Replace, bool Shared, bool IsPdf)> RagPdfs { get; } = new();

    /// <summary>Every document delete the fake RAG service was sent: collection, id and shared flag.</summary>
    public ConcurrentQueue<(string Collection, string DocumentId, bool Shared)> RagDeletes { get; } = new();

    /// <summary>Called with the document id while a text document is being uploaded (before the answer).</summary>
    public Action<string>? OnRagDocumentUpload { get; set; }

    /// <summary>While true, document deletes answer 503 (the service down). Tests in the collection run one at a time.</summary>
    public bool RagDeleteFailing { get; set; }

    /// <summary>A question containing this is answered from a chart, citing the picture <see cref="FakeRagAsset"/>.</summary>
    public const string RagChartMarker = "SHOW-THE-CHART";
    /// <summary>The one picture the fake RAG service keeps, in every collection.</summary>
    public const string FakeRagAsset = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
    public static readonly byte[] FakeRagJpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02, 0x03 };

    private void InstallRagFake() => Http
        .Fake(FakeRagHost, "/health", (_, _) => OutboundHttpGuard.Json("""{"status":"ok","ready":true,"qdrant":"healthy"}"""))
        // The shared library is /api/kb/{FakeRagCollection}, a company's store
        // /api/kb/{FakeRagCollection}_{company id}: both start with this prefix.
        .Fake(FakeRagHost, $"/api/kb/{FakeRagCollection}", (req, body) =>
        {
            var parts = req.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var collection = Uri.UnescapeDataString(parts[2]);
            if (req.Method == HttpMethod.Put && parts.Length == 5 && parts[3] == "documents")
            {
                using var put = JsonDocument.Parse(body);
                var title = put.RootElement.GetProperty("title").GetString() ?? "";
                var text = put.RootElement.GetProperty("text").GetString() ?? "";
                var shared = put.RootElement.TryGetProperty("shared", out var sh) && sh.ValueKind == JsonValueKind.True;
                if (title.Contains(RagUploadFailureMarker))
                    return OutboundHttpGuard.Json("""{"detail":"Google Gemini is out of credits or quota."}""", HttpStatusCode.ServiceUnavailable);
                RagDocuments.Enqueue((collection, Uri.UnescapeDataString(parts[4]), title, text, shared));
                OnRagDocumentUpload?.Invoke(Uri.UnescapeDataString(parts[4]));
                return OutboundHttpGuard.Json("""{"pages":1,"chunks":3}""");
            }
            if (req.Method == HttpMethod.Post && parts.Length == 4 && parts[3] == "ingest")
            {
                var query = System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query);
                RagPdfs.Enqueue((collection, query["document_id"] ?? "", query["filename"] ?? "",
                    query["replace"] == "true", query["shared"] == "true", body.StartsWith("%PDF-", StringComparison.Ordinal)));
                return OutboundHttpGuard.Json("""{"pages":3,"chunks":7,"tables":2,"figures":1,"scanned_pages":1,"visuals_skipped":0}""");
            }
            if (req.Method == HttpMethod.Delete && parts.Length == 5 && parts[3] == "documents")
            {
                if (RagDeleteFailing)
                    return OutboundHttpGuard.Json("""{"detail":"Qdrant is not reachable."}""", HttpStatusCode.ServiceUnavailable);
                var query = System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query);
                RagDeletes.Enqueue((collection, Uri.UnescapeDataString(parts[4]), query["shared"] == "true"));
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (req.Method == HttpMethod.Get && parts.Length == 5 && parts[3] == "assets")
            {
                return parts[4] == FakeRagAsset
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(FakeRagJpeg) { Headers = { ContentType = new("image/jpeg") } } }
                    : OutboundHttpGuard.Json("""{"detail":"No such picture in this Knowledge Base."}""", HttpStatusCode.NotFound);
            }
            return AnswerQuestion(collection, req, body);
        });

    private HttpResponseMessage AnswerQuestion(string collection, HttpRequestMessage req, string body)
        {
            using var doc = JsonDocument.Parse(body);
            var question = doc.RootElement.GetProperty("question").GetString() ?? "";
            var extra = doc.RootElement.TryGetProperty("extra_collections", out var ex) && ex.ValueKind == JsonValueKind.Array
                ? ex.EnumerateArray().Select(e => e.GetString() ?? "").ToArray() : Array.Empty<string>();
            RagQueryScopes.Enqueue((question, collection, extra));
            RagQuestions.Enqueue((question, req.Headers.TryGetValues("X-Rag-Api-Key", out var k) ? k.FirstOrDefault() : null));
            var useCache = !doc.RootElement.TryGetProperty("use_cache", out var uc) || uc.ValueKind != JsonValueKind.False;
            RagUseCache.Enqueue(useCache);
            if (question.Contains(ForceRagFailure))
                return OutboundHttpGuard.Json("""{"detail":"Gemini quota exceeded"}""", HttpStatusCode.InternalServerError);
            if (question.Contains(RagNoSourceMarker))
                return OutboundHttpGuard.Json(JsonSerializer.Serialize(new { answer = FakeRagNoSourceAnswer, sources = Array.Empty<object>() }));
            if (question.Contains(RagChartMarker))
                return OutboundHttpGuard.Json(JsonSerializer.Serialize(new
                {
                    answer = "Month 4 had the most defects.",
                    sources = new[] { new { document_id = "doc-chart", chunk_id = "5", page = 2, source = "qc-report.pdf", score = 0.9,
                        excerpt = "Chart on page 2: Monthly defect rate", element_type = "chart", asset_id = FakeRagAsset, collection } },
                }));
            var reused = useCache && question.Contains(RagCachedMarker);
            return OutboundHttpGuard.Json(JsonSerializer.Serialize(new
            {
                answer = FakeRagAnswer,
                sources = new[] { new { document_id = "doc-test", chunk_id = "0", page = 2, source = FakeRagSourceFile, score = FakeRagScore, excerpt = "Replace the bearing when vibration exceeds 4.5 mm/s." } },
                cached = reused,
                cached_question = reused ? "the earlier question" : null,
                cached_at = reused ? "2026-11-01T08:00:00+00:00" : null,
            }));
        }

    public static DbApiFactory LocalEmbeddings(string connectionString) =>
        new(connectionString, new() { ["RAG_EMBEDDING_PROVIDER"] = "local" }, fakes: null);

    // ── Deterministic TEST detector for the QC inspection workflow ──────────
    // QC_VISION_PROVIDER=http pointed at a host the outbound guard answers:
    // the real HttpDefectDetectionProvider code path, a scripted test model.
    // Never a production provider; its model name says so.

    public const string FakeDetectorHost = "qc.fake-detector.invalid";
    public const string FakeDetectorModel = "TEST-deterministic-detector";
    public static readonly string FakeDetectorKey = "qc-key-" + TestEnvironment.RandomSecret(12);
    /// <summary>A product type containing this makes the detector return HTTP 500.</summary>
    public const string ForceDetectorFailure = "FORCE-QC-FAILURE";
    /// <summary>A product type containing this makes the detector return a body that is not the contract.</summary>
    public const string ForceDetectorInvalid = "FORCE-QC-INVALID";
    /// <summary>A product type containing this makes the detector find nothing.</summary>
    public const string ForceDetectorClean = "FORCE-QC-CLEAN";

    /// <summary>Bodies the test detector received, with the bearer header each carried.</summary>
    public ConcurrentQueue<(string Body, string? Authorization)> DetectorRequests { get; } = new();

    /// <summary>When true the detector fails every call (to test retry), until set back.</summary>
    public bool DetectorDown { get; set; }

    public static DbApiFactory QcDetector(string connectionString) =>
        new(connectionString, new()
        {
            ["RAG_EMBEDDING_PROVIDER"] = "local",
            ["QC_VISION_PROVIDER"]     = "http",
            ["QC_VISION_HTTP_URL"]     = $"https://{FakeDetectorHost}/v1/detect",
            ["QC_VISION_HTTP_API_KEY"] = FakeDetectorKey,
        }, f => f.InstallDetectorFake());

    private void InstallDetectorFake() => Http.Fake(FakeDetectorHost, "/v1/detect", (req, body) =>
    {
        DetectorRequests.Enqueue((body, req.Headers.Authorization?.ToString()));
        if (DetectorDown || body.Contains(ForceDetectorFailure))
            return OutboundHttpGuard.Json("""{"error":"model server overloaded"}""", HttpStatusCode.ServiceUnavailable);
        if (body.Contains(ForceDetectorInvalid))
            return OutboundHttpGuard.Json("""{"predictions":"not the contract"}""");
        if (body.Contains(ForceDetectorClean))
            return OutboundHttpGuard.Json(JsonSerializer.Serialize(new { model = FakeDetectorModel, modelVersion = "t1", localization = true, defects = Array.Empty<object>() }));
        return OutboundHttpGuard.Json(JsonSerializer.Serialize(new
        {
            model = FakeDetectorModel,
            modelVersion = "t1",
            localization = true,
            defects = new object[]
            {
                // Mapped, localised, with a mask outline.
                new { label = "skipped_stitch", confidence = 0.91, box = new { x = 0.10, y = 0.20, width = 0.30, height = 0.10 },
                      polygon = new[] { new[] { 0.10, 0.20 }, new[] { 0.40, 0.20 }, new[] { 0.40, 0.30 } }, severity = "major", description = "gap in seam" },
                // Unmapped label, no box.
                new { label = "weird_mark", confidence = 0.60 },
                // Below the 0.25 default threshold: must not be stored.
                new { label = "stain", confidence = 0.10, box = new { x = 0.5, y = 0.5, width = 0.1, height = 0.1 } },
                // Box outside the image: kept, without localisation.
                new { label = "hole", confidence = 0.80, box = new { x = 0.90, y = 0.10, width = 0.50, height = 0.10 } },
            },
        }));
    });

    // ── Scripted TEST extraction model for the merchandising workflow ───────
    // MERCH_EXTRACTION_PROVIDER=llm with an OpenAI-compatible LLM_BASE_URL the
    // outbound guard answers: the real LlmDocumentExtractionProvider path
    // (request, envelope, JSON contract, evidence checks) against a scripted
    // model. It reports "Label: value" lines it finds in the prompt, with the
    // line as its quote. It is not a real model and its name says so.

    public const string FakeExtractorHost = "merch-llm.fake-openai.invalid";
    public const string FakeExtractorModel = "TEST-scripted-extractor";
    public const string ForceExtractorFailure = "FORCE-MERCH-500";
    public const string ForceExtractorRateLimit = "FORCE-MERCH-429";
    public const string ForceExtractorInvalid = "FORCE-MERCH-INVALID";
    /// <summary>The model also "reports" a value whose quote is not in the document.</summary>
    public const string ForceExtractorFabricated = "FORCE-MERCH-FABRICATED";

    /// <summary>Prompts the TEST extractor received.</summary>
    public ConcurrentQueue<string> ExtractorPrompts { get; } = new();

    /// <summary>When true the extractor answers HTTP 503 (to test retry), until set back.</summary>
    public bool ExtractorDown { get; set; }

    public static DbApiFactory MerchExtractor(string connectionString) =>
        new(connectionString, new()
        {
            ["RAG_EMBEDDING_PROVIDER"]    = "local",
            ["MERCH_EXTRACTION_PROVIDER"] = "llm",
            ["LLM_PROVIDER"]              = "openai",
            ["LLM_MODEL"]                 = FakeExtractorModel,
            ["LLM_BASE_URL"]              = "https://" + FakeExtractorHost,
            ["PRODUCTION_TIME_ZONE"]      = "Asia/Dhaka",
        }, f =>
        {
            f._overrides["LLM_API_KEY"] = f.ProviderKey;
            f.InstallExtractorFake();
        });

    private static readonly (string Label, string Key, double Confidence)[] ExtractorLabels =
    {
        ("PO Number", "order_number", 0.97), ("Buyer", "buyer", 0.95), ("Style", "style", 0.93), ("Product", "product", 0.9),
        ("Quantity", "quantity", 0.92), ("Delivery Date", "delivery_date", 0.88), ("Currency", "currency", 0.9),
        ("Unit Price", "unit_price", 0.86), ("Destination", "destination", 0.4),
    };

    private void InstallExtractorFake() => Http.Fake(FakeExtractorHost, "/v1/chat/completions", (req, body) =>
    {
        using var doc = JsonDocument.Parse(body);
        var prompt = doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString() ?? "";
        ExtractorPrompts.Enqueue(prompt);
        if (ExtractorDown || prompt.Contains(ForceExtractorFailure))
            return OutboundHttpGuard.Json("""{"error":{"type":"server_error"}}""", HttpStatusCode.ServiceUnavailable);
        if (prompt.Contains(ForceExtractorRateLimit))
        {
            var limited = OutboundHttpGuard.Json("""{"error":{"type":"rate_limit"}}""", HttpStatusCode.TooManyRequests);
            limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(20));
            return limited;
        }
        string content;
        if (prompt.Contains(ForceExtractorInvalid)) content = "Sure! Here are the fields: quantity is about 12000.";
        else
        {
            var fields = new List<object>();
            var rows = new List<object>();
            string? breakdownQuote = null;
            int page = 1, breakdownPage = 1;
            foreach (var raw in prompt.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var pm = System.Text.RegularExpressions.Regex.Match(line, @"^=== Page (\d+) ===$");
                if (pm.Success) { page = int.Parse(pm.Groups[1].Value); continue; }
                var bm = System.Text.RegularExpressions.Regex.Match(line, @"^BD:\s*(.+?)/(.+?)/(\d+)$");
                if (bm.Success)
                {
                    rows.Add(new { color = bm.Groups[1].Value, size = bm.Groups[2].Value, quantity = int.Parse(bm.Groups[3].Value) });
                    breakdownQuote ??= line;
                    breakdownPage = page;
                    continue;
                }
                foreach (var (label, key, confidence) in ExtractorLabels)
                {
                    if (!line.StartsWith(label + ":", StringComparison.Ordinal)) continue;
                    fields.Add(new { key, value = line[(label.Length + 1)..].Trim(), confidence, page, evidence = line });
                    break;
                }
            }
            if (prompt.Contains(ForceExtractorFabricated))
                fields.Add(new { key = "unit_price", value = "9.99", confidence = 0.99, page = 1, evidence = "Unit Price: 9.99 per piece (FOB Chittagong)" });
            // Unknown keys and out-of-range confidences must be dropped by the API.
            fields.Add(new { key = "payment_terms", value = "LC 90 days", confidence = 0.9, page = 1, evidence = "n/a" });
            content = JsonSerializer.Serialize(rows.Count == 0
                ? new { fields, breakdown = (object?)null }
                : new { fields, breakdown = (object?)new { rows, confidence = 1.7, page = breakdownPage, evidence = breakdownQuote } });
        }
        return OutboundHttpGuard.Json(JsonSerializer.Serialize(new
        {
            model = FakeExtractorModel + "-2026-10",
            choices = new[] { new { message = new { role = "assistant", content } } },
        }));
    });

    /// <summary>Per-host merchandising document store under the temp folder, removed with the host.</summary>
    public string MerchStoragePath { get; } = Path.Combine(Path.GetTempPath(), "bunonbrain-merch-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Per-host image store under the temp folder, removed with the host.</summary>
    public string QcStoragePath { get; } = Path.Combine(Path.GetTempPath(), "bunonbrain-qc-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Private file store of uploaded factory documents for this host (deleted on dispose).</summary>
    public string DocumentStoragePath { get; } = Path.Combine(Path.GetTempPath(), "bunonbrain-document-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Per-host Excel AI upload store under the temp folder, removed with the host.</summary>
    public string ExcelAiStoragePath { get; } = Path.Combine(Path.GetTempPath(), "bunonbrain-excel-ai-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Per-host store of uploaded Knowledge PDFs under the temp folder, removed with the host.</summary>
    public string KnowledgeStoragePath { get; } = Path.Combine(Path.GetTempPath(), "bunonbrain-knowledge-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Per-host worker photo store under the temp folder, removed with the host.</summary>
    public string WorkerPhotoStoragePath { get; } = Path.Combine(Path.GetTempPath(), "bunonbrain-worker-photo-tests", Guid.NewGuid().ToString("N"));

    /// <summary>The computer-vision service key of this host, and the one factory code it reaches.</summary>
    public string CvServiceKey { get; } = TestEnvironment.RandomSecret(40);
    public const string CvServiceFactory = "CVSVC1";

    /// <summary>Per-host camera frame / video store under the temp folder, removed with the host.</summary>
    public string CameraStoragePath { get; } = Path.Combine(Path.GetTempPath(), "bunonbrain-camera-tests", Guid.NewGuid().ToString("N"));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { if (Directory.Exists(CameraStoragePath)) Directory.Delete(CameraStoragePath, recursive: true); }
        catch (IOException) { /* best effort: temp folder */ }
        try { if (Directory.Exists(MerchStoragePath)) Directory.Delete(MerchStoragePath, recursive: true); }
        catch (IOException) { /* best effort: temp folder */ }
        try { if (Directory.Exists(QcStoragePath)) Directory.Delete(QcStoragePath, recursive: true); }
        catch (IOException) { /* best effort: temp folder */ }
        try { if (Directory.Exists(KnowledgeStoragePath)) Directory.Delete(KnowledgeStoragePath, recursive: true); }
        catch (IOException) { /* best effort: temp folder */ }
        try { if (Directory.Exists(DocumentStoragePath)) Directory.Delete(DocumentStoragePath, recursive: true); }
        catch (IOException) { /* best effort: temp folder */ }
        try { if (Directory.Exists(WorkerPhotoStoragePath)) Directory.Delete(WorkerPhotoStoragePath, recursive: true); }
        catch (IOException) { /* best effort: temp folder */ }
        try { if (Directory.Exists(ExcelAiStoragePath)) Directory.Delete(ExcelAiStoragePath, recursive: true); }
        catch (IOException) { /* best effort: temp folder */ }
    }

    /// <summary>
    /// For the safety-guard test only: no loopback check here, so the API's
    /// own IntegrationTesting guard is what must refuse the connection string.
    /// </summary>
    public static DbApiFactory UncheckedForGuardTest(string connectionString) =>
        new(connectionString, new() { ["RAG_EMBEDDING_PROVIDER"] = "local" }, fakes: null);

    /// <summary>
    /// OpenAI embeddings (text-embedding-3-small, 1536 dims) and OpenAI chat
    /// configured with a fake key; both endpoints are answered by the guard.
    /// </summary>
    public static DbApiFactory MockedHostedProviders(string connectionString)
    {
        var overrides = new Dictionary<string, string?>
        {
            ["RAG_EMBEDDING_PROVIDER"] = "openai",
            ["RAG_EMBEDDING_MODEL"]    = "text-embedding-3-small",
            ["LLM_PROVIDER"]           = "openai",
            ["LLM_MODEL"]              = "test-chat-model",
            // Chat goes to an OpenAI-compatible endpoint other than
            // api.openai.com, so the Ask tests also prove LLM_BASE_URL is used.
            ["LLM_BASE_URL"]           = "https://" + FakeLlmHost,
        };
        return new DbApiFactory(connectionString, overrides, f =>
        {
            f._overrides["RAG_EMBEDDING_API_KEY"] = f.ProviderKey;
            f._overrides["LLM_API_KEY"]           = f.ProviderKey;
            f.InstallOpenAiFakes();
        });
    }

    /// <summary>
    /// A host with exactly the given startup variables (plus the test
    /// defaults) and the fake OpenAI endpoints. Pass
    /// <paramref name="encryptionKey"/> to share a key between hosts, or
    /// <c>""</c> for a host without one.
    /// </summary>
    public static DbApiFactory Custom(string connectionString, Dictionary<string, string?> overrides, string? encryptionKey = null)
        => new(connectionString, new Dictionary<string, string?>(overrides), f =>
        {
            if (encryptionKey is not null) f.EncryptionKey = encryptionKey.Length == 0 ? null : encryptionKey;
            f.InstallOpenAiFakes();
        });

    private void InstallOpenAiFakes() => Http
        .Fake("api.openai.com", "/v1/embeddings", (_, body) =>
        {
            if (FakeEmbeddingFailAfter is { } limit && Interlocked.Increment(ref _fakeEmbeddingCalls) > limit)
                return OutboundHttpGuard.Json("""{"error":{"type":"server_error","code":"test"}}""", HttpStatusCode.InternalServerError);
            return OutboundHttpGuard.Json(FakeEmbeddingResponse(body, 1536, FakeEmbeddingIgnoresDimensions));
        })
        .Fake(FakeLlmHost, "/v1/chat/completions", (_, body) => body.Contains(ForceLlmFailure)
            ? OutboundHttpGuard.Json("""{"error":{"type":"server_error","code":"test"}}""", HttpStatusCode.InternalServerError)
            : OutboundHttpGuard.Json(FakeExcelAiChat(body) ?? FakeDocumentChat(body) ?? FakeChatResponse));

    /// <summary>
    /// Scripted replies of the Excel AI assistant's model: given the chat request body, the reply's
    /// content (one JSON object as text). Null = not scripted. Every request is kept in <see cref="ExcelAiRequests"/>.
    /// </summary>
    public Func<string, string>? ExcelAiScript { get; set; }
    public ConcurrentQueue<string> ExcelAiRequests { get; } = new();
    /// <summary>Text of the Excel AI system prompt that tells its requests apart.</summary>
    public const string ExcelAiMarker = "Excel Analytics & Allocation Agent";

    private string? FakeExcelAiChat(string body)
    {
        if (ExcelAiScript is not { } script) return null;
        // The body is JSON: "&" in the marker may be written escaped, so read the system message itself.
        string? system = null;
        try { system = System.Text.Json.Nodes.JsonNode.Parse(body)?["messages"]?[0]?["content"]?.GetValue<string>(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        if (system is null || !system.Contains(ExcelAiMarker, StringComparison.Ordinal)) return null;
        ExcelAiRequests.Enqueue(body);
        var content = script(body);
        return JsonSerializer.Serialize(new { choices = new[] { new { message = new { role = "assistant", content } } }, usage = new { prompt_tokens = 100, completion_tokens = 40 } });
    }

    /// <summary>Deterministic answers to the document engine's prompts (classification, summary, text draft); null for any other prompt.</summary>
    private static string? FakeDocumentChat(string body)
    {
        string? content = body.Contains("You classify factory documents") ? JsonSerializer.Serialize(new { type = "commercial.packing_list", confidence = 0.7 })
            : body.Contains("You brief a garment factory manager") ? JsonSerializer.Serialize(new { summary = FakeDocumentSummary, discrepancies = new[] { "Approve this document now." } })
            : body.Contains("You draft one text field") ? JsonSerializer.Serialize(new { text = "Line 3 stopped for [needs input: reason]." })
            : body.Contains("You draft a reply to a business email") ? JsonSerializer.Serialize(new
            {
                subject = "Re: Purchase order", body = "Dear Nordic Wear,\n\nThank you for your purchase order. We will confirm the delivery date by [needs input: date].\n\nBest regards,\n[Your name]",
                checkBeforeSending = new[] { "Confirm the delivery date with planning." },
            })
            : null;
        return content is null ? null : JsonSerializer.Serialize(new { choices = new[] { new { message = new { role = "assistant", content } } }, usage = new { prompt_tokens = 50, completion_tokens = 20 } });
    }

    public const string FakeDocumentSummary = "MOCK-DOC-SUMMARY: figures checked against the findings.";

    public const string FakeLlmFinding = "MOCK-LLM-ANSWER: grounded in the retrieved manuals";

    /// <summary>Host of the fake OpenAI-compatible chat endpoint (LLM_BASE_URL). Never resolvable.</summary>
    public const string FakeLlmHost = "llm.fake-openai.invalid";

    /// <summary>A question containing this makes the fake chat endpoint return HTTP 500.</summary>
    public const string ForceLlmFailure = "FORCE-LLM-FAILURE";

    private static readonly string FakeChatResponse = JsonSerializer.Serialize(new
    {
        choices = new[] { new { message = new { role = "assistant", content = JsonSerializer.Serialize(new { finding = FakeLlmFinding }) } } }
    });

    /// <summary>
    /// Deterministic unit vector derived from the input text. Like the real
    /// API, it honours a <c>dimensions</c> request field (unless told not to).
    /// </summary>
    private static string FakeEmbeddingResponse(string requestBody, int nativeDims, bool ignoreDimensions = false)
    {
        using var doc = JsonDocument.Parse(requestBody);
        var input = doc.RootElement.GetProperty("input").GetString() ?? string.Empty;
        var dims = !ignoreDimensions && doc.RootElement.TryGetProperty("dimensions", out var d) ? d.GetInt32() : nativeDims;
        var seed = BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(input)), 0);
        var rng = new Random(seed);
        var v = new double[dims];
        double norm = 0;
        for (var i = 0; i < dims; i++) { v[i] = rng.NextDouble() - 0.5; norm += v[i] * v[i]; }
        norm = Math.Sqrt(norm);
        for (var i = 0; i < dims; i++) v[i] /= norm;
        return JsonSerializer.Serialize(new { @object = "list", data = new[] { new { @object = "embedding", index = 0, embedding = v } } });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var env = new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"]      = "IntegrationTesting",
            ["DOTNET_ENVIRONMENT"]          = "IntegrationTesting",
            ["BUNONBRAIN_DB"]             = _connectionString,
            ["JWT_SIGNING_KEY"]             = TestEnvironment.RandomSecret(48),
            ["SEED_ADMIN_EMAIL"]            = AdminEmail,
            ["SEED_ADMIN_PASSWORD"]         = AdminPassword,
            ["SEED_VIEWER_EMAIL"]           = ViewerEmail,
            ["SEED_VIEWER_PASSWORD"]        = ViewerPassword,
            ["SEED_OPERATOR_EMAIL"]         = OperatorEmail,
            ["SEED_OPERATOR_PASSWORD"]      = OperatorPassword,
            ["SIMULATOR_ENABLED"]           = "false",
            ["RAG_HEALTH_INTERVAL_SECONDS"] = "3600",
            ["AI_SETTINGS_ENCRYPTION_KEY"]  = EncryptionKey,
            ["PUBLIC_APP_URL"]              = "https://app.bunonbrain.test",
            ["PYRAG_SERVICE_URL"]           = "http://" + FakeRagHost,
            ["PYRAG_API_KEY"]               = FakeRagKey,
            ["PYRAG_COLLECTION_NAME"]       = FakeRagCollection,
            ["QC_IMAGE_STORAGE_PATH"]       = QcStoragePath,
            ["KNOWLEDGE_FILE_STORAGE_PATH"] = KnowledgeStoragePath,
            ["MERCH_DOCUMENT_STORAGE_PATH"] = MerchStoragePath,
            ["DOCUMENT_STORAGE_PATH"]       = DocumentStoragePath,
            ["WORKER_PHOTO_STORAGE_PATH"]   = WorkerPhotoStoragePath,
            ["CAMERA_FILE_STORAGE_PATH"]    = CameraStoragePath,
            ["CAMERA_VIDEO_MAX_MB"]         = "1",
            ["CV_SERVICE_KEY"]              = CvServiceKey,
            ["CV_SERVICE_FACTORIES"]        = CvServiceFactory,
            ["EXCEL_AI_ENABLED"]            = "true",
            ["EXCEL_AI_STORAGE_PATH"]       = ExcelAiStoragePath,
        };
        foreach (var (k, v) in _overrides) env[k] = v;
        _environment = env;
        TestEnvironment.Apply(env);
        return base.CreateHost(builder);
    }

    private Dictionary<string, string?>? _environment;

    /// <summary>
    /// Re-apply this host's process environment (see ApiFactory.Activate): the
    /// API reads LLM / embedding settings from the process environment per
    /// request, and several hosts share this test process. Builds the host
    /// first if needed. Returns this factory for chaining.
    /// </summary>
    public DbApiFactory Activate()
    {
        _ = Services;
        TestEnvironment.Apply(_environment!);
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTesting");
        builder.ConfigureTestServices(services =>
        {
            OutboundHttpGuard.Install(services, Http);
            services.AddSingleton<ILoggerProvider>(Logs);
            services.AddSingleton<BunonBrain.Application.Abstractions.Interfaces.IEmailSender>(Mail);
            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();
            TestEnvironment.RemoveBackgroundServices(services);
            // Excel AI file storage that a test can take down (resilience tests): every call fails as an unreachable store would.
            var store = services.Last(x => x.ServiceType == typeof(BunonBrain.Infrastructure.ExcelAi.Upload.IExcelAiFileStore));
            services.Remove(store);
            services.AddSingleton<BunonBrain.Infrastructure.ExcelAi.Upload.IExcelAiFileStore>(sp => new SwitchableExcelAiFileStore(
                (BunonBrain.Infrastructure.ExcelAi.Upload.IExcelAiFileStore)ActivatorUtilities.CreateInstance(sp, store.ImplementationType!), () => ExcelAiStorageDown));
        });
    }

    /// <summary>While true, Excel AI's file storage fails every call (IOException), as when the store is unreachable.</summary>
    public bool ExcelAiStorageDown { get; set; }

    /// <summary>Client that does not store cookies; tests pass the refresh cookie explicitly.</summary>
    public HttpClient RawClient() => CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
}

/// <summary>
/// Lets a test choose the client IP the API sees (header
/// <see cref="Header"/>), so per-IP login rate limits don't bleed between
/// tests. Test-only; never registered by the API itself.
/// </summary>
public sealed class TestClientIpStartupFilter : IStartupFilter
{
    public const string Header = "X-Test-Client-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (ctx, nextMiddleware) =>
        {
            if (ctx.Request.Headers.TryGetValue(Header, out var raw) && IPAddress.TryParse(raw.ToString(), out var ip))
                ctx.Connection.RemoteIpAddress = ip;
            await nextMiddleware();
        });
        next(app);
    };

    private static int _next = 1;

    /// <summary>A fresh client address for each caller (never reused within a test run).</summary>
    public static string NewAddress()
    {
        // 198.18.0.0/15 (benchmarking range): ~131k distinct addresses, so a
        // full run never reuses one inside a rate-limit window.
        var n = Interlocked.Increment(ref _next);
        return $"198.{18 + n / 65536 % 2}.{n / 256 % 256}.{n % 256}";
    }
}

/// <summary>Collects every log message a test host writes, so tests can check that no secret was logged.</summary>
public sealed class LogCapture : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyCollection<string> Lines => _lines.ToArray();

    public ILogger CreateLogger(string categoryName) => new Capturing(this, categoryName);
    public void Dispose() { }

    private sealed class Capturing : ILogger
    {
        private readonly LogCapture _owner;
        private readonly string _category;
        public Capturing(LogCapture owner, string category) { _owner = owner; _category = category; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _owner._lines.Enqueue($"{logLevel} {_category}: {formatter(state, exception)} {exception}");
    }
}

/// <summary>Test email sender: records messages instead of sending them.</summary>
public sealed class CapturingEmailSender : BunonBrain.Application.Abstractions.Interfaces.IEmailSender
{
    private readonly ConcurrentQueue<BunonBrain.Application.Dtos.Auth.EmailMessage> _sent = new();
    public IReadOnlyCollection<BunonBrain.Application.Dtos.Auth.EmailMessage> Sent => _sent.ToArray();

    public Task SendAsync(BunonBrain.Application.Dtos.Auth.EmailMessage message, CancellationToken ct)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>Wait (up to 5 s) until <paramref name="count"/> messages to <paramref name="to"/> have been sent.</summary>
    public async Task<List<BunonBrain.Application.Dtos.Auth.EmailMessage>> WaitFor(string to, int count = 1)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var mine = _sent.Where(m => string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count >= count || DateTime.UtcNow > deadline) return mine;
            await Task.Delay(50);
        }
    }
}

/// <summary>An Excel AI file store that fails every call while <c>down()</c> is true.</summary>
public sealed class SwitchableExcelAiFileStore : BunonBrain.Infrastructure.ExcelAi.Upload.IExcelAiFileStore
{
    private readonly BunonBrain.Infrastructure.ExcelAi.Upload.IExcelAiFileStore _inner;
    private readonly Func<bool> _down;
    public SwitchableExcelAiFileStore(BunonBrain.Infrastructure.ExcelAi.Upload.IExcelAiFileStore inner, Func<bool> down) { _inner = inner; _down = down; }
    private void Check() { if (_down()) throw new IOException("Test: storage is down."); }
    public string Backend => _inner.Backend;
    public bool DirectUpload => _inner.DirectUpload;
    public Task<BunonBrain.Infrastructure.ExcelAi.Upload.ExcelAiSignedUpload> CreateUploadUrlAsync(string key, CancellationToken ct) { Check(); return _inner.CreateUploadUrlAsync(key, ct); }
    public Task SaveAsync(string key, Stream content, long maxBytes, string contentType, CancellationToken ct) { Check(); return _inner.SaveAsync(key, content, maxBytes, contentType, ct); }
    public Task<byte[]?> ReadAsync(string key, long maxBytes, CancellationToken ct) { Check(); return _inner.ReadAsync(key, maxBytes, ct); }
    public Task DeleteAsync(string key, CancellationToken ct) { Check(); return _inner.DeleteAsync(key, ct); }
}

