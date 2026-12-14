using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi.Skills;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Actions;

/// <summary>
/// The analysis ruleset's versions (section 14: versioned and approved; the creator can't approve their own change).
/// An administrator of the factory (excel_ai.manage_settings) proposes a full set of parameters; another administrator
/// approves it, which makes it the factory's active rules (the previous version is retired) — or rejects it with a
/// reason. One proposal waits at a time. Every step is audited; skills read only the ACTIVE version.
/// </summary>
public sealed class ExcelAiRulesetService : IExcelAiRulesetService
{
    public const string EntityRuleset = "excel_ai_ruleset";
    private const string Pending = "PENDING_APPROVAL", Active = "ACTIVE", Retired = "RETIRED", Rejected = "REJECTED";
    public const int MaxNote = 500;

    private readonly BunonBrainDbContext _db;
    public ExcelAiRulesetService(BunonBrainDbContext db) { _db = db; }

    public async Task<AccessResult<ExcelAiRulesetListDto>> ListAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var open = await ExcelAiAccess.OpenAsync(_db, caller, factoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiRulesetListDto>();
        var fid = open.Factory!.Id;
        var rows = await _db.ExcelAiRulesets.AsNoTracking().Where(r => r.FactoryId == fid && r.Name == SkillRuleset.Name)
            .OrderByDescending(r => r.Version).Take(50).ToListAsync(ct);
        var active = await ExcelAiRulesets.ActiveAsync(_db, fid, ct);
        return AccessResult<ExcelAiRulesetListDto>.Ok(new ExcelAiRulesetListDto(fid, ExcelAiRulesetDto.From(active), rows.Select(r => Dto(r, caller)).ToList()));
    }

