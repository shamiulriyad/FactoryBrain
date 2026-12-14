using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Application.ExcelAi.Upload;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Upload;

/// <summary>
/// Uploaded Excel/CSV files of Excel AI. The flow: <c>init</c> checks
/// permission, name, size and quotas and returns an upload slot (a signed
/// Supabase Storage URL, or the API when Supabase Storage is off); the browser
/// sends the file; <c>complete</c> reads it back and runs
/// <see cref="ExcelAiUploadPipeline"/>; the person confirms the column mapping.
/// A file belongs to one session of one person in one factory, under that
/// factory's storage prefix. Everything is audit-logged; nothing touches
/// factory data.
/// </summary>
public sealed class ExcelAiUploadService : IExcelAiUploadService
{
    public const string EntityDataset = "excel_ai_dataset";
    public const string External = "EXTERNAL";
    public static readonly TimeSpan PendingUploadLifetime = TimeSpan.FromDays(1);
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly BunonBrainDbContext _db;
    private readonly IExcelAiFileStore _store;
    private readonly IExcelAiFileScanner _scanner;
    private readonly ILogger<ExcelAiUploadService> _log;

    public ExcelAiUploadService(BunonBrainDbContext db, IExcelAiFileStore store, IExcelAiFileScanner scanner, ILogger<ExcelAiUploadService> log)
    {
        _db = db; _store = store; _scanner = scanner; _log = log;
    }

    // ── Upload slot ─────────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiUploadInitDto>> InitAsync(AccessContext caller, ExcelAiUploadInit body, string? traceId, CancellationToken ct)
    {
        var (factory, settings, perms, error) = await ExcelAiAccess.OpenAsync(_db, caller, body.FactoryId, ct);
        if (error is not null) return error.As<ExcelAiUploadInitDto>();
        if (!perms!.Contains(Permissions.ExcelAiUploadExternal)) return NoUpload<ExcelAiUploadInitDto>(caller);

        var session = await _db.ExcelAiSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == body.SessionId && s.FactoryId == factory!.Id
            && s.UserId == caller.UserId && s.Status == "ACTIVE", ct);
        if (session is null) return AccessResult<ExcelAiUploadInitDto>.NotFound("session_not_found", "Session not found.");

        string name, kind;
        try { (name, kind) = FileGuard.CheckName(body.FileName); }
        catch (UploadRejectedException rex) { return AccessResult<ExcelAiUploadInitDto>.Invalid(rex.Code, rex.Message); }
        var limits = settings!.Limits;
        var maxBytes = MaxBytes(caller, limits);
        if (body.SizeBytes <= 0) return AccessResult<ExcelAiUploadInitDto>.Invalid(RejectCodes.EmptyFile, "The file is empty.");
        if (body.SizeBytes > maxBytes)
            return AccessResult<ExcelAiUploadInitDto>.Invalid(RejectCodes.FileTooLarge, $"Files can be at most {maxBytes / (1024 * 1024)} MB here.");

        var now = DateTimeOffset.UtcNow;
        var inSession = await _db.ExcelAiDatasets.CountAsync(d => d.SessionId == session.Id && d.Origin == External
            && d.Status != "DELETED" && d.Status != "REJECTED", ct);
        if (inSession >= limits.MaxFilesPerSession)
            return AccessResult<ExcelAiUploadInitDto>.Conflict("session_file_limit", $"A session can hold at most {limits.MaxFilesPerSession} files. Delete one or start a new session.");
        var since = now.AddDays(-1);
        var today = await _db.ExcelAiDatasets.CountAsync(d => d.FactoryId == factory!.Id && d.OwnerUserId == caller.UserId && d.Origin == External && d.CreatedAt >= since, ct);
        if (today >= limits.DailyUploadsPerUser)
            return AccessResult<ExcelAiUploadInitDto>.Conflict("daily_upload_limit", $"You can upload at most {limits.DailyUploadsPerUser} files a day here. Try again later.");

