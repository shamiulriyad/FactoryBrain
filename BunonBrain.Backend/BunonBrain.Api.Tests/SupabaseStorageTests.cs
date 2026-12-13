using System.Net;
using System.Text;
using BunonBrain.Infrastructure.Qc;
using BunonBrain.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace BunonBrain.Api.Tests;

/// <summary>QC photos in Supabase Storage: settings, and the store against a fake Storage server (no network).</summary>
public sealed class SupabaseStorageTests : IDisposable
{
    private const string Url = "https://project-ref.supabase.co";
    private const string SecretKey = "sb_secret_test_value";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bb-supa-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static Func<string, string?> Env(params (string Key, string? Value)[] values)
    {
        var map = values.ToDictionary(v => v.Key, v => v.Value);
        return k => map.TryGetValue(k, out var v) ? v : null;
    }

    [Fact]
    public void Off_unless_both_the_url_and_the_secret_key_are_set()
    {
        Assert.False(SupabaseStorageOptions.FromEnvironment(Env()).Enabled);
        Assert.Null(SupabaseStorageOptions.FromEnvironment(Env()).Problem);
        Assert.False(SupabaseStorageOptions.FromEnvironment(Env(("SUPABASE_URL", Url))).Enabled);
        var keyOnly = SupabaseStorageOptions.FromEnvironment(Env(("SUPABASE_SERVICE_ROLE_KEY", SecretKey)));
        Assert.False(keyOnly.Enabled);
        Assert.NotNull(keyOnly.Problem);

        var on = SupabaseStorageOptions.FromEnvironment(Env(("NEXT_PUBLIC_SUPABASE_URL", Url + "/"), ("SUPABASE_SECRET_KEY", SecretKey)));
        Assert.True(on.Enabled);
        Assert.Equal(Url + "/", on.Url!.ToString());
        Assert.Equal(SupabaseStorageOptions.DefaultQcBucket, on.QcBucket);
    }

    [Theory]
    [InlineData("Host=aws-0-ap-southeast-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.abcdefghijklmnopqrst;Password=x", "https://abcdefghijklmnopqrst.supabase.co")]
    [InlineData("postgresql://postgres.abcdefghijklmnopqrst:pw@aws-0-ap-southeast-1.pooler.supabase.com:6543/postgres", "https://abcdefghijklmnopqrst.supabase.co")]
    [InlineData("Host=db.abcdefghijklmnopqrst.supabase.co;Database=postgres;Username=postgres;Password=x", "https://abcdefghijklmnopqrst.supabase.co")]
    [InlineData("Host=localhost;Database=postgres;Username=postgres;Password=x", null)]
    [InlineData("", null)]
    public void The_project_url_comes_from_the_database_connection(string connection, string? expected) =>
        Assert.Equal(expected, SupabaseStorageOptions.UrlFromDatabase(connection));

    [Fact]
    public void The_secret_key_alone_is_enough_on_a_supabase_database()
    {
        var o = SupabaseStorageOptions.FromEnvironment(Env(
            ("BUNONBRAIN_DB", "Host=aws-0-ap-southeast-1.pooler.supabase.com;Username=postgres.abcdefghijklmnopqrst;Password=x"),
            ("SUPABASE_SECRET_KEY", SecretKey)));
        Assert.True(o.Enabled);
        Assert.Equal("https://abcdefghijklmnopqrst.supabase.co/", o.Url!.ToString());

        // An explicit SUPABASE_URL wins.
        var explicitUrl = SupabaseStorageOptions.FromEnvironment(Env(
            ("SUPABASE_URL", Url), ("BUNONBRAIN_DB", "Username=postgres.abcdefghijklmnopqrst"), ("SUPABASE_SECRET_KEY", SecretKey)));
        Assert.Equal(Url + "/", explicitUrl.Url!.ToString());
    }

    [Theory]
    [InlineData("http://project-ref.supabase.co")]
    [InlineData("not a url")]
    public void Refuses_a_url_that_is_not_https(string url)
    {
        var o = SupabaseStorageOptions.FromEnvironment(Env(("SUPABASE_URL", url), ("SUPABASE_SERVICE_ROLE_KEY", SecretKey)));
        Assert.False(o.Enabled);
        Assert.NotNull(o.Problem);
    }

    [Fact]
    public void Refuses_a_bad_bucket_name()
    {
        var o = SupabaseStorageOptions.FromEnvironment(Env(("SUPABASE_URL", Url), ("SUPABASE_SERVICE_ROLE_KEY", SecretKey), ("QC_IMAGE_BUCKET", "../Other")));
        Assert.False(o.Enabled);
    }

