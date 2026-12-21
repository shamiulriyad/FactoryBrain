using System.Security.Cryptography;
using BunonBrain.Infrastructure.HostedServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Process environment for an in-process API host. <c>Program.cs</c> reads
/// its configuration with <see cref="Environment.GetEnvironmentVariable(string)"/>
/// while the host is being built, and every test host lives in this one
/// process, so each factory applies the FULL set of managed variables right
/// before its host is built (test parallelization is off; see
/// <c>AssemblyInfo.cs</c>). Anything a host doesn't set explicitly is cleared,
/// so one host's provider keys or database can never leak into another.
/// </summary>
public static class TestEnvironment
{
    public static readonly string[] ManagedVariables =
    {
        "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT",
        "BUNONBRAIN_DB", "DOTNET_CONNECTION_STRING", "ConnectionStrings__Postgres",
        "JWT_SIGNING_KEY", "ADMIN_API_TOKEN",
        "SEED_ADMIN_EMAIL", "SEED_ADMIN_PASSWORD", "SEED_VIEWER_EMAIL", "SEED_VIEWER_PASSWORD",
        "SEED_OPERATOR_EMAIL", "SEED_OPERATOR_PASSWORD",
        "SIMULATOR_ENABLED", "SIMULATOR_SEED",
        "LLM_PROVIDER", "LLM_API_KEY", "LLM_MODEL", "LLM_BASE_URL", "GOOGLE_API_KEY",
        "RAG_EMBEDDING_PROVIDER", "RAG_EMBEDDING_MODEL", "RAG_EMBEDDING_API_KEY", "RAG_EMBEDDING_DIMENSIONS",
        "RAG_EMBEDDING_FAKE_FAIL", "RAG_EMBEDDING_FAKE_FAIL_AFTER", "RAG_HEALTH_INTERVAL_SECONDS",
        "RAG_HYBRID_BM25_WEIGHT", "RAG_HYBRID_VECTOR_WEIGHT",
        "FORWARDED_HEADERS_ENABLED", "TRUSTED_PROXIES", "AUTH_COOKIE_SAMESITE", "CORS_ORIGINS",
        "LOGIN_RATE_LIMIT_PER_MINUTE",
        "AI_SETTINGS_ENCRYPTION_KEY", "AI_SETTINGS_ENCRYPTION_KEY_FILE", "AI_SETTINGS_ENCRYPTION_KEY_PREVIOUS",
        "AI_SETTINGS_REFRESH_SECONDS", "RAG_EMBEDDING_PRICE_PER_MILLION_TOKENS_USD",
        "ALLOW_SELF_REGISTRATION", "PUBLIC_APP_URL", "SWAGGER_ENABLED",
        "SMTP_HOST", "SMTP_PORT", "SMTP_USERNAME", "SMTP_PASSWORD", "SMTP_FROM", "SMTP_ENABLE_SSL",
        "PYRAG_SERVICE_URL", "PYRAG_API_KEY", "PYRAG_COLLECTION_NAME", "PYRAG_LLM_MODEL",
        "PYRAG_EMBEDDING_PROVIDER", "PYRAG_EMBEDDING_MODEL", "PYRAG_TIMEOUT_SECONDS", "PYRAG_INGEST_TIMEOUT_SECONDS",
        "KNOWLEDGE_FILE_STORAGE_PATH", "KNOWLEDGE_MAX_PDF_MB", "KNOWLEDGE_FILE_BUCKET", "KNOWLEDGE_LIMIT_PDFS_PER_MONTH", "KNOWLEDGE_LIMIT_PAGES_PER_MONTH", "KNOWLEDGE_LIMIT_FIGURES_PER_MONTH", "KNOWLEDGE_LIMIT_SCANNED_PAGES_PER_MONTH", "KNOWLEDGE_LIMITS_ENFORCE", "KNOWLEDGE_LIMIT_WARN_PERCENT", "KNOWLEDGE_USAGE_TIME_ZONE",
        "CAMERA_AI_ENABLED", "CAMERA_AI_MODEL", "CAMERA_AI_OPENAI_API_KEY", "CAMERA_AI_BASE_URL", "CAMERA_AI_INTERVAL_MS", "CAMERA_AI_MIN_INTERVAL_MS",
        "CAMERA_AI_MAX_ATTEMPTS", "CAMERA_AI_TIMEOUT_SECONDS", "CAMERA_AI_DAILY_CALL_LIMIT",
        "QC_VISION_PROVIDER", "QC_VISION_MODEL", "QC_VISION_HTTP_URL", "QC_VISION_HTTP_API_KEY",
        "QC_VISION_TIMEOUT_SECONDS", "QC_VISION_MIN_CONFIDENCE", "QC_VISION_TILE_GRID", "QC_MAX_ATTEMPTS",
        "QC_IMAGE_STORAGE_PATH", "QC_IMAGE_MAX_MB", "QC_WORKER_ENABLED",
        "PRODUCTION_TIME_ZONE", "PRODUCTION_REQUIRE_SEPARATE_APPROVER", "PRODUCTION_MAX_BACKFILL_DAYS",
        "PRODUCTION_MAX_INTERVAL_HOURS", "PRODUCTION_RATE_LOOKBACK_DAYS", "PRODUCTION_RISK_SLACK_PCT",
        "PRODUCTION_OBSERVATION_MAX_AGE_DAYS",
        "MERCH_EXTRACTION_PROVIDER", "MERCH_EXTRACTION_MODEL", "MERCH_EXTRACTION_TIMEOUT_SECONDS", "MERCH_EXTRACTION_MAX_CHARS",
        "MERCH_REVIEW_CONFIDENCE", "MERCH_MAX_ATTEMPTS", "MERCH_DOCUMENT_STORAGE_PATH", "MERCH_DOCUMENT_MAX_MB", "MERCH_MAX_PAGES",
        "MERCH_WORKER_ENABLED",
        "WORKER_PHOTO_STORAGE_PATH",
        "CAMERA_FILE_STORAGE_PATH", "CAMERA_IMAGE_MAX_MB", "CAMERA_VIDEO_MAX_MB",
        "CV_SERVICE_KEY", "CV_SERVICE_FACTORIES",
        "DOCUMENT_STORAGE_PATH",
        "EXCEL_AI_ENABLED", "EXCEL_AI_STORAGE_PATH", "EXCEL_AI_BUCKET",
        "DEMO_MODE", "DEMO_BUNONBRAIN_DB", "DEMO_REQUIRE_LOGIN", "DEMO_LOGIN_EMAIL", "DEMO_LOGIN_PASSWORD", "DEMO_SESSION_HOURS", "DEMO_MAX_SESSIONS",
        "DEMO_RESET_TIME", "DEMO_TIME_ZONE", "DEMO_ADMIN_KEY",
    };

