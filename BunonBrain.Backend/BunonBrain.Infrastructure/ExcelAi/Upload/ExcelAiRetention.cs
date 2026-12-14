using BunonBrain.Application.Abstractions;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BunonBrain.Infrastructure.ExcelAi.Upload;

/// <summary>
/// Deletes datasets whose retention date has passed: the uploaded file, the
/// parsed rows and everything derived from them (profile, mapping, snapshot
/// result). The row stays as a tombstone (status DELETED) for the audit trail.
/// Unfinished uploads expire after a day; refused files too. A file the store
/// can't delete now is retried on the next sweep.
/// </summary>
public static class ExcelAiRetention
{
    public static readonly AuditActor SystemActor = new(null, "system:excel-ai-retention", "System");

    public static async Task<int> SweepAsync(BunonBrainDbContext db, IExcelAiFileStore store, ILogger log, DateTimeOffset now, int batch, CancellationToken ct)
    {
        var due = await db.ExcelAiDatasets.Where(d => d.DeletedAt == null && d.ExpiresAt <= now)
            .OrderBy(d => d.ExpiresAt).Take(batch).ToListAsync(ct);
        var done = 0;
        foreach (var d in due)
        {
            try { await ExcelAiDatasetEraser.EraseFilesAsync(store, d, ct); }
            catch (Exception ex) when (ex is SupabaseStorageException or HttpRequestException or IOException)
            {
                log.LogWarning("Excel AI retention could not delete a dataset's files ({ErrorType}); will retry.", ex.GetType().Name);
                continue;
            }
            var from = d.Status;
            ExcelAiDatasetEraser.MarkDeleted(d, now);
            db.AuditLog.Add(AccessAudit.Entry(SystemActor, "excel_ai.dataset_expired", ExcelAiUploadService.EntityDataset, d.Id.ToString(), from, d.Status,
                $"\"{d.FileName}\" ({d.Origin}) deleted at the end of its retention", null, d.FactoryId));
            done++;
        }
        if (done > 0) await db.SaveChangesAsync(ct);
        return done;
    }
}

/// <summary>Runs <see cref="ExcelAiRetention.SweepAsync"/> every 15 minutes.</summary>
public sealed class ExcelAiRetentionWorker : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);
    public const int Batch = 200;

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ExcelAiRetentionWorker> _log;

    public ExcelAiRetentionWorker(IServiceScopeFactory scopes, ILogger<ExcelAiRetentionWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
                var store = scope.ServiceProvider.GetRequiredService<IExcelAiFileStore>();
                int n;
                do { n = await ExcelAiRetention.SweepAsync(db, store, _log, DateTimeOffset.UtcNow, Batch, stoppingToken); }
                while (n == Batch && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _log.LogWarning("Excel AI retention sweep failed ({ErrorType}); will retry.", ex.GetType().Name);
            }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
