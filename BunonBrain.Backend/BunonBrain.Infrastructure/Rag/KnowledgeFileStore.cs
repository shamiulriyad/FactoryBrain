using System.Text.RegularExpressions;
using BunonBrain.Infrastructure.Storage;

namespace BunonBrain.Infrastructure.Rag;

/// <summary>
/// Settings for uploaded Knowledge PDFs, read once from the environment:
/// <list type="bullet">
///   <item><c>KNOWLEDGE_FILE_STORAGE_PATH</c> (default <c>&lt;content root&gt;/App_Data/knowledge-files</c>)</item>
///   <item><c>KNOWLEDGE_MAX_PDF_MB</c> (default 50; keep it at or below <c>PYRAG_MAX_UPLOAD_MB</c> on the RAG service)</item>
///   <item><c>KNOWLEDGE_FILE_BUCKET</c> (default <c>knowledge-files</c>): the private Supabase Storage bucket used
///   when Supabase Storage is configured, so originals survive deploys.</item>
/// </list>
/// </summary>
public sealed record KnowledgeFileOptions(string StoragePath, long MaxPdfBytes, string Bucket)
{
    public const string DefaultBucket = "knowledge-files";

    public static KnowledgeFileOptions FromEnvironment(Func<string, string?> env, string contentRoot)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var mb = int.TryParse(Clean(env("KNOWLEDGE_MAX_PDF_MB")), out var m) && m is > 0 and <= 500 ? m : 50;
        return new KnowledgeFileOptions(
            Clean(env("KNOWLEDGE_FILE_STORAGE_PATH")) ?? Path.Combine(contentRoot, "App_Data", "knowledge-files"),
            mb * 1024L * 1024L,
            Clean(env("KNOWLEDGE_FILE_BUCKET")) ?? DefaultBucket);
    }
}

/// <summary>
/// Where uploaded Knowledge PDFs are kept, so the copy in the Python RAG
/// service (what Ask searches) can be sent again after a failure. Keys look
/// like <c>yyyy/MM/&lt;32 hex&gt;.pdf</c> and are validated on every call.
/// </summary>
public interface IKnowledgeFileStore
{
    Task<string> SaveAsync(byte[] content, CancellationToken ct);
    /// <summary>The file's bytes; null when the key is invalid or the file is gone.</summary>
    Task<byte[]?> ReadAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

/// <summary>Knowledge PDFs on the API's own disk (<see cref="KnowledgeFileOptions.StoragePath"/>).</summary>
public sealed partial class LocalKnowledgeFileStore : IKnowledgeFileStore
{
    [GeneratedRegex(@"^[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\.pdf$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    private readonly SafeFileStore _files;

    public LocalKnowledgeFileStore(KnowledgeFileOptions options, ILogger<LocalKnowledgeFileStore> log)
    {
        _files = new SafeFileStore(options.StoragePath, new[] { "pdf" }, log, "Knowledge PDF");
    }

    public static bool IsValidKey(string? key) => key is not null && KeyPattern().IsMatch(key);

    public Task<string> SaveAsync(byte[] content, CancellationToken ct) => _files.SaveAsync(content, "pdf", ct);

    public async Task<byte[]?> ReadAsync(string key, CancellationToken ct)
    {
        if (!IsValidKey(key)) return null;
        await using var stream = await _files.OpenReadAsync(key, ct);
        if (stream is null) return null;
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        return copy.ToArray();
    }

    public Task DeleteAsync(string key, CancellationToken ct) => IsValidKey(key) ? _files.DeleteAsync(key, ct) : Task.CompletedTask;
}

/// <summary>
/// Knowledge PDFs in a private Supabase Storage bucket, so they survive
/// deploys. A file not in the bucket is looked for on the local disk.
/// </summary>
public sealed class SupabaseKnowledgeFileStore : IKnowledgeFileStore
{
    private readonly SupabaseBucket _bucket;
    private readonly LocalKnowledgeFileStore _local;

    public SupabaseKnowledgeFileStore(IHttpClientFactory http, SupabaseStorageOptions storage, KnowledgeFileOptions options,
        ILogger<SupabaseKnowledgeFileStore> log, ILogger<LocalKnowledgeFileStore> localLog)
    {
        _bucket = new SupabaseBucket(http, storage, options.Bucket, options.MaxPdfBytes, new[] { "application/pdf" }, log);
        _local = new LocalKnowledgeFileStore(options, localLog);
    }

    public async Task<string> SaveAsync(byte[] content, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var key = $"{now:yyyy}/{now:MM}/{Guid.NewGuid():N}.pdf";
        await _bucket.UploadAsync(key, content, "application/pdf", ct);
        return key;
    }

    public async Task<byte[]?> ReadAsync(string key, CancellationToken ct)
    {
        if (!LocalKnowledgeFileStore.IsValidKey(key)) return null;
        return await _bucket.DownloadAsync(key, ct) ?? await _local.ReadAsync(key, ct);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        if (!LocalKnowledgeFileStore.IsValidKey(key)) return;
        await _bucket.DeleteAsync(key, ct);
        await _local.DeleteAsync(key, ct);
    }
}