    private static readonly object Gate = new();

    public static void Apply(IReadOnlyDictionary<string, string?> values)
    {
        lock (Gate)
        {
            foreach (var name in ManagedVariables)
                Environment.SetEnvironmentVariable(name, values.TryGetValue(name, out var v) ? v : null);
            foreach (var (name, value) in values)
                if (!ManagedVariables.Contains(name))
                    throw new ArgumentException($"{name} is not a managed test variable; add it to ManagedVariables.");
        }
    }

    /// <summary>
    /// Remove the API's background services from a test host: the simulator
    /// and the RAG health monitor. Both run on timers and read provider
    /// settings from the process environment when they fire, which another
    /// test host in this process may have changed in the meantime. The
    /// startup embedding probe in Program.cs still runs synchronously.
    /// The health monitor is registered through a factory delegate, so the
    /// check below insists on finding exactly one such registration rather
    /// than silently removing something else.
    /// </summary>
    public static void RemoveBackgroundServices(IServiceCollection services)
    {
        var simulator = services.Where(d => d.ServiceType == typeof(IHostedService)
                                            && d.ImplementationType == typeof(SimulatorHostedService)).ToList();
        var factoryRegistered = services.Where(d => d.ServiceType == typeof(IHostedService)
                                                    && d.ImplementationFactory is not null).ToList();
        if (simulator.Count != 1 || factoryRegistered.Count != 1)
            throw new InvalidOperationException(
                $"Expected 1 simulator and 1 factory-registered hosted service (RagHealthMonitor); " +
                $"found {simulator.Count} and {factoryRegistered.Count}. Update RemoveBackgroundServices.");
        foreach (var d in simulator.Concat(factoryRegistered)) services.Remove(d);

        // The QC worker (registered outside the database-free Testing host):
        // tests call IQcInspectionProcessor themselves so processing is deterministic.
        foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                              && d.ImplementationType == typeof(BunonBrain.Infrastructure.Qc.QcInspectionWorker)).ToList())
            services.Remove(d);

        // The Excel AI retention sweep: tests call ExcelAiRetention.SweepAsync themselves.
        foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                              && d.ImplementationType == typeof(BunonBrain.Infrastructure.ExcelAi.Upload.ExcelAiRetentionWorker)).ToList())
            services.Remove(d);

        // The demo reset worker: the demo tests reset through IDemoResetService themselves.
        foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                              && d.ImplementationType == typeof(BunonBrain.Infrastructure.Demo.DemoResetWorker)).ToList())
            services.Remove(d);

        // The attendance review worker: tests run the review through the API so timing is deterministic.
        foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                              && d.ImplementationType == typeof(BunonBrain.Infrastructure.Attendance.AttendanceReviewWorker)).ToList())
            services.Remove(d);

        // The device health monitor: tests run the health check through the API.
        foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                              && d.ImplementationType == typeof(BunonBrain.Infrastructure.Devices.DeviceHealthMonitor)).ToList())
            services.Remove(d);

        // Likewise the merchandising document worker: tests call IMerchDocumentProcessor.
        foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                              && d.ImplementationType == typeof(BunonBrain.Infrastructure.Merchandising.MerchDocumentWorker)).ToList())
            services.Remove(d);
    }

    /// <summary>A fresh random 32-byte AI settings encryption key (base64), as the API expects it.</summary>
    public static string RandomEncryptionKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>A random value of the given byte length, base64url-encoded. Never a fixed secret.</summary>
    public static string RandomSecret(int bytes = 32) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}
