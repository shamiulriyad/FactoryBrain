using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace BunonBrain.Infrastructure.Storage;

/// <summary>
/// Settings for Supabase Storage, the file store that survives deploys. On when
/// the server-only secret key (<c>SUPABASE_SERVICE_ROLE_KEY</c>, or
/// <c>SUPABASE_SECRET_KEY</c>) is set and the project URL is known: from
/// <c>SUPABASE_URL</c>, else <c>NEXT_PUBLIC_SUPABASE_URL</c>, else worked out
/// from the Supabase database connection (<c>BUNONBRAIN_DB</c>), whose user
/// name or host carries the project id. The key never leaves the API and is
/// never logged. Buckets are private: files are only served through the API,
/// after its own permission checks.
/// </summary>
public sealed class SupabaseStorageOptions
{
    public Uri? Url { get; init; }
    public string? ServiceKey { get; init; }
    /// <summary>Bucket for QC inspection photos (<c>QC_IMAGE_BUCKET</c>, default <c>qc-images</c>).</summary>
    public string QcBucket { get; init; } = DefaultQcBucket;
    /// <summary>Why the settings can't be used (e.g. a URL without a key); null when fine or simply off.</summary>
    public string? Problem { get; init; }

    public const string DefaultQcBucket = "qc-images";
    public bool Enabled => Url is not null && !string.IsNullOrEmpty(ServiceKey);

    public static SupabaseStorageOptions FromEnvironment(Func<string, string?> env)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var rawUrl = Clean(env("SUPABASE_URL")) ?? Clean(env("NEXT_PUBLIC_SUPABASE_URL")) ?? UrlFromDatabase(env("BUNONBRAIN_DB"));
        var key = Clean(env("SUPABASE_SERVICE_ROLE_KEY")) ?? Clean(env("SUPABASE_SECRET_KEY"));
        var bucket = Clean(env("QC_IMAGE_BUCKET")) ?? DefaultQcBucket;

        if (!System.Text.RegularExpressions.Regex.IsMatch(bucket, "^[a-z0-9][a-z0-9_-]{2,62}$"))
            return new SupabaseStorageOptions { Problem = "QC_IMAGE_BUCKET must be 3–63 lower-case letters, digits, '-' or '_'" };
        if (rawUrl is null || key is null)
            return new SupabaseStorageOptions
            {
                QcBucket = bucket,
                Problem = key is not null ? "the Supabase secret key is set but the project URL is unknown (set SUPABASE_URL)" : null,
            };
        if (!Uri.TryCreate(rawUrl.TrimEnd('/') + "/", UriKind.Absolute, out var url)
            || !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)))
            return new SupabaseStorageOptions { QcBucket = bucket, Problem = "SUPABASE_URL must be an https:// address" };
        return new SupabaseStorageOptions { Url = url, ServiceKey = key, QcBucket = bucket };
    }

    /// <summary>
    /// <c>https://&lt;project id&gt;.supabase.co</c> from a Supabase connection string:
    /// the pooler user name <c>postgres.&lt;id&gt;</c> or the direct host
    /// <c>db.&lt;id&gt;.supabase.co</c>. Null for any other database.
    /// </summary>
    public static string? UrlFromDatabase(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(connection,
            @"(?:\bpostgres\.(?<id>[a-z0-9]{15,40})\b)|(?:\bdb\.(?<id>[a-z0-9]{15,40})\.supabase\.co\b)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return m.Success ? $"https://{m.Groups["id"].Value}.supabase.co" : null;
    }
}

/// <summary>Supabase Storage refused or failed a request (status only; the response body is not kept, it may echo the path).</summary>
public sealed class SupabaseStorageException(string message) : Exception(message);

/// <summary>
/// A minimal client for one private Supabase Storage bucket: upload, download
/// and delete by object path, creating the bucket on first use. The caller
/// validates paths; this class only escapes them.
/// </summary>
public sealed class SupabaseBucket
{
    public const string HttpClientName = "supabase-storage";

    private readonly IHttpClientFactory _http;
    private readonly SupabaseStorageOptions _opts;
    private readonly string _bucket;
    private readonly long _maxBytes;
    private readonly string[] _mimeTypes;
    private readonly ILogger _log;
    private int _bucketReady;

    public SupabaseBucket(IHttpClientFactory http, SupabaseStorageOptions opts, string bucket, long maxBytes, string[] mimeTypes, ILogger log)
    {
        if (!opts.Enabled) throw new InvalidOperationException("Supabase Storage is not configured.");
        _http = http; _opts = opts; _bucket = bucket; _maxBytes = maxBytes; _mimeTypes = mimeTypes; _log = log;
    }

    private Uri ObjectUri(string path) =>
        new(_opts.Url!, $"storage/v1/object/{Uri.EscapeDataString(_bucket)}/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}");