        var dataset = new ExcelAiDataset
        {
            SessionId = session.Id, FactoryId = factory!.Id, OwnerUserId = caller.UserId, Origin = External, FileName = name,
            SizeBytes = body.SizeBytes, StorageKey = ExcelAiStorageKeys.New(factory.Id, kind, now), Status = "AWAITING_UPLOAD",
            CreatedAt = now, ExpiresAt = now.Add(PendingUploadLifetime),
        };
        var headers = new Dictionary<string, string>(StringComparer.Ordinal) { ["Content-Type"] = FileGuard.MimeTypes[kind] };
        ExcelAiUploadSlotDto slot;
        if (_store.DirectUpload)
        {
            ExcelAiSignedUpload signed;
            try { signed = await _store.CreateUploadUrlAsync(dataset.StorageKey!, ct); }
            catch (Exception ex) when (ex is SupabaseStorageException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                _log.LogWarning("Excel AI could not get an upload URL ({ErrorType}).", ex.GetType().Name);
                return StorageDown<ExcelAiUploadInitDto>();
            }
            headers["x-upsert"] = "false";
            slot = new ExcelAiUploadSlotDto("direct", signed.Url.ToString(), "PUT", headers, Min(signed.ExpiresAt, dataset.ExpiresAt), maxBytes);
        }
        else slot = new ExcelAiUploadSlotDto("api", $"/api/excel-ai/uploads/{dataset.Id}/content", "PUT", headers, dataset.ExpiresAt, maxBytes);

