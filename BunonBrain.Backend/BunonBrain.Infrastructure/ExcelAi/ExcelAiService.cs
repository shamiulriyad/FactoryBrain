using BunonBrain.Application.History;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi;

/// <summary>The language model status from the shared AI client (Settings → AI).</summary>
public sealed class DocumentAiModelStatus : IExcelAiModelStatus
{
    private readonly DocumentAiClient _ai;
    public DocumentAiModelStatus(DocumentAiClient ai) { _ai = ai; }
    public DocAiStatus Status() => _ai.Status();
}

/// <summary>
/// Excel AI status, sessions and settings. A session belongs to one person in
/// one factory: others see it only with excel_ai.view_all_sessions in that
/// factory, and only its owner renames or deletes it (soft delete, audited).
/// Anything outside the caller's reach is "not found". A factory's role
/// switches are applied on every call (<see cref="ExcelAiPolicy.Effective(AccessContext, IReadOnlyCollection{string})"/>).
/// </summary>
public sealed class ExcelAiService : IExcelAiService
{
    public const string EntitySession = "excel_ai_session";
    public const string EntitySettings = "excel_ai_settings";
    public const string DefaultTitle = "New analysis";
    public const int MaxTitle = 120;
    public const int MaxPageSize = 100;

    private readonly BunonBrainDbContext _db;
    private readonly IExcelAiModelStatus _model;

    private readonly BunonBrain.Infrastructure.ExcelAi.Runtime.ExcelAiModelBreaker _breaker;

    public ExcelAiService(BunonBrainDbContext db, IExcelAiModelStatus model, BunonBrain.Infrastructure.ExcelAi.Runtime.ExcelAiModelBreaker breaker)
    {
        _db = db; _model = model; _breaker = breaker;
    }

    // ── Status ──────────────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiStatusDto>> StatusAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var f = await ResolveFactoryAsync(caller, factoryId, ct);
        if (f.Error is not null) return Fail<ExcelAiStatusDto>(f.Error);
        var settings = await LoadSettingsAsync(f.Factory!.Id, ct);
        var perms = ExcelAiPolicy.Effective(caller, settings.DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return SwitchedOff<ExcelAiStatusDto>();

        var model = _model.Status();
        // Degraded: no model configured, or the model keeps failing (the circuit breaker is open).
        var failing = model.Configured && _breaker.IsOpen;
        return AccessResult<ExcelAiStatusDto>.Ok(new ExcelAiStatusDto(
            f.Factory.Id, f.Factory.Name,
            Health: model.Configured && !failing ? "online" : "degraded",
            HealthReason: !model.Configured ? "excelAi.health.modelNotConfigured" : failing ? "excelAi.health.modelFailing" : null,
            Provider: model.Configured ? model.Provider : null,
            Model: model.Configured ? model.Model : null,
            PromptVersion: ExcelAiOptions.PromptVersion,
            Capabilities: Capabilities(caller, perms),
            Limits: ExcelAiLimitsDto.From(settings.Limits),
            Ruleset: ExcelAiRulesetDto.From(await ExcelAiRulesets.ActiveAsync(_db, f.Factory.Id, ct)),
            CheckedAt: DateTimeOffset.UtcNow));
    }

    internal static ExcelAiCapabilitiesDto Capabilities(AccessContext caller, IReadOnlySet<string> perms)
    {
        bool Has(string p) => perms.Contains(p);
        var readOnly = ExcelAiPolicy.IsReadOnlyViewer(caller.Roles);
        string? Reason(string p) => Has(p) ? null : readOnly ? "excelAi.reason.viewerReadOnly" : "excelAi.reason.noPermission";
        return new ExcelAiCapabilitiesDto(
            Has(Permissions.ExcelAiView), Has(Permissions.ExcelAiQueryInternal), Has(Permissions.ExcelAiUploadExternal),
            Has(Permissions.ExcelAiRunAnalysis), Has(Permissions.ExcelAiSimulate), Has(Permissions.ExcelAiExport),
            Has(Permissions.ExcelAiApplyDraft), Has(Permissions.ExcelAiScheduleReport), Has(Permissions.ExcelAiViewAllSessions),
            Has(Permissions.ExcelAiManageSettings), readOnly,
            Reason(Permissions.ExcelAiUploadExternal), Reason(Permissions.ExcelAiApplyDraft));
    }

