using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Infrastructure.Storage;

namespace BunonBrain.Infrastructure.Qc;

/// <summary>
/// Inspection photos in a private Supabase Storage bucket, so they survive
/// deploys and restarts (the API's own disk may not). Keys keep the local
/// store's shape, <c>yyyy/MM/&lt;32 hex&gt;.&lt;ext&gt;</c>, and are checked
/// before every call. A photo that is not in the bucket is looked for on the
/// local disk, so photos saved before the switch still open.
/// </summary>
public sealed class SupabaseQcImageStore : IQcImageStore
{
    private static readonly Dictionary<string, string> MimeByExtension = new(StringComparer.Ordinal)
    {
        ["jpg"] = "image/jpeg",
        ["png"] = "image/png",
        ["webp"] = "image/webp",
    };

    private readonly SupabaseBucket _bucket;
    private readonly LocalFileQcImageStore _local;
    private readonly ILogger<SupabaseQcImageStore> _log;

    public SupabaseQcImageStore(IHttpClientFactory http, SupabaseStorageOptions storage, QcOptions qc,
        ILogger<SupabaseQcImageStore> log, ILogger<LocalFileQcImageStore> localLog)
    {
        _bucket = new SupabaseBucket(http, storage, storage.QcBucket, qc.MaxImageBytes, MimeByExtension.Values.ToArray(), log);
        _local = new LocalFileQcImageStore(qc, localLog);
        _log = log;
    }

    public async Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct)
    {
        if (!MimeByExtension.TryGetValue(extension, out var mime)) throw new ArgumentException("unsupported QC image extension", nameof(extension));
        var now = DateTime.UtcNow;
        var key = $"{now:yyyy}/{now:MM}/{Guid.NewGuid():N}.{extension}";
        await _bucket.UploadAsync(key, content, mime, ct);
        return key;
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        if (!LocalFileQcImageStore.IsValidKey(key))
        {
            _log.LogWarning("Rejected an invalid QC image storage key.");
            return null;
        }
        var bytes = await _bucket.DownloadAsync(key, ct);
        if (bytes is not null) return new MemoryStream(bytes, writable: false);
        return await _local.OpenReadAsync(key, ct);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        if (!LocalFileQcImageStore.IsValidKey(key)) return;
        await _bucket.DeleteAsync(key, ct);
        await _local.DeleteAsync(key, ct);
    }
}