    private sealed class FakeStorage : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Objects = new();
        public bool BucketExists;
        public readonly List<string> Calls = new();
        public readonly List<HttpRequestMessage> Requests = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Requests.Add(req);
            var path = req.RequestUri!.AbsolutePath;
            Calls.Add($"{req.Method} {path}");
            static HttpResponseMessage Json(HttpStatusCode code, string body) =>
                new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

            if (path == "/storage/v1/bucket" && req.Method == HttpMethod.Post)
            {
                var body = await req.Content!.ReadAsStringAsync(ct);
                Assert.Contains("\"public\":false", body);
                BucketExists = true;
                return Json(HttpStatusCode.OK, "{\"name\":\"qc-images\"}");
            }
            const string prefix = "/storage/v1/object/qc-images";
            if (!path.StartsWith(prefix)) return Json(HttpStatusCode.NotFound, "{}");
            if (!BucketExists) return Json(HttpStatusCode.BadRequest, "{\"statusCode\":\"404\",\"error\":\"Bucket not found\",\"message\":\"Bucket not found\"}");

            var key = path.Length > prefix.Length ? path[(prefix.Length + 1)..] : "";
            if (req.Method == HttpMethod.Post)
            {
                Objects[key] = await req.Content!.ReadAsByteArrayAsync(ct);
                return Json(HttpStatusCode.OK, "{\"Key\":\"x\"}");
            }
            if (req.Method == HttpMethod.Get)
                return Objects.TryGetValue(key, out var bytes)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                    : Json(HttpStatusCode.BadRequest, "{\"statusCode\":\"404\",\"error\":\"not_found\",\"message\":\"Object not found\"}");
            if (req.Method == HttpMethod.Delete)
            {
                var body = await req.Content!.ReadAsStringAsync(ct);
                foreach (var k in Objects.Keys.Where(k => body.Contains(k)).ToList()) Objects.Remove(k);
                return Json(HttpStatusCode.OK, "[]");
            }
            return Json(HttpStatusCode.MethodNotAllowed, "{}");
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private (SupabaseQcImageStore Store, FakeStorage Fake, QcOptions Qc) Make(string key = SecretKey)
    {
        var fake = new FakeStorage();
        var storage = SupabaseStorageOptions.FromEnvironment(Env(("SUPABASE_URL", Url), ("SUPABASE_SERVICE_ROLE_KEY", key)));
        var qc = QcOptions.FromEnvironment(k => k == "QC_IMAGE_STORAGE_PATH" ? _root : null, Path.GetTempPath());
        var store = new SupabaseQcImageStore(new Factory(fake), storage, qc,
            NullLogger<SupabaseQcImageStore>.Instance, NullLogger<LocalFileQcImageStore>.Instance);
        return (store, fake, qc);
    }