    // ── Sessions ────────────────────────────────────────────────────────────

    public async Task<AccessResult<PagedResult<ExcelAiSessionDto>>> ListSessionsAsync(AccessContext caller, ExcelAiSessionQuery query, CancellationToken ct)
    {
        var f = await ResolveFactoryAsync(caller, query.FactoryId, ct);
        if (f.Error is not null) return Fail<PagedResult<ExcelAiSessionDto>>(f.Error);
        var perms = ExcelAiPolicy.Effective(caller, (await LoadSettingsAsync(f.Factory!.Id, ct)).DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return SwitchedOff<PagedResult<ExcelAiSessionDto>>();
        if (query.All && !perms.Contains(Permissions.ExcelAiViewAllSessions))
            return AccessResult<PagedResult<ExcelAiSessionDto>>.Forbidden("all_sessions_not_allowed", "Only people who may see every session of the factory can list them.");

        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var q = _db.ExcelAiSessions.AsNoTracking().Where(s => s.FactoryId == f.Factory.Id && s.Status == "ACTIVE");
        if (!query.All) q = q.Where(s => s.UserId == caller.UserId);
        var days = HistoryWindow.Of(query.From, query.To);
        if (days.From is { } since) q = q.Where(s => s.LastActiveAt >= since);
        if (days.Before is { } before) q = q.Where(s => s.LastActiveAt < before);
        if (Clean(query.Search) is { } search)
        {
            var pattern = $"%{search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            q = q.Where(s => EF.Functions.ILike(s.Title, pattern, "\\") || (query.All && EF.Functions.ILike(s.UserEmail, pattern, "\\")));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(s => s.LastActiveAt).ThenBy(s => s.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return AccessResult<PagedResult<ExcelAiSessionDto>>.Ok(new PagedResult<ExcelAiSessionDto>(await DtosAsync(caller, rows, ct), page, size, total));
    }

    public async Task<AccessResult<ExcelAiSessionDetailDto>> CreateSessionAsync(AccessContext caller, ExcelAiSessionCreate body, string? traceId, CancellationToken ct)
    {
        var f = await ResolveFactoryAsync(caller, body.FactoryId, ct);
        if (f.Error is not null) return Fail<ExcelAiSessionDetailDto>(f.Error);
        var perms = ExcelAiPolicy.Effective(caller, (await LoadSettingsAsync(f.Factory!.Id, ct)).DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return SwitchedOff<ExcelAiSessionDetailDto>();
        var title = Clean(body.Title) ?? DefaultTitle;
        if (title.Length > MaxTitle) return AccessResult<ExcelAiSessionDetailDto>.Invalid("title_too_long", $"A title has at most {MaxTitle} characters.");

        var now = DateTimeOffset.UtcNow;
        var s = new ExcelAiSession { FactoryId = f.Factory.Id, UserId = caller.UserId, UserEmail = caller.Email, Title = title, CreatedAt = now, LastActiveAt = now };
        _db.ExcelAiSessions.Add(s);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.session_created", EntitySession, s.Id.ToString(), null, s.Status, $"Excel AI session \"{title}\"", traceId, s.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiSessionDetailDto>.Created(new ExcelAiSessionDetailDto((await DtosAsync(caller, new[] { s }, ct))[0], Array.Empty<ExcelAiMessageDto>()));
    }

    public async Task<AccessResult<ExcelAiSessionDetailDto>> GetSessionAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var found = await FindVisibleAsync(caller, id, tracking: false, ct);
        if (found.Error is not null) return Fail<ExcelAiSessionDetailDto>(found.Error);
        var s = found.Session!;
        var messages = await _db.ExcelAiMessages.AsNoTracking().Where(m => m.SessionId == s.Id).OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).ToListAsync(ct);
        var dtos = messages.Select(m => new ExcelAiMessageDto(m.Id, m.Role, Parse(m.ContentJson), m.RunId, m.CreatedAt)).ToList();
        return AccessResult<ExcelAiSessionDetailDto>.Ok(new ExcelAiSessionDetailDto((await DtosAsync(caller, new[] { s }, ct))[0], dtos));
    }

    public async Task<AccessResult<ExcelAiSessionDto>> RenameSessionAsync(AccessContext caller, Guid id, ExcelAiSessionRename body, string? traceId, CancellationToken ct)
    {
        var found = await FindVisibleAsync(caller, id, tracking: true, ct);
        if (found.Error is not null) return Fail<ExcelAiSessionDto>(found.Error);
        var s = found.Session!;
        if (s.UserId != caller.UserId) return NotOwner<ExcelAiSessionDto>();
        var title = Clean(body.Title);
        if (title is null) return AccessResult<ExcelAiSessionDto>.Invalid("title_required", "Give the session a title.");
        if (title.Length > MaxTitle) return AccessResult<ExcelAiSessionDto>.Invalid("title_too_long", $"A title has at most {MaxTitle} characters.");
        var before = s.Title;
        s.Title = title;
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.session_renamed", EntitySession, s.Id.ToString(), Clip(before), Clip(title), "Excel AI session renamed", traceId, s.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiSessionDto>.Ok((await DtosAsync(caller, new[] { s }, ct))[0]);
    }

    public async Task<AccessResult<ExcelAiSessionDto>> DeleteSessionAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        var found = await FindVisibleAsync(caller, id, tracking: true, ct);
        if (found.Error is not null) return Fail<ExcelAiSessionDto>(found.Error);
        var s = found.Session!;
        if (s.UserId != caller.UserId) return NotOwner<ExcelAiSessionDto>();
        s.Status = "DELETED";
        s.DeletedAt = DateTimeOffset.UtcNow;
        s.DeletedByEmail = caller.Email;
        // The session's files and snapshots go at the next retention sweep.
        foreach (var d in await _db.ExcelAiDatasets.Where(d => d.SessionId == s.Id && d.DeletedAt == null && d.ExpiresAt > s.DeletedAt).ToListAsync(ct))
            d.ExpiresAt = s.DeletedAt.Value;
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.session_deleted", EntitySession, s.Id.ToString(), "ACTIVE", "DELETED", $"Excel AI session \"{s.Title}\" deleted", traceId, s.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiSessionDto>.Ok((await DtosAsync(caller, new[] { s }, ct))[0]);
    }

