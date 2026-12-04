using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>List projections shared by several medical services.</summary>
internal static class MedicalQueries
{
    public static async Task<List<MedReferralListItem>> ReferralItemsAsync(MedicalCore m, IQueryable<HospitalReferral> q, CancellationToken ct)
    {
        var rows = await q.Select(r => new
        {
            r.Id, r.Reference, r.FactoryId, r.WorkerId, Hospital = m.Db.Hospitals.Where(h => h.Id == r.HospitalId).Select(h => h.Name).FirstOrDefault(),
            r.Urgency, r.Status, r.CreatedAt, r.AppointmentAt, r.ReferredByEmail,
        }).ToListAsync(ct);
        var map = await m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        return rows.Select(r => new MedReferralListItem(r.Id, r.Reference, r.FactoryId, map[r.WorkerId], r.Hospital ?? "?", r.Urgency, r.Status, r.CreatedAt, r.AppointmentAt, r.ReferredByEmail)).ToList();
    }

    public static async Task<List<MedCheckupRecordDto>> CheckupRecordsAsync(MedicalCore m, IQueryable<HealthCheckupRecord> q, bool clinical, CancellationToken ct)
    {
        var rows = await q.Select(r => new { R = r, Title = m.Db.CheckupCampaigns.Where(c => c.Id == r.CampaignId).Select(c => c.Title).FirstOrDefault() }).ToListAsync(ct);
        var map = await m.WorkersAsync(rows.Select(r => r.R.WorkerId), ct);
        return rows.Select(x =>
        {
            var r = x.R;
            return clinical
                ? new MedCheckupRecordDto(r.Id, r.CampaignId, x.Title, map[r.WorkerId], r.ScheduledOn, r.Status, r.SystolicBp, r.DiastolicBp, r.PulseBpm, r.TemperatureC, r.HeightCm, r.WeightKg, r.Bmi,
                    r.VisionLeft, r.VisionRight, r.HemoglobinGdl, r.BloodSugarMmol, r.ExaminationFindings, r.MeasuredAt, r.MeasuredByEmail, r.Result, r.ReviewNote, r.ReviewedAt, r.ReviewedByEmail, r.FollowUpId, r.Version)
                : new MedCheckupRecordDto(r.Id, r.CampaignId, x.Title, map[r.WorkerId], r.ScheduledOn, r.Status, null, null, null, null, null, null, null,
                    null, null, null, null, null, r.MeasuredAt, r.MeasuredByEmail, null, null, r.ReviewedAt, null, null, r.Version);
        }).ToList();
    }

    /// <summary>Documents of the query the caller may read (per document type).</summary>
    public static async Task<List<MedDocumentListItem>> DocumentItemsAsync(MedicalCore m, AccessContext caller, IQueryable<MedicalDocument> q, CancellationToken ct)
    {
        var readable = MedicalRules.DocumentTypes.Where(t => MedicalRules.CanReadDocument(caller, t)).Select(t => t.Code).ToList();
        var rows = await q.Where(d => readable.Contains(d.Kind)).ToListAsync(ct);
        var map = await m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        return rows.Select(d => ToItem(d, d.WorkerId is { } w ? map.GetValueOrDefault(w) : null)).ToList();
    }

    public static MedDocumentListItem ToItem(MedicalDocument d, MedWorker? worker) =>
        new(d.Id, d.Reference, d.FactoryId, d.Kind, MedicalRules.DocumentTypeOf(d.Kind)?.Name ?? d.Kind, d.Title, worker, d.SourceType, d.SourceId, d.PeriodFrom, d.PeriodTo,
            d.Status, d.CurrentRevision, d.CreatedByEmail, d.CreatedAt, d.DecidedByEmail, d.DecidedAt);

    public static async Task<List<MedDispensationDto>> DispensationsAsync(MedicalCore m, IQueryable<MedicineDispensation> q, bool withWorker, CancellationToken ct)
    {
        var rows = await (from d in q
                          join med in m.Db.Medicines.AsNoTracking() on d.MedicineId equals med.Id
                          join b in m.Db.MedicineBatches.AsNoTracking() on d.BatchId equals b.Id
                          join p in m.Db.Prescriptions.AsNoTracking() on d.PrescriptionId equals p.Id
                          select new { D = d, med.GenericName, med.Strength, b.BatchNumber, b.ExpiryDate, p.Reference }).ToListAsync(ct);
        var map = withWorker ? await m.WorkersAsync(rows.Select(r => r.D.WorkerId), ct) : new Dictionary<Guid, MedWorker>();
        return rows.Select(r => new MedDispensationDto(r.D.Id, r.D.PrescriptionId, r.Reference, r.D.PrescriptionItemId, withWorker ? map.GetValueOrDefault(r.D.WorkerId) : null,
            r.D.MedicineId, r.GenericName + (r.Strength is null ? "" : " " + r.Strength), r.BatchNumber, r.ExpiryDate, r.D.Quantity, r.D.DispensedAt, r.D.DispensedByEmail, r.D.Note)).ToList();
    }

    public static async Task<List<MedComplaintListItem>> ComplaintItemsAsync(MedicalCore m, IQueryable<HealthcareComplaint> q, CancellationToken ct)
    {
        var rows = await q.ToListAsync(ct);
        var map = await m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
        return rows.Select(c => new MedComplaintListItem(c.Id, c.Reference, c.FactoryId, c.WorkerId is { } w ? map.GetValueOrDefault(w) : null, c.IsAnonymous, c.Kind, c.Subject,
            c.Priority, c.Status, c.EscalationLevel, c.AssignedToEmail, c.CreatedAt, c.UpdatedAt)).ToList();
    }

    public static MedAwarenessContentDto ToDto(HealthAwarenessContent c) =>
        new(c.Id, c.FactoryId, c.Category, c.TitleBn, c.TitleEn, c.BodyBn, c.BodyEn, c.IsPublished, c.CreatedByEmail, c.UpdatedAt, c.Version);

    public static async Task<List<MedAwarenessCampaignDto>> AwarenessCampaignItemsAsync(MedicalCore m, IQueryable<HealthAwarenessCampaign> q, CancellationToken ct)
    {
        var rows = await q.Select(c => new
        {
            C = c,
            ContentTitle = m.Db.AwarenessContent.Where(x => x.Id == c.ContentId).Select(x => x.TitleBn).FirstOrDefault(),
            Dept = m.Db.Departments.Where(d => d.Id == c.TargetDepartmentId).Select(d => d.Name).FirstOrDefault(),
            Participants = m.Db.AwarenessParticipation.Count(p => p.CampaignId == c.Id),
            Attended = m.Db.AwarenessParticipation.Count(p => p.CampaignId == c.Id && p.Attended),
            Rating = m.Db.AwarenessParticipation.Where(p => p.CampaignId == c.Id && p.Rating != null).Average(p => (decimal?)p.Rating),
        }).ToListAsync(ct);
        return rows.Select(r => new MedAwarenessCampaignDto(r.C.Id, r.C.FactoryId, r.C.ContentId, r.ContentTitle, r.C.Title, r.C.Category, r.C.SessionDate, r.C.Location,
            r.C.Facilitator, r.C.TargetDepartmentId, r.Dept, r.C.Status, r.C.Notes, r.Participants, r.Attended,
            r.Rating is { } x ? Math.Round(x, 1) : null, r.C.Version)).ToList();
    }
}