    private static async Task<byte[]> ReadAll(Stream s)
    {
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task Saves_creates_the_private_bucket_once_and_reads_back()
    {
        var (store, fake, _) = Make();
        var photo = new byte[] { 1, 2, 3, 4 };

        var key = await store.SaveAsync(photo, "jpg", CancellationToken.None);
        Assert.True(LocalFileQcImageStore.IsValidKey(key));
        Assert.Equal(new[] { "POST /storage/v1/object/qc-images/" + key, "POST /storage/v1/bucket", "POST /storage/v1/object/qc-images/" + key }, fake.Calls);
        Assert.Equal("image/jpeg", fake.Requests[2].Content!.Headers.ContentType!.MediaType);

        // The new secret key goes in apikey only; it is never sent as a bearer token.
        Assert.Equal(SecretKey, fake.Requests[0].Headers.GetValues("apikey").Single());
        Assert.Null(fake.Requests[0].Headers.Authorization);

        await store.SaveAsync(photo, "png", CancellationToken.None);
        Assert.Single(fake.Calls, c => c == "POST /storage/v1/bucket");

        await using var s = await store.OpenReadAsync(key, CancellationToken.None);
        Assert.Equal(photo, await ReadAll(s!));
    }

    [Fact]
    public async Task A_legacy_jwt_key_is_also_sent_as_the_bearer_token()
    {
        var (store, fake, _) = Make("eyJhbGciOiJIUzI1NiJ9.e30.sig");
        fake.BucketExists = true;
        await store.SaveAsync(new byte[] { 9 }, "webp", CancellationToken.None);
        Assert.Equal("Bearer", fake.Requests[0].Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task A_photo_missing_from_the_bucket_falls_back_to_the_local_disk()
    {
        var (store, fake, qc) = Make();
        fake.BucketExists = true;
        var local = new LocalFileQcImageStore(qc, NullLogger<LocalFileQcImageStore>.Instance);
        var oldKey = await local.SaveAsync(new byte[] { 7, 7 }, "png", CancellationToken.None);

        await using var s = await store.OpenReadAsync(oldKey, CancellationToken.None);
        Assert.Equal(new byte[] { 7, 7 }, await ReadAll(s!));

        Assert.Null(await store.OpenReadAsync("2026/12/" + new string('a', 32) + ".jpg", CancellationToken.None));
    }

    [Fact]
    public async Task Invalid_keys_never_reach_storage()
    {
        var (store, fake, _) = Make();
        Assert.Null(await store.OpenReadAsync("../../etc/passwd", CancellationToken.None));
        Assert.Null(await store.OpenReadAsync("2026/12/abc.jpg", CancellationToken.None));
        await store.DeleteAsync("../x", CancellationToken.None);
        Assert.Empty(fake.Calls);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(new byte[] { 1 }, "exe", CancellationToken.None));
    }

    [Fact]
    public async Task Delete_removes_the_object()
    {
        var (store, fake, _) = Make();
        var key = await store.SaveAsync(new byte[] { 5 }, "jpg", CancellationToken.None);
        await store.DeleteAsync(key, CancellationToken.None);
        Assert.Empty(fake.Objects);
        Assert.Null(await store.OpenReadAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task A_storage_failure_is_an_error_not_a_missing_photo()
    {
        var failing = new Factory(new StatusHandler(HttpStatusCode.InternalServerError));
        var storage = SupabaseStorageOptions.FromEnvironment(Env(("SUPABASE_URL", Url), ("SUPABASE_SERVICE_ROLE_KEY", SecretKey)));
        var qc = QcOptions.FromEnvironment(k => k == "QC_IMAGE_STORAGE_PATH" ? _root : null, Path.GetTempPath());
        var store = new SupabaseQcImageStore(failing, storage, qc, NullLogger<SupabaseQcImageStore>.Instance, NullLogger<LocalFileQcImageStore>.Instance);
        await Assert.ThrowsAsync<SupabaseStorageException>(() => store.SaveAsync(new byte[] { 1 }, "jpg", CancellationToken.None));
        await Assert.ThrowsAsync<SupabaseStorageException>(() => store.OpenReadAsync("2026/12/" + new string('b', 32) + ".jpg", CancellationToken.None));
    }

    private sealed class StatusHandler(HttpStatusCode code) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent("{}") });
    }
}

/// <summary>Runs only when SUPABASE_STORAGE_LIVE_TEST=1 and the Supabase URL and secret key are in the environment.</summary>
public sealed class SupabaseLiveFactAttribute : FactAttribute
{
    public SupabaseLiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SUPABASE_STORAGE_LIVE_TEST") != "1"
            || !SupabaseStorageOptions.FromEnvironment(Environment.GetEnvironmentVariable).Enabled)
            Skip = "Live Supabase Storage test: set SUPABASE_STORAGE_LIVE_TEST=1, SUPABASE_URL and SUPABASE_SERVICE_ROLE_KEY.";
    }
}

/// <summary>The real bucket: upload, read back and delete one tiny image; nothing is left behind.</summary>
public sealed class SupabaseStorageLiveTests
{
    private sealed class Factory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new() { Timeout = TimeSpan.FromSeconds(60) };
    }

    [SupabaseLiveFact]
    public async Task Round_trip_in_the_real_bucket()
    {
        var storage = SupabaseStorageOptions.FromEnvironment(Environment.GetEnvironmentVariable);
        var root = Path.Combine(Path.GetTempPath(), "bb-supa-live-" + Guid.NewGuid().ToString("N"));
        var qc = QcOptions.FromEnvironment(k => k == "QC_IMAGE_STORAGE_PATH" ? root : null, Path.GetTempPath());
        var store = new SupabaseQcImageStore(new Factory(), storage, qc,
            NullLogger<SupabaseQcImageStore>.Instance, NullLogger<LocalFileQcImageStore>.Instance);

        // A 1×1 transparent PNG.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");
        var key = await store.SaveAsync(png, "png", CancellationToken.None);
        try
        {
            await using var s = await store.OpenReadAsync(key, CancellationToken.None);
            Assert.NotNull(s);
            using var ms = new MemoryStream();
            await s!.CopyToAsync(ms);
            Assert.Equal(png, ms.ToArray());
        }
        finally
        {
            await store.DeleteAsync(key, CancellationToken.None);
        }
        Assert.Null(await store.OpenReadAsync(key, CancellationToken.None));
    }
}