    public async Task<AccessResult<ExcelAiRulesetVersionDto>> ProposeAsync(AccessContext caller, ExcelAiRulesetWrite body, string? traceId, CancellationToken ct)
    {
        var open = await ExcelAiAccess.OpenAsync(_db, caller, body?.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiRulesetVersionDto>();
        if (!open.Permissions!.Contains(Permissions.ExcelAiManageSettings)) return AccessResult<ExcelAiRulesetVersionDto>.Forbidden("permission_denied", "Only administrators change the analysis rules.");
        if (body!.Params is not { ValueKind: JsonValueKind.Object } p) return AccessResult<ExcelAiRulesetVersionDto>.Invalid("params_required", "Give the rules as an object of parameters.");
        var json = p.GetRawText();
        var (_, error) = SkillRuleset.FromJson(json, Guid.Empty, 0);
        if (error is not null) return AccessResult<ExcelAiRulesetVersionDto>.Invalid("invalid_ruleset", error);
        var note = string.IsNullOrWhiteSpace(body.ChangeNote) ? null : body.ChangeNote.Trim();
        if (note is null) return AccessResult<ExcelAiRulesetVersionDto>.Invalid("change_note_required", "Say why the rules change.");
        if (note.Length > MaxNote) return AccessResult<ExcelAiRulesetVersionDto>.Invalid("change_note_too_long", $"The reason has at most {MaxNote} characters.");

        var fid = open.Factory!.Id;
        if (await _db.ExcelAiRulesets.AnyAsync(r => r.FactoryId == fid && r.Name == SkillRuleset.Name && r.Status == Pending, ct))
            return AccessResult<ExcelAiRulesetVersionDto>.Conflict("ruleset_pending", "A change of the rules is already waiting for approval. Approve or reject it first.");
        var version = (await _db.ExcelAiRulesets.Where(r => r.FactoryId == fid && r.Name == SkillRuleset.Name).MaxAsync(r => (int?)r.Version, ct) ?? 0) + 1;
        var row = new ExcelAiRuleset
        {
            FactoryId = fid, Name = SkillRuleset.Name, Version = version, ParamsJson = JsonNode.Parse(json)!.ToJsonString(), Status = Pending, ChangeNote = note,
            CreatedByUserId = caller.UserId, CreatedByEmail = caller.Email, CreatedAt = DateTimeOffset.UtcNow,
        };
        _db.ExcelAiRulesets.Add(row);
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "excel_ai.ruleset_proposed", EntityRuleset, row.Id.ToString(), null, Pending, $"v{version}: {note} {row.ParamsJson}", traceId, fid));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return AccessResult<ExcelAiRulesetVersionDto>.Conflict("ruleset_pending", "Someone proposed a change at the same time. Reload."); }
        return AccessResult<ExcelAiRulesetVersionDto>.Created(Dto(row, caller));
    }

    public async Task<AccessResult<ExcelAiRulesetVersionDto>> DecideAsync(AccessContext caller, Guid id, bool approve, string? note, string? traceId, CancellationToken ct)
    {
        var row = await _db.ExcelAiRulesets.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row is null || !caller.CanAccessFactory(row.FactoryId)) return AccessResult<ExcelAiRulesetVersionDto>.NotFound("ruleset_not_found", "Ruleset version not found.");
        var open = await ExcelAiAccess.OpenAsync(_db, caller, row.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiRulesetVersionDto>();
        if (!open.Permissions!.Contains(Permissions.ExcelAiManageSettings)) return AccessResult<ExcelAiRulesetVersionDto>.Forbidden("permission_denied", "Only administrators decide the analysis rules.");
        if (row.Status != Pending) return AccessResult<ExcelAiRulesetVersionDto>.Conflict("already_decided", "This version has already been decided.");
        var reason = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (!approve && reason is null) return AccessResult<ExcelAiRulesetVersionDto>.Invalid("reason_required", "Give the reason for rejecting it.");
        if (reason is { Length: > MaxNote }) return AccessResult<ExcelAiRulesetVersionDto>.Invalid("reason_too_long", $"The reason has at most {MaxNote} characters.");
        // Separation of duties: the person who proposed the change can't approve it (they may withdraw it by rejecting).
        if (approve && row.CreatedByUserId == caller.UserId)
            return AccessResult<ExcelAiRulesetVersionDto>.Forbidden("creator_cannot_approve", "You proposed this change; another administrator must approve it.");

        var now = DateTimeOffset.UtcNow;
        var strategy = _db.Database.CreateExecutionStrategy();
        var changed = await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            if (approve)
            {
                // One active version per factory (unique index): retire the old one first.
                await _db.ExcelAiRulesets.Where(r => r.FactoryId == row.FactoryId && r.Name == row.Name && r.Status == Active)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, Retired), ct);
            }
            // The approver fields name an approval only (the table requires them to differ from the creator); a rejection,
            // which may be the proposer withdrawing it, is recorded in the audit log.
            var n = approve
                ? await _db.ExcelAiRulesets.Where(r => r.Id == id && r.Status == Pending).ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.Status, Active)
                    .SetProperty(r => r.ApprovedByUserId, (Guid?)caller.UserId).SetProperty(r => r.ApprovedByEmail, caller.Email)
                    .SetProperty(r => r.ApprovedAt, (DateTimeOffset?)now), ct)
                : await _db.ExcelAiRulesets.Where(r => r.Id == id && r.Status == Pending).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, Rejected), ct);
            if (n == 0) { await tx.RollbackAsync(ct); return false; }
            _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, approve ? "excel_ai.ruleset_approved" : "excel_ai.ruleset_rejected", EntityRuleset, id.ToString(), Pending,
                approve ? Active : Rejected, $"v{row.Version}{(reason is null ? "" : $": {reason}")}", traceId, row.FactoryId));
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
        if (!changed) return AccessResult<ExcelAiRulesetVersionDto>.Conflict("already_decided", "This version has already been decided.");
        var updated = await _db.ExcelAiRulesets.AsNoTracking().FirstAsync(r => r.Id == id, ct);
        return AccessResult<ExcelAiRulesetVersionDto>.Ok(Dto(updated, caller));
    }

    private static ExcelAiRulesetVersionDto Dto(ExcelAiRuleset r, AccessContext caller)
    {
        using var doc = JsonDocument.Parse(r.ParamsJson);
        return new ExcelAiRulesetVersionDto(r.Id, r.Version, r.Status, doc.RootElement.Clone(), r.ChangeNote, r.CreatedByEmail, r.CreatedAt,
            r.ApprovedByEmail, r.ApprovedAt, r.CreatedByUserId == caller.UserId);
    }
}
