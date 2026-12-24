using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Medical.MedicalCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// Health checkup campaigns: plan → add workers → nurses measure → a doctor
/// reviews each record (normal / needs follow-up / refer). A non-normal result
/// creates a follow-up so nobody is lost. Measurements are visible only to
/// callers with medical.records.view; the campaign counts are not clinical.
/// </summary>
public sealed class MedicalCheckupService : IMedicalCheckupService
{
    private readonly MedicalCore _m;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalCheckupService(MedicalCore core) { _m = core; }

    private const int MaxWorkersPerCampaign = 5000;

    private IQueryable<MedCampaignDto> Dtos(IQueryable<HealthCheckupCampaign> q) => q.Select(c => new MedCampaignDto(
        c.Id, c.FactoryId, c.Title, c.Kind, c.Description, c.StartDate, c.EndDate, c.Status,
        Db.CheckupRecords.Count(r => r.CampaignId == c.Id),
        Db.CheckupRecords.Count(r => r.CampaignId == c.Id && (r.Status == "MEASURED" || r.Status == "REVIEWED")),
        Db.CheckupRecords.Count(r => r.CampaignId == c.Id && r.Status == "REVIEWED"),
        Db.CheckupRecords.Count(r => r.CampaignId == c.Id && r.Status == "ABSENT"),
        Db.CheckupRecords.Count(r => r.CampaignId == c.Id && (r.Result == "NEEDS_FOLLOW_UP" || r.Result == "REFER")),
        c.CreatedByEmail, c.CreatedAt, c.Version));

    public async Task<AccessResult<IReadOnlyList<MedCampaignDto>>> CampaignsAsync(AccessContext caller, Guid? factoryId, string? status, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedCampaignDto>>();
        var q = InScope(Db.CheckupCampaigns.AsNoTracking(), caller, factoryId);
        if (MedicalRules.Norm(status) is { } st) q = q.Where(c => c.Status == st);
        if (from is { } f) q = q.Where(c => c.EndDate >= f);
        if (to is { } t) q = q.Where(c => c.StartDate <= t);
        var list = await Dtos(q.OrderByDescending(c => c.StartDate).ThenBy(c => c.Title).Take(200)).ToListAsync(ct);
        return AccessResult<IReadOnlyList<MedCampaignDto>>.Ok(list);
    }