        _db.ExcelAiDatasets.Add(dataset);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.upload_started", EntityDataset, dataset.Id.ToString(), null, dataset.Status,
            $"\"{name}\" ({body.SizeBytes} bytes, {kind}) in session {session.Id}", traceId, factory.Id));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiUploadInitDto>.Created(new ExcelAiUploadInitDto(Dto(caller, dataset), slot));
    }

    public async Task<AccessResult<ExcelAiDatasetDto>> ReceiveAsync(AccessContext caller, Guid datasetId, Stream content, string? traceId, CancellationToken ct)
    {
        var found = await FindAsync(caller, datasetId, ownerOnly: true, tracking: false, ct);
        if (found.Error is not null) return found.Error.As<ExcelAiDatasetDto>();
        var (d, settings, perms) = (found.Dataset!, found.Settings!, found.Permissions!);
        if (!perms.Contains(Permissions.ExcelAiUploadExternal)) return NoUpload<ExcelAiDatasetDto>(caller);
        if (_store.DirectUpload) return AccessResult<ExcelAiDatasetDto>.Conflict("use_direct_upload", "Upload the file to the signed storage URL you were given.");
        if (d.Status != "AWAITING_UPLOAD" || d.Origin != External) return AccessResult<ExcelAiDatasetDto>.Conflict("upload_closed", "This upload is already finished.");
        if (d.ExpiresAt <= DateTimeOffset.UtcNow) return AccessResult<ExcelAiDatasetDto>.Conflict("upload_expired", "This upload slot has expired. Start the upload again.");

        var maxBytes = MaxBytes(caller, settings.Limits);
        try { await _store.SaveAsync(d.StorageKey!, content, maxBytes, ExcelAiStorageKeys.ContentType(d.StorageKey!), ct); }
        catch (FileTooLargeException) { return AccessResult<ExcelAiDatasetDto>.Invalid(RejectCodes.FileTooLarge, $"Files can be at most {maxBytes / (1024 * 1024)} MB here."); }
        catch (IOException ex)
        {
            _log.LogWarning("Excel AI could not store an upload ({ErrorType}).", ex.GetType().Name);
            return StorageDown<ExcelAiDatasetDto>();
        }
        return AccessResult<ExcelAiDatasetDto>.Ok(Dto(caller, d));
    }

    // ── Check, parse, profile ───────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiDatasetDetailDto>> CompleteAsync(AccessContext caller, Guid datasetId, string? traceId, CancellationToken ct)
    {
        var found = await FindAsync(caller, datasetId, ownerOnly: true, tracking: true, ct);
        if (found.Error is not null) return found.Error.As<ExcelAiDatasetDetailDto>();
        var (d, settings, perms) = (found.Dataset!, found.Settings!, found.Permissions!);
        if (!perms.Contains(Permissions.ExcelAiUploadExternal)) return NoUpload<ExcelAiDatasetDetailDto>(caller);
        if (d.Origin != External) return AccessResult<ExcelAiDatasetDetailDto>.Conflict("upload_closed", "This dataset is not an upload.");
        if (d.Status is "MAPPING_NEEDED" or "READY" or "REJECTED") return AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, d));
        if (d.Status != "AWAITING_UPLOAD") return AccessResult<ExcelAiDatasetDetailDto>.Conflict("upload_closed", "This upload is already being processed.");

        var limits = settings.Limits;
        var maxBytes = MaxBytes(caller, limits);
        var now = DateTimeOffset.UtcNow;
        byte[]? content;
        try { content = await _store.ReadAsync(d.StorageKey!, maxBytes, ct); }
        catch (FileTooLargeException)
        {
            await RejectAsync(caller, d, new UploadRejectedException(RejectCodes.FileTooLarge, "The file is larger than allowed.", P("maxMb", maxBytes / (1024 * 1024))), traceId, ct);
            return AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, d));
        }
        catch (Exception ex) when (ex is SupabaseStorageException or HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning("Excel AI could not read an upload ({ErrorType}).", ex.GetType().Name);
            return StorageDown<ExcelAiDatasetDetailDto>();
        }
        if (content is null) return AccessResult<ExcelAiDatasetDetailDto>.Conflict("upload_missing", "The file has not arrived yet. Upload it, then try again.");

        ExcelAiUploadPipeline.Result result;
        try { result = await ExcelAiUploadPipeline.RunAsync(d.FileName, content, maxBytes, ParseLimits.From(limits), _scanner, now, ct); }
        catch (UploadRejectedException rex)
        {
            d.SizeBytes = content.Length;
            await RejectAsync(caller, d, rex, traceId, ct);
            return AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, d));
        }

        var dataKey = ExcelAiStorageKeys.New(d.FactoryId, ExcelAiStorageKeys.DataExtension, now);
        try { await _store.SaveAsync(dataKey, new MemoryStream(ParsedDataCodec.Encode(result.Parsed)), SupabaseExcelAiFileStore.MaxObjectBytes, "application/gzip", ct); }
        catch (FileTooLargeException)
        {
            await RejectAsync(caller, d, new UploadRejectedException(RejectCodes.TooManyCells, "The file has more data than can be analysed at once."), traceId, ct);
            return AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, d));
        }
        catch (Exception ex) when (ex is SupabaseStorageException or HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning("Excel AI could not store parsed rows ({ErrorType}).", ex.GetType().Name);
            return StorageDown<ExcelAiDatasetDetailDto>();
        }

        d.DataKey = dataKey;
        d.SizeBytes = content.Length;
        d.FileHash = result.Hash;
        d.SheetsJson = JsonSerializer.Serialize(result.Sheets, Json);
        d.ProfileJson = JsonSerializer.Serialize(result.Profile, Json);
        d.Status = "MAPPING_NEEDED";
        d.ExpiresAt = now.AddDays(limits.RetentionDays);
        var session = await _db.ExcelAiSessions.FirstOrDefaultAsync(s => s.Id == d.SessionId, ct);
        if (session is not null) session.LastActiveAt = now;
        var parsedSheets = result.Sheets.Where(s => s.Parsed).ToList();
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.uploaded", EntityDataset, d.Id.ToString(), "AWAITING_UPLOAD", d.Status,
            $"\"{d.FileName}\" {content.Length} bytes, sha256 {result.Hash[..16]}…, {parsedSheets.Count} sheet(s), {parsedSheets.Sum(s => s.Rows)} row(s), scan {result.Profile.Scan}",
            traceId, d.FactoryId));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            // The same upload was completed at the same time (a double click, a retry): the other request won. Drop the rows
            // this one stored and answer with the dataset as the other left it.
            try { await _store.DeleteAsync(dataKey, CancellationToken.None); } catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning("Excel AI could not remove a duplicate upload's rows ({ErrorType}).", ex.GetType().Name); }
            _db.ChangeTracker.Clear();
            var current = await FindAsync(caller, datasetId, ownerOnly: true, tracking: false, ct);
            return current.Error is not null ? current.Error.As<ExcelAiDatasetDetailDto>() : AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, current.Dataset!));
        }
        return AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, d));
    }

    private async Task RejectAsync(AccessContext caller, ExcelAiDataset d, UploadRejectedException rex, string? traceId, CancellationToken ct)
    {
        if (d.StorageKey is { } key)
        {
            try { await _store.DeleteAsync(key, ct); }
            catch (Exception ex) when (ex is SupabaseStorageException or HttpRequestException or IOException)
            {
                _log.LogWarning("Excel AI could not delete a refused upload ({ErrorType}); the retention sweep will retry.", ex.GetType().Name);
            }
        }
        var from = d.Status;
        d.Status = "REJECTED";
        d.RejectCode = rex.Code;
        d.ProfileJson = JsonSerializer.Serialize(new { rejectParams = rex.Parameters ?? new Dictionary<string, string>() }, Json);
        // Keep the row (and the key, until the sweep confirms deletion) so the person sees why; it expires soon.
        d.ExpiresAt = DateTimeOffset.UtcNow.Add(PendingUploadLifetime);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.upload_rejected", EntityDataset, d.Id.ToString(), from, d.Status,
            $"\"{d.FileName}\" refused: {rex.Code}", traceId, d.FactoryId));
        // A second complete of the same file at the same time refuses it too: the first one's record stands.
        try { await _db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { _db.ChangeTracker.Clear(); }
    }

    // ── Read ────────────────────────────────────────────────────────────────

    public async Task<AccessResult<IReadOnlyList<ExcelAiDatasetDto>>> ListAsync(AccessContext caller, Guid sessionId, CancellationToken ct)
    {
        var s = await _db.ExcelAiSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sessionId && x.Status == "ACTIVE", ct);
        var notFound = AccessResult<IReadOnlyList<ExcelAiDatasetDto>>.NotFound("session_not_found", "Session not found.");
        if (s is null || !caller.CanAccessFactory(s.FactoryId)) return notFound;
        var perms = ExcelAiPolicy.Effective(caller, (await ExcelAiAccess.LoadSettingsAsync(_db, s.FactoryId, ct)).DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return notFound;
        if (s.UserId != caller.UserId && !perms.Contains(Permissions.ExcelAiViewAllSessions)) return notFound;
        var rows = await _db.ExcelAiDatasets.AsNoTracking().Where(d => d.SessionId == s.Id && d.Status != "DELETED")
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToListAsync(ct);
        return AccessResult<IReadOnlyList<ExcelAiDatasetDto>>.Ok(rows.Select(d => Dto(caller, d)).ToList());
    }

    public async Task<AccessResult<ExcelAiDatasetDetailDto>> GetAsync(AccessContext caller, Guid datasetId, string? traceId, CancellationToken ct)
    {
        var found = await FindAsync(caller, datasetId, ownerOnly: false, tracking: false, ct);
        if (found.Error is not null) return found.Error.As<ExcelAiDatasetDetailDto>();
        var d = found.Dataset!;
        if (d.Origin == External)
        {
            _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.dataset_viewed", EntityDataset, d.Id.ToString(), null, null,
                d.OwnerUserId == caller.UserId ? $"\"{d.FileName}\"" : $"\"{d.FileName}\" (another person's upload)", traceId, d.FactoryId));
            await _db.SaveChangesAsync(ct);
        }
        return AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, d));
    }

    // ── Mapping ─────────────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiDatasetDetailDto>> MapAsync(AccessContext caller, Guid datasetId, ExcelAiMappingWrite body, string? traceId, CancellationToken ct)
    {
        var found = await FindAsync(caller, datasetId, ownerOnly: true, tracking: true, ct);
        if (found.Error is not null) return found.Error.As<ExcelAiDatasetDetailDto>();
        var (d, perms) = (found.Dataset!, found.Permissions!);
        if (!perms.Contains(Permissions.ExcelAiUploadExternal)) return NoUpload<ExcelAiDatasetDetailDto>(caller);
        if (d.Origin != External || d.Status is not ("MAPPING_NEEDED" or "READY"))
            return AccessResult<ExcelAiDatasetDetailDto>.Conflict("not_ready_for_mapping", "Only a parsed upload can be mapped.");
        if (body.ExpectedVersion is null) return AccessResult<ExcelAiDatasetDetailDto>.Invalid("version_required", "expectedVersion is required.");
        if (body.ExpectedVersion != d.Version) return VersionConflict();
        if (body.Columns is null || body.Columns.Count == 0) return AccessResult<ExcelAiDatasetDetailDto>.Invalid("mapping_required", "Map at least one column.");
        if (body.Columns.Count > 500) return AccessResult<ExcelAiDatasetDetailDto>.Invalid("too_many_columns", "Too many columns in the mapping.");

        var profile = ReadProfile(d)!;
        var parsedNames = profile.Sheets.Select(s => s.Sheet).ToList();
        var sheetName = body.Sheet ?? (parsedNames.Count == 1 ? parsedNames[0] : null);
        var sheetProfile = profile.Sheets.FirstOrDefault(s => string.Equals(s.Sheet, sheetName, StringComparison.Ordinal));
        if (sheetProfile is null) return AccessResult<ExcelAiDatasetDetailDto>.Invalid("sheet_not_found", "Choose one of the file's sheets.");

        IReadOnlyList<ParsedSheet> data;
        try
        {
            var bytes = d.DataKey is null ? null : await _store.ReadAsync(d.DataKey, ParsedDataCodec.MaxDecodedBytes, ct);
            if (bytes is null) return AccessResult<ExcelAiDatasetDetailDto>.Conflict("dataset_data_missing", "The parsed rows of this file are gone. Upload it again.");
            data = ParsedDataCodec.Decode(bytes);
        }
        catch (Exception ex) when (ex is SupabaseStorageException or HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning("Excel AI could not read parsed rows ({ErrorType}).", ex.GetType().Name);
            return StorageDown<ExcelAiDatasetDetailDto>();
        }
        var sheet = data.FirstOrDefault(s => s.Name == sheetProfile.Sheet);
        if (sheet is null) return AccessResult<ExcelAiDatasetDetailDto>.Conflict("dataset_data_missing", "The parsed rows of this sheet are gone. Upload the file again.");

        var (mapping, errors) = ColumnMapper.Validate(sheet.Columns, body.Columns);
        if (errors.Count > 0)
        {
            return AccessResult<ExcelAiDatasetDetailDto>.Invalid(errors[0].Code, string.Join("; ", errors.Select(e => e.Column.Length == 0 ? e.Code : $"{e.Column}: {e.Code}")));
        }
        var quality = ColumnMapper.Quality(sheet, sheetProfile, mapping);
        var current = ReadMapping(d);
        var next = new DatasetMapping(current.Sheets.Where(s => s.Sheet != sheet.Name)
            .Append(new SheetMapping(sheet.Name, mapping, DateTimeOffset.UtcNow, caller.Email, quality))
            .OrderBy(s => parsedNames.IndexOf(s.Sheet)).ToList());
        var from = d.Status;
        d.MappingJson = JsonSerializer.Serialize(next, Json);
        d.Status = "READY";
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.mapping_confirmed", EntityDataset, d.Id.ToString(), from, d.Status,
            $"\"{d.FileName}\" sheet \"{sheet.Name}\": {string.Join(", ", mapping.Select(m => $"{m.Key} → {m.Value}"))}; quality {quality.Status}", traceId, d.FactoryId));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return VersionConflict(); }
        return AccessResult<ExcelAiDatasetDetailDto>.Ok(Detail(caller, d));
    }

    // ── Delete ──────────────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiDatasetDto>> DeleteAsync(AccessContext caller, Guid datasetId, string? traceId, CancellationToken ct)
    {
        var found = await FindAsync(caller, datasetId, ownerOnly: true, tracking: true, ct);
        if (found.Error is not null) return found.Error.As<ExcelAiDatasetDto>();
        var d = found.Dataset!;
        var from = d.Status;
        try { await ExcelAiDatasetEraser.EraseFilesAsync(_store, d, ct); }
        catch (Exception ex) when (ex is SupabaseStorageException or HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning("Excel AI could not delete a dataset's files ({ErrorType}).", ex.GetType().Name);
            return StorageDown<ExcelAiDatasetDto>();
        }
        ExcelAiDatasetEraser.MarkDeleted(d, DateTimeOffset.UtcNow);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.dataset_deleted", EntityDataset, d.Id.ToString(), from, d.Status,
            $"\"{d.FileName}\" and everything derived from it deleted", traceId, d.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiDatasetDto>.Ok(Dto(caller, d));
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    internal static long MaxBytes(AccessContext caller, ExcelAiLimits limits) =>
        (long)(caller.IsLineScoped ? limits.SupervisorMaxFileMb : limits.MaxFileMb) * 1024 * 1024;

    private sealed record Found(ExcelAiDataset? Dataset, ExcelAiSettings? Settings, IReadOnlySet<string>? Permissions, ExcelAiProblem? Error);

    /// <summary>
    /// A dataset the caller may see: in one of their factories, in an active session, theirs or (read-only) any with
    /// excel_ai.view_all_sessions. <paramref name="ownerOnly"/> refuses others' datasets with 403 when they can see them.
    /// </summary>
    private async Task<Found> FindAsync(AccessContext caller, Guid id, bool ownerOnly, bool tracking, CancellationToken ct)
    {
        var notFound = new ExcelAiProblem(AccessOutcome.NotFound, "dataset_not_found", "Dataset not found.");
        var q = tracking ? _db.ExcelAiDatasets : _db.ExcelAiDatasets.AsNoTracking();
        var d = await q.FirstOrDefaultAsync(x => x.Id == id && x.Status != "DELETED", ct);
        if (d is null || !caller.CanAccessFactory(d.FactoryId)) return new Found(null, null, null, notFound);
        if (!await _db.ExcelAiSessions.AnyAsync(s => s.Id == d.SessionId && s.Status == "ACTIVE", ct)) return new Found(null, null, null, notFound);
        var settings = await ExcelAiAccess.LoadSettingsAsync(_db, d.FactoryId, ct);
        var perms = ExcelAiPolicy.Effective(caller, settings.DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return new Found(null, null, null, notFound);
        if (d.OwnerUserId != caller.UserId)
        {
            if (!perms.Contains(Permissions.ExcelAiViewAllSessions)) return new Found(null, null, null, notFound);
            if (ownerOnly) return new Found(null, null, null, new ExcelAiProblem(AccessOutcome.Forbidden, "not_dataset_owner", "Only the person who uploaded this file can change or delete it."));
        }
        return new Found(d, settings, perms, null);
    }

    internal static ExcelAiDatasetDto Dto(AccessContext caller, ExcelAiDataset d) => new(
        d.Id, d.SessionId, d.FactoryId, d.Origin, d.FileName, d.SizeBytes, d.Status, d.RejectCode,
        d.Status == "REJECTED" ? RejectParams(d) : null, d.CreatedAt, d.ExpiresAt, d.OwnerUserId == caller.UserId, d.Version);

    internal static ExcelAiDatasetDetailDto Detail(AccessContext caller, ExcelAiDataset d)
    {
        var sheets = JsonSerializer.Deserialize<List<SheetInfo>>(d.SheetsJson, Json) ?? new List<SheetInfo>();
        JsonElement? snapshot = null;
        if (d.SnapshotJson is not null)
        {
            using var doc = JsonDocument.Parse(d.SnapshotJson);
            snapshot = doc.RootElement.Clone();
        }
        return new ExcelAiDatasetDetailDto(Dto(caller, d), sheets, ReadProfile(d), ReadMapping(d), snapshot,
            DatasetConcepts.All.Select(c => new ExcelAiConceptDto(c.Id, c.Type)).ToList());
    }

    internal static DatasetProfile? ReadProfile(ExcelAiDataset d)
    {
        using var doc = JsonDocument.Parse(d.ProfileJson);
        return doc.RootElement.TryGetProperty("kind", out _) ? JsonSerializer.Deserialize<DatasetProfile>(d.ProfileJson, Json) : null;
    }

    internal static DatasetMapping ReadMapping(ExcelAiDataset d)
    {
        using var doc = JsonDocument.Parse(d.MappingJson);
        return doc.RootElement.TryGetProperty("sheets", out _) ? JsonSerializer.Deserialize<DatasetMapping>(d.MappingJson, Json) ?? DatasetMapping.Empty : DatasetMapping.Empty;
    }

    private static IReadOnlyDictionary<string, string>? RejectParams(ExcelAiDataset d)
    {
        using var doc = JsonDocument.Parse(d.ProfileJson);
        if (!doc.RootElement.TryGetProperty("rejectParams", out var p) || p.ValueKind != JsonValueKind.Object) return null;
        var dict = p.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString() ?? "", StringComparer.Ordinal);
        return dict.Count == 0 ? null : dict;
    }

    private static AccessResult<T> NoUpload<T>(AccessContext caller) => AccessResult<T>.Forbidden("permission_denied",
        ExcelAiPolicy.IsReadOnlyViewer(caller.Roles) ? "The Management Viewer is read-only and does not upload files." : "You may not upload files to Excel AI here.");

    private static AccessResult<T> StorageDown<T>() =>
        AccessResult<T>.Conflict("storage_unavailable", "File storage is not reachable right now. Try again in a few minutes.");

    private static AccessResult<ExcelAiDatasetDetailDto> VersionConflict() =>
        AccessResult<ExcelAiDatasetDetailDto>.Conflict("version_conflict", "The dataset changed since you loaded it. Reload and try again.");

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
    private static Dictionary<string, string> P(string k, long v) => new() { [k] = v.ToString(System.Globalization.CultureInfo.InvariantCulture) };
}

/// <summary>Deletes a dataset's files and clears everything derived from it (used by delete and the retention sweep).</summary>
internal static class ExcelAiDatasetEraser
{
    public static async Task EraseFilesAsync(IExcelAiFileStore store, ExcelAiDataset d, CancellationToken ct)
    {
        if (d.StorageKey is { } file) await store.DeleteAsync(file, ct);
        if (d.DataKey is { } data) await store.DeleteAsync(data, ct);
    }

    public static void MarkDeleted(ExcelAiDataset d, DateTimeOffset now)
    {
        d.Status = "DELETED";
        d.DeletedAt = now;
        d.StorageKey = null;
        d.DataKey = null;
        d.SheetsJson = "[]";
        d.ProfileJson = "{}";
        d.MappingJson = "{}";
        d.SnapshotJson = null;
    }
}