    /// <summary>An active session the caller may open: theirs, or any of the factory's with excel_ai.view_all_sessions there.</summary>
    private async Task<(ExcelAiSession? Session, Problem? Error)> FindVisibleAsync(AccessContext caller, Guid id, bool tracking, CancellationToken ct)
    {
        var q = tracking ? _db.ExcelAiSessions : _db.ExcelAiSessions.AsNoTracking();
        var s = await q.FirstOrDefaultAsync(x => x.Id == id && x.Status == "ACTIVE", ct);
        var notFound = new Problem(AccessOutcome.NotFound, "session_not_found", "Session not found.");
        if (s is null || !caller.CanAccessFactory(s.FactoryId)) return (null, notFound);
        var perms = ExcelAiPolicy.Effective(caller, (await LoadSettingsAsync(s.FactoryId, ct)).DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return (null, notFound);
        if (s.UserId != caller.UserId && !perms.Contains(Permissions.ExcelAiViewAllSessions)) return (null, notFound);
        return (s, null);
    }

    private async Task<IReadOnlyList<ExcelAiSessionDto>> DtosAsync(AccessContext caller, IReadOnlyList<ExcelAiSession> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var counts = await _db.ExcelAiMessages.AsNoTracking().Where(m => ids.Contains(m.SessionId)).GroupBy(m => m.SessionId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return rows.Select(s => new ExcelAiSessionDto(s.Id, s.FactoryId, s.Title, s.Status, s.CreatedAt, s.LastActiveAt, s.UserEmail,
            s.UserId == caller.UserId, counts.GetValueOrDefault(s.Id))).ToList();
    }

    // ── Settings ────────────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiSettingsDto>> GetSettingsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var f = await ResolveFactoryAsync(caller, factoryId, ct);
        if (f.Error is not null) return Fail<ExcelAiSettingsDto>(f.Error);
        var row = await _db.ExcelAiSettings.AsNoTracking().FirstOrDefaultAsync(x => x.FactoryId == f.Factory!.Id, ct);
        var settings = row is null ? ExcelAiSettings.Default : FromRow(row);
        if (!ExcelAiPolicy.Effective(caller, settings.DisabledRoles).Contains(Permissions.ExcelAiManageSettings))
            return AccessResult<ExcelAiSettingsDto>.Forbidden("permission_denied", "Only Excel AI administrators can read the settings.");
        return AccessResult<ExcelAiSettingsDto>.Ok(ToDto(f.Factory!.Id, settings, row));
    }

    public async Task<AccessResult<ExcelAiSettingsDto>> UpdateSettingsAsync(AccessContext caller, ExcelAiSettingsWrite body, string? traceId, CancellationToken ct)
    {
        var f = await ResolveFactoryAsync(caller, body.FactoryId, ct);
        if (f.Error is not null) return Fail<ExcelAiSettingsDto>(f.Error);
        var factoryId = f.Factory!.Id;
        var row = await _db.ExcelAiSettings.FirstOrDefaultAsync(x => x.FactoryId == factoryId, ct);
        var current = row is null ? ExcelAiSettings.Default : FromRow(row);
        if (!ExcelAiPolicy.Effective(caller, current.DisabledRoles).Contains(Permissions.ExcelAiManageSettings))
            return AccessResult<ExcelAiSettingsDto>.Forbidden("permission_denied", "Only Excel AI administrators can change the settings.");
        if (row is not null && body.ExpectedVersion is null)
            return AccessResult<ExcelAiSettingsDto>.Invalid("version_required", "expectedVersion is required.");
        if (row is not null && body.ExpectedVersion != row.Version)
            return AccessResult<ExcelAiSettingsDto>.Conflict("version_conflict", "The settings changed since you loaded them. Reload and try again.");
        if (body.Reason is { Length: > 500 }) return AccessResult<ExcelAiSettingsDto>.Invalid("reason_too_long", "The reason has at most 500 characters.");

        var change = new ExcelAiSettingsChange(body.MaxFileMb, body.SupervisorMaxFileMb, body.MaxSheets, body.MaxRows, body.MaxColumns, body.MaxFilesPerSession,
            body.DailyUploadsPerUser, body.RetentionDays, body.MaxSteps, body.MaxToolCalls, body.DailyTokenBudget, body.DisabledRoles, body.ViewerEphemeralUpload);
        var (next, errors) = ExcelAiSettingsRules.Apply(current, change);
        if (next is null)
        {
            var first = errors.OrderBy(e => e.Key, StringComparer.Ordinal).First();
            return AccessResult<ExcelAiSettingsDto>.Invalid($"{first.Key}_{first.Value}", string.Join("; ", errors.Select(e => $"{e.Key}: {e.Value}")));
        }

        var diff = Describe(current, next);
        var now = DateTimeOffset.UtcNow;
        if (row is null)
        {
            row = new ExcelAiSettingsRecord { FactoryId = factoryId };
            _db.ExcelAiSettings.Add(row);
        }
        Write(row, next);
        row.UpdatedAt = now;
        row.UpdatedByEmail = caller.Email;
        var reason = Clean(body.Reason);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.settings_updated", EntitySettings, factoryId.ToString(), null, null,
            (diff.Length == 0 ? "no change" : diff) + (reason is null ? "" : $" | {reason}"), traceId, factoryId));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return AccessResult<ExcelAiSettingsDto>.Conflict("version_conflict", "The settings changed since you loaded them. Reload and try again."); }
        catch (DbUpdateException) when (body.ExpectedVersion is null) { return AccessResult<ExcelAiSettingsDto>.Conflict("version_conflict", "Someone saved the settings at the same time. Reload and try again."); }
        return AccessResult<ExcelAiSettingsDto>.Ok(ToDto(factoryId, next with { IsDefault = false }, row));
    }

    internal Task<ExcelAiSettings> LoadSettingsAsync(Guid factoryId, CancellationToken ct) => ExcelAiAccess.LoadSettingsAsync(_db, factoryId, ct);

    internal static ExcelAiSettings FromRow(ExcelAiSettingsRecord r) => ExcelAiAccess.FromRow(r);

    private static void Write(ExcelAiSettingsRecord r, ExcelAiSettings s)
    {
        var l = s.Limits;
        r.MaxFileMb = l.MaxFileMb; r.SupervisorMaxFileMb = l.SupervisorMaxFileMb; r.MaxSheets = l.MaxSheets; r.MaxRows = l.MaxRows;
        r.MaxColumns = l.MaxColumns; r.MaxFilesPerSession = l.MaxFilesPerSession; r.DailyUploadsPerUser = l.DailyUploadsPerUser;
        r.RetentionDays = l.RetentionDays; r.MaxSteps = l.MaxSteps; r.MaxToolCalls = l.MaxToolCalls; r.DailyTokenBudget = l.DailyTokenBudget;
        r.DisabledRolesJson = JsonSerializer.Serialize(s.DisabledRoles);
        r.ViewerEphemeralUpload = s.ViewerEphemeralUpload;
    }

    private static ExcelAiSettingsDto ToDto(Guid factoryId, ExcelAiSettings s, ExcelAiSettingsRecord? row) => new(
        factoryId, ExcelAiLimitsDto.From(s.Limits), ExcelAiLimitsDto.From(ExcelAiLimits.Caps), s.DisabledRoles, ExcelAiPolicy.SwitchableRoles(),
        s.ViewerEphemeralUpload, row is null, row?.UpdatedAt, row?.UpdatedByEmail, row?.Version);

    /// <summary>"field: before → after" for every changed setting (the audit reason).</summary>
    internal static string Describe(ExcelAiSettings a, ExcelAiSettings b)
    {
        var parts = new List<string>();
        void Cmp<T>(string name, T x, T y) { if (!EqualityComparer<T>.Default.Equals(x, y)) parts.Add($"{name}: {x} → {y}"); }
        var (l, m) = (a.Limits, b.Limits);
        Cmp("maxFileMb", l.MaxFileMb, m.MaxFileMb); Cmp("supervisorMaxFileMb", l.SupervisorMaxFileMb, m.SupervisorMaxFileMb);
        Cmp("maxSheets", l.MaxSheets, m.MaxSheets); Cmp("maxRows", l.MaxRows, m.MaxRows); Cmp("maxColumns", l.MaxColumns, m.MaxColumns);
        Cmp("maxFilesPerSession", l.MaxFilesPerSession, m.MaxFilesPerSession); Cmp("dailyUploadsPerUser", l.DailyUploadsPerUser, m.DailyUploadsPerUser);
        Cmp("retentionDays", l.RetentionDays, m.RetentionDays); Cmp("maxSteps", l.MaxSteps, m.MaxSteps); Cmp("maxToolCalls", l.MaxToolCalls, m.MaxToolCalls);
        Cmp("dailyTokenBudget", l.DailyTokenBudget, m.DailyTokenBudget);
        Cmp("disabledRoles", string.Join(",", a.DisabledRoles), string.Join(",", b.DisabledRoles));
        Cmp("viewerEphemeralUpload", a.ViewerEphemeralUpload, b.ViewerEphemeralUpload);
        return string.Join("; ", parts);
    }

    // ── Factory ─────────────────────────────────────────────────────────────

    private sealed record Problem(AccessOutcome Outcome, string Code, string Message);

    private async Task<(Factory? Factory, Problem? Error)> ResolveFactoryAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var (f, e) = await ExcelAiAccess.ResolveFactoryAsync(_db, caller, factoryId, ct);
        return (f, e is null ? null : new Problem(e.Outcome, e.Code, e.Message));
    }

    private static AccessResult<T> Fail<T>(Problem p) => new(p.Outcome, default, p.Code, p.Message);
    private static AccessResult<T> SwitchedOff<T>() =>
        AccessResult<T>.Forbidden("excel_ai_switched_off", "Excel AI is switched off for your role in this factory.");
    private static AccessResult<T> NotOwner<T>() =>
        AccessResult<T>.Forbidden("not_session_owner", "Only the person who started this session can change or delete it.");

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? Clip(string? s) => s is null ? null : s.Length <= 256 ? s : s[..256];
}