    private async Task<MedCampaignDetail> DetailAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var dto = await Dtos(Db.CheckupCampaigns.AsNoTracking().Where(c => c.Id == id)).FirstAsync(ct);
        var clinical = caller.Has(Permissions.MedicalRecordsView);
        var records = await MedicalQueries.CheckupRecordsAsync(_m, Db.CheckupRecords.AsNoTracking().Where(r => r.CampaignId == id), clinical, ct);
        return new MedCampaignDetail(dto, records.OrderBy(r => r.Status == "SCHEDULED" ? 0 : r.Status == "MEASURED" ? 1 : 2).ThenBy(r => r.Worker.WorkerCode).ToList(), clinical);
    }

    private async Task<HealthCheckupCampaign?> CampaignInScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var c = await Db.CheckupCampaigns.FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is not null && caller.CanAccessFactory(c.FactoryId) ? c : null;
    }

    public async Task<AccessResult<MedCampaignDetail>> CampaignAsync(AccessContext caller, Guid id, CancellationToken ct) =>
        await CampaignInScopeAsync(caller, id, ct) is { } c ? AccessResult<MedCampaignDetail>.Ok(await DetailAsync(caller, c.Id, ct)) : NotFound<MedCampaignDetail>("checkup campaign");

    public async Task<AccessResult<MedCampaignDetail>> SaveCampaignAsync(AccessContext caller, Guid? id, MedCampaignWrite b, string? traceId, CancellationToken ct)
    {
        HealthCheckupCampaign c;
        if (id is { } cid)
        {
            if (await CampaignInScopeAsync(caller, cid, ct) is not { } found) return NotFound<MedCampaignDetail>("checkup campaign");
            if (found.Status is "COMPLETED" or "CANCELLED") return AccessResult<MedCampaignDetail>.Conflict("closed", $"The campaign is {found.Status.ToLowerInvariant()}.");
            if (b.ExpectedVersion is { } v && v != found.Version) return Stale<MedCampaignDetail>();
            c = found;
        }
        else
        {
            if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is not { } f) return NoFactory<MedCampaignDetail>();
            c = new HealthCheckupCampaign { FactoryId = f, CreatedByEmail = caller.Email };
        }
        if (Clean(b.Title) is { } title) c.Title = Clip(title, 160)!;
        else if (id is null) return AccessResult<MedCampaignDetail>.Invalid("title_required", "Give the campaign a title (e.g. Annual health check 2026).");
        var kind = MedicalRules.Norm(b.Kind) ?? (id is null ? "GENERAL" : c.Kind);
        if (!MedicalRules.Is(kind, MedicalRules.CampaignKinds)) return AccessResult<MedCampaignDetail>.Invalid("invalid_kind", "Choose the campaign type from the list.");
        c.Kind = kind;
        if (b.Description is not null) c.Description = Clip(Clean(b.Description), 2000);
        var start = b.StartDate ?? (id is null ? null : c.StartDate);
        var end = b.EndDate ?? (id is null ? null : c.EndDate);
        if (start is not { } s || end is not { } e) return AccessResult<MedCampaignDetail>.Invalid("dates_required", "Give the start and end dates.");
        if (e < s) return AccessResult<MedCampaignDetail>.Invalid("invalid_dates", "The end date can't be before the start date.");
        if (e.DayNumber - s.DayNumber > 366) return AccessResult<MedCampaignDetail>.Invalid("invalid_dates", "A campaign runs at most a year.");
        c.StartDate = s; c.EndDate = e; c.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null) Db.CheckupCampaigns.Add(c);
        _m.Audit(caller, c.FactoryId, id is null ? "campaign.created" : "campaign.updated", "checkup_campaign", c.Id, null, null, c.Status, c.Title, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedCampaignDetail>(); }
        var d = await DetailAsync(caller, c.Id, ct);
        return id is null ? AccessResult<MedCampaignDetail>.Created(d) : AccessResult<MedCampaignDetail>.Ok(d);
    }

    public async Task<AccessResult<MedCampaignDetail>> SetCampaignStatusAsync(AccessContext caller, Guid id, string? status, string? traceId, CancellationToken ct)
    {
        if (await CampaignInScopeAsync(caller, id, ct) is not { } c) return NotFound<MedCampaignDetail>("checkup campaign");
        var to = MedicalRules.Norm(status);
        if (to is null || !MedicalRules.CanMoveCampaign(c.Status, to))
            return AccessResult<MedCampaignDetail>.Conflict("invalid_transition", $"A {c.Status.ToLowerInvariant().Replace('_', ' ')} campaign can't become {to?.ToLowerInvariant().Replace('_', ' ') ?? "that"}.");
        if (to == "IN_PROGRESS" && !await Db.CheckupRecords.AnyAsync(r => r.CampaignId == id, ct))
            return AccessResult<MedCampaignDetail>.Conflict("no_workers", "Add the workers to check before starting the campaign.");
        if (to == "COMPLETED")
        {
            var pending = await Db.CheckupRecords.CountAsync(r => r.CampaignId == id && r.Status == "MEASURED", ct);
            if (pending > 0) return AccessResult<MedCampaignDetail>.Conflict("reviews_pending", $"{pending} measured record(s) still wait for the doctor's review.");
            // Still-scheduled workers are marked absent so the record is complete.
            var waiting = await Db.CheckupRecords.Where(r => r.CampaignId == id && r.Status == "SCHEDULED").ToListAsync(ct);
            foreach (var r in waiting) r.Status = "ABSENT";
            c.CompletedAt = DateTimeOffset.UtcNow;
        }
        var from = c.Status;
        c.Status = to; c.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, c.FactoryId, "campaign.status", "checkup_campaign", c.Id, null, from, to, c.Title, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedCampaignDetail>.Ok(await DetailAsync(caller, c.Id, ct));
    }

    public async Task<AccessResult<MedCampaignDetail>> AddWorkersAsync(AccessContext caller, Guid id, MedCampaignWorkers b, string? traceId, CancellationToken ct)
    {
        if (await CampaignInScopeAsync(caller, id, ct) is not { } c) return NotFound<MedCampaignDetail>("checkup campaign");
        if (c.Status is not ("PLANNED" or "IN_PROGRESS")) return AccessResult<MedCampaignDetail>.Conflict("closed", $"The campaign is {c.Status.ToLowerInvariant()}.");
        var on = b.ScheduledOn ?? (c.StartDate < Today ? Today : c.StartDate);
        if (on < c.StartDate || on > c.EndDate) return AccessResult<MedCampaignDetail>.Invalid("outside_campaign", $"Schedule within the campaign ({c.StartDate:dd MMM} – {c.EndDate:dd MMM yyyy}).");
        var depts = b.DepartmentIds?.Distinct().ToList() ?? new List<Guid>();
        var ids = b.WorkerIds?.Distinct().ToList() ?? new List<Guid>();
        var line = Clean(b.LineId);
        if (depts.Count == 0 && ids.Count == 0 && line is null) return AccessResult<MedCampaignDetail>.Invalid("selection_required", "Choose departments, a line or individual workers.");
        var q = Db.Workers.AsNoTracking().Where(w => w.FactoryId == c.FactoryId && w.Status == "Active");
        var chosen = await q.Where(w => ids.Contains(w.Id) || (w.DepartmentId != null && depts.Contains(w.DepartmentId.Value)) || (line != null && w.LineId == line))
            .Select(w => w.Id).ToListAsync(ct);
        if (ids.Except(chosen).Any()) return AccessResult<MedCampaignDetail>.Invalid("worker_not_found", "Some chosen workers are not active workers of this factory.");
        var existing = await Db.CheckupRecords.Where(r => r.CampaignId == id).Select(r => r.WorkerId).ToListAsync(ct);
        var add = chosen.Except(existing).ToList();
        if (add.Count == 0) return AccessResult<MedCampaignDetail>.Conflict("nothing_to_add", "Everyone you chose is already in the campaign (or no active workers matched).");
        if (existing.Count + add.Count > MaxWorkersPerCampaign) return AccessResult<MedCampaignDetail>.Invalid("too_many", $"A campaign holds at most {MaxWorkersPerCampaign} workers.");
        foreach (var w in add) Db.CheckupRecords.Add(new HealthCheckupRecord { CampaignId = id, FactoryId = c.FactoryId, WorkerId = w, ScheduledOn = on });
        c.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, c.FactoryId, "campaign.workers_added", "checkup_campaign", c.Id, null, null, null, $"{add.Count} worker(s) for {on:yyyy-MM-dd}", traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsUnique(ex)) { return AccessResult<MedCampaignDetail>.Conflict("already_added", "Someone added some of these workers at the same time. Reload."); }
        return AccessResult<MedCampaignDetail>.Ok(await DetailAsync(caller, c.Id, ct));
    }

    private async Task<(HealthCheckupRecord? Record, HealthCheckupCampaign? Campaign)> RecordInScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var r = await Db.CheckupRecords.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null || !caller.CanAccessFactory(r.FactoryId)) return (null, null);
        return (r, await Db.CheckupCampaigns.FirstAsync(c => c.Id == r.CampaignId, ct));
    }

    private async Task<MedCheckupRecordDto> RecordDtoAsync(AccessContext caller, Guid id, CancellationToken ct) =>
        (await MedicalQueries.CheckupRecordsAsync(_m, Db.CheckupRecords.AsNoTracking().Where(r => r.Id == id), caller.Has(Permissions.MedicalRecordsView), ct))[0];

    public async Task<AccessResult<MedCheckupRecordDto>> MeasureAsync(AccessContext caller, Guid recordId, MedCheckupMeasure b, string? traceId, CancellationToken ct)
    {
        var (r, c) = await RecordInScopeAsync(caller, recordId, ct);
        if (r is null || c is null) return NotFound<MedCheckupRecordDto>("checkup record");
        if (c.Status != "IN_PROGRESS") return AccessResult<MedCheckupRecordDto>.Conflict("campaign_not_running", "Start the campaign before recording measurements.");
        if (r.Status == "REVIEWED") return AccessResult<MedCheckupRecordDto>.Conflict("reviewed", "The doctor has reviewed this record; it can't be changed.");
        if (b.ExpectedVersion is { } v && v != r.Version) return Stale<MedCheckupRecordDto>();
        if (MedicalRules.CheckVitals(b.TemperatureC, b.PulseBpm, b.SystolicBp, b.DiastolicBp, null, null, null, b.WeightKg, b.HeightCm) is { } problem)
            return AccessResult<MedCheckupRecordDto>.Invalid("invalid_vitals", problem);
        if (b.HemoglobinGdl is { } hb && (hb < 2 || hb > 25)) return AccessResult<MedCheckupRecordDto>.Invalid("invalid_vitals", "Haemoglobin must be between 2 and 25 g/dL.");
        if (b.BloodSugarMmol is { } sugar && (sugar < 1 || sugar > 40)) return AccessResult<MedCheckupRecordDto>.Invalid("invalid_vitals", "Blood sugar must be between 1 and 40 mmol/L.");
        var any = b.SystolicBp is not null || b.DiastolicBp is not null || b.PulseBpm is not null || b.TemperatureC is not null || b.HeightCm is not null
            || b.WeightKg is not null || b.HemoglobinGdl is not null || b.BloodSugarMmol is not null
            || Clean(b.VisionLeft) is not null || Clean(b.VisionRight) is not null || Clean(b.ExaminationFindings) is not null;
        if (!any) return AccessResult<MedCheckupRecordDto>.Invalid("nothing_measured", "Enter at least one measurement.");
        r.SystolicBp = b.SystolicBp; r.DiastolicBp = b.DiastolicBp; r.PulseBpm = b.PulseBpm; r.TemperatureC = b.TemperatureC;
        r.HeightCm = b.HeightCm; r.WeightKg = b.WeightKg; r.Bmi = MedicalRules.Bmi(b.HeightCm, b.WeightKg);
        r.VisionLeft = Clip(Clean(b.VisionLeft), 16); r.VisionRight = Clip(Clean(b.VisionRight), 16);
        r.HemoglobinGdl = b.HemoglobinGdl; r.BloodSugarMmol = b.BloodSugarMmol; r.ExaminationFindings = Clip(Clean(b.ExaminationFindings), 2000);
        var from = r.Status;
        r.Status = "MEASURED"; r.MeasuredAt = DateTimeOffset.UtcNow; r.MeasuredByEmail = caller.Email;
        _m.Audit(caller, r.FactoryId, "checkup.measured", "checkup_record", r.Id, r.WorkerId, from, r.Status, c.Title, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedCheckupRecordDto>(); }
        return AccessResult<MedCheckupRecordDto>.Ok(await RecordDtoAsync(caller, r.Id, ct));
    }

    public async Task<AccessResult<MedCheckupRecordDto>> AbsentAsync(AccessContext caller, Guid recordId, string? traceId, CancellationToken ct)
    {
        var (r, c) = await RecordInScopeAsync(caller, recordId, ct);
        if (r is null || c is null) return NotFound<MedCheckupRecordDto>("checkup record");
        if (c.Status != "IN_PROGRESS") return AccessResult<MedCheckupRecordDto>.Conflict("campaign_not_running", "The campaign isn't running.");
        if (r.Status != "SCHEDULED") return AccessResult<MedCheckupRecordDto>.Conflict("already_measured", "Only a worker not yet checked can be marked absent.");
        r.Status = "ABSENT";
        _m.Audit(caller, r.FactoryId, "checkup.absent", "checkup_record", r.Id, r.WorkerId, "SCHEDULED", "ABSENT", c.Title, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedCheckupRecordDto>.Ok(await RecordDtoAsync(caller, r.Id, ct));
    }

    public async Task<AccessResult<MedCheckupRecordDto>> ReviewAsync(AccessContext caller, Guid recordId, MedCheckupReview b, string? traceId, CancellationToken ct)
    {
        var (r, c) = await RecordInScopeAsync(caller, recordId, ct);
        if (r is null || c is null) return NotFound<MedCheckupRecordDto>("checkup record");
        if (!caller.Has(Permissions.MedicalClinicalDecide)) return Denied<MedCheckupRecordDto>("Only a doctor or medical officer reviews checkup results.");
        if (r.Status != "MEASURED") return AccessResult<MedCheckupRecordDto>.Conflict("not_measured", r.Status == "REVIEWED" ? "Already reviewed." : "Record the measurements first.");
        if (b.ExpectedVersion is { } v && v != r.Version) return Stale<MedCheckupRecordDto>();
        var result = MedicalRules.Norm(b.Result);
        if (!MedicalRules.Is(result, MedicalRules.CheckupResults)) return AccessResult<MedCheckupRecordDto>.Invalid("invalid_result", "The result is normal, needs follow-up or refer.");
        if (result != "NORMAL" && b.FollowUpDate is null) return AccessResult<MedCheckupRecordDto>.Invalid("follow_up_required", "Set the follow-up date so the worker is seen again.");
        if (b.FollowUpDate is { } fd && fd < Today) return AccessResult<MedCheckupRecordDto>.Invalid("in_past", "The follow-up date can't be in the past.");
        r.Result = result; r.ReviewNote = Clip(Clean(b.ReviewNote), 2000); r.ReviewedAt = DateTimeOffset.UtcNow; r.ReviewedByEmail = caller.Email; r.Status = "REVIEWED";
        if (result != "NORMAL" && b.FollowUpDate is { } due)
        {
            var fu = new MedicalFollowUp
            {
                FactoryId = r.FactoryId, WorkerId = r.WorkerId, SourceType = "CHECKUP", SourceId = r.Id, DueDate = due,
                Reason = Clip(result == "REFER" ? $"Arrange a referral after {c.Title}" : $"Follow-up after {c.Title}", 500)!, CreatedByEmail = caller.Email,
            };
            Db.MedicalFollowUps.Add(fu);
            r.FollowUpId = fu.Id;
            _m.Audit(caller, r.FactoryId, "follow_up.created", "follow_up", fu.Id, r.WorkerId, null, fu.Status, $"after checkup", traceId);
        }
        _m.Audit(caller, r.FactoryId, "checkup.reviewed", "checkup_record", r.Id, r.WorkerId, "MEASURED", "REVIEWED", c.Title, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedCheckupRecordDto>(); }
        return AccessResult<MedCheckupRecordDto>.Ok(await RecordDtoAsync(caller, r.Id, ct));
    }
}