    private HttpRequestMessage Request(HttpMethod method, Uri uri)
    {
        var req = new HttpRequestMessage(method, uri);
        req.Headers.TryAddWithoutValidation("apikey", _opts.ServiceKey);
        // Legacy service_role keys are JWTs and go in Authorization as well; the newer
        // sb_secret_ keys work through the apikey header alone.
        if (_opts.ServiceKey!.StartsWith("eyJ", StringComparison.Ordinal))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opts.ServiceKey);
        return req;
    }

    private HttpClient Client() => _http.CreateClient(HttpClientName);

    private static async Task<bool> IsMissingAsync(HttpResponseMessage res, string word, CancellationToken ct)
    {
        if (res.StatusCode == HttpStatusCode.NotFound) return true;
        if (res.StatusCode != HttpStatusCode.BadRequest) return false;
        var body = await res.Content.ReadAsStringAsync(ct);
        return body.Contains(word, StringComparison.OrdinalIgnoreCase) || body.Contains("\"404\"", StringComparison.Ordinal);
    }

    public async Task UploadAsync(string path, byte[] content, string contentType, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = Request(HttpMethod.Post, ObjectUri(path));
            req.Content = new ByteArrayContent(content);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            req.Headers.TryAddWithoutValidation("x-upsert", "false");
            req.Headers.CacheControl = new CacheControlHeaderValue { Private = true, MaxAge = TimeSpan.FromHours(1) };
            using var res = await Client().SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return;
            if (attempt == 0 && Volatile.Read(ref _bucketReady) == 0 && await IsMissingAsync(res, "bucket", ct))
            {
                await EnsureBucketAsync(ct);
                continue;
            }
            throw new SupabaseStorageException($"Supabase Storage upload failed ({(int)res.StatusCode}).");
        }
    }

    /// <summary>
    /// A signed URL the browser can PUT one object to, at exactly <paramref name="path"/>, without any
    /// key (Supabase Storage keeps it valid for two hours). Creates the bucket first if it is missing.
    /// The secret key stays here; the URL carries only a token for that one path.
    /// </summary>
    public async Task<Uri> CreateSignedUploadUrlAsync(string path, CancellationToken ct)
    {
        var escaped = string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
        for (var attempt = 0; ; attempt++)
        {
            using var req = Request(HttpMethod.Post, new Uri(_opts.Url!, $"storage/v1/object/upload/sign/{Uri.EscapeDataString(_bucket)}/{escaped}"));
            req.Content = JsonContent.Create(new { });
            using var res = await Client().SendAsync(req, ct);
            if (res.IsSuccessStatusCode)
            {
                var body = await res.Content.ReadFromJsonAsync<SignedUrlBody>(ct);
                var rel = body?.Url;
                if (rel is null || !rel.StartsWith("/object/upload/sign/", StringComparison.Ordinal) || !rel.Contains("token=", StringComparison.Ordinal))
                    throw new SupabaseStorageException("Supabase Storage returned an unexpected signed upload URL.");
                return new Uri(_opts.Url!, "storage/v1" + rel);
            }
            if (attempt == 0 && Volatile.Read(ref _bucketReady) == 0 && await IsMissingAsync(res, "bucket", ct))
            {
                await EnsureBucketAsync(ct);
                continue;
            }
            throw new SupabaseStorageException($"Supabase Storage could not sign an upload ({(int)res.StatusCode}).");
        }
    }

    private sealed record SignedUrlBody([property: System.Text.Json.Serialization.JsonPropertyName("url")] string? Url);

    /// <summary>The object's bytes, or null when it doesn't exist.</summary>
    public async Task<byte[]?> DownloadAsync(string path, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get, ObjectUri(path));
        using var res = await Client().SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.IsSuccessStatusCode)
        {
            if (res.Content.Headers.ContentLength is { } len && len > _maxBytes) throw new SupabaseStorageException("Stored object is larger than allowed.");
            return await res.Content.ReadAsByteArrayAsync(ct);
        }
        if (await IsMissingAsync(res, "not", ct)) return null;
        throw new SupabaseStorageException($"Supabase Storage download failed ({(int)res.StatusCode}).");
    }

    public async Task DeleteAsync(string path, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Delete, new Uri(_opts.Url!, $"storage/v1/object/{Uri.EscapeDataString(_bucket)}"));
        req.Content = JsonContent.Create(new { prefixes = new[] { path } });
        using var res = await Client().SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
            _log.LogWarning("Supabase Storage delete failed ({Status}).", (int)res.StatusCode);
    }

    /// <summary>Creates the bucket as private, with the size and type limits; "already exists" counts as done.</summary>
    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        using var req = Request(HttpMethod.Post, new Uri(_opts.Url!, "storage/v1/bucket"));
        req.Content = JsonContent.Create(new
        {
            id = _bucket,
            name = _bucket,
            @public = false,
            file_size_limit = _maxBytes,
            allowed_mime_types = _mimeTypes,
        });
        using var res = await Client().SendAsync(req, ct);
        if (res.IsSuccessStatusCode)
            _log.LogInformation("Created the private Supabase Storage bucket {Bucket}.", _bucket);
        else if (res.StatusCode != HttpStatusCode.Conflict
                 && !(await res.Content.ReadAsStringAsync(ct)).Contains("exists", StringComparison.OrdinalIgnoreCase))
            throw new SupabaseStorageException($"Could not create the Supabase Storage bucket ({(int)res.StatusCode}).");
        Volatile.Write(ref _bucketReady, 1);
    }
}
