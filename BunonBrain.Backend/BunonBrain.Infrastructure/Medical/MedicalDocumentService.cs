using BunonBrain.Application.History;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static BunonBrain.Infrastructure.Medical.MedicalCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// Private store for medical document files, apart from the factory document
/// store (whose readers include non-medical staff). Root from
/// MEDICAL_STORAGE_PATH, default App_Data/medical-documents.
/// </summary>
public sealed class MedicalFileStore
{
    public static readonly string[] Extensions = { "pdf", "jpg", "png", "webp" };
    public const long MaxUploadBytes = 15L * 1024 * 1024;
    private readonly SafeFileStore _files;

    public MedicalFileStore(string root, ILogger<MedicalFileStore> log) { _files = new SafeFileStore(root, Extensions, log, "medical document"); }

    public static string RootFromEnvironment(Func<string, string?> env, string contentRoot) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(env("MEDICAL_STORAGE_PATH")) ? Path.Combine(contentRoot, "App_Data", "medical-documents") : env("MEDICAL_STORAGE_PATH")!.Trim());

    public Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct) => _files.SaveAsync(content, extension, ct);
    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct) => _files.OpenReadAsync(key, ct);
    public Task DeleteAsync(string key, CancellationToken ct) => _files.DeleteAsync(key, ct);
}

/// <summary>
/// Medical documents: the registers and forms the medical centre keeps, built
/// from the records (PDF, Bangla-capable) or uploaded. Every (re)generation is a
/// new append-only revision; a document is submitted, then approved or rejected
/// by someone with medical.documents.approve who did not create it. Approved
/// documents are frozen. Each document type has its own create/read permissions.
/// </summary>
public sealed class MedicalDocumentService : IMedicalDocumentService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly MedicalCore _m;
    private readonly MedicalFileStore _files;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalDocumentService(MedicalCore core, MedicalFileStore files) { _m = core; _files = files; }

    public IReadOnlyList<MedDocumentTypeDto> Types(AccessContext caller) =>
        MedicalRules.DocumentTypes.Where(t => MedicalRules.CanReadDocument(caller, t) || MedicalRules.CanCreateDocument(caller, t))
            .Select(t => new MedDocumentTypeDto(t.Code, t.Name, t.Description, t.Source, t.Period, MedicalRules.CanCreateDocument(caller, t))).ToList();

    public async Task<AccessResult<MedPage<MedDocumentListItem>>> DocumentsAsync(AccessContext caller, MedDocumentQuery q, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, q.FactoryId)) return NoFactory<MedPage<MedDocumentListItem>>();
        var (p, size) = Paging(q.Page, q.PageSize);
        var readable = MedicalRules.DocumentTypes.Where(t => MedicalRules.CanReadDocument(caller, t)).Select(t => t.Code).ToList();
        var query = InScope(Db.MedicalDocuments.AsNoTracking(), caller, q.FactoryId).Where(d => readable.Contains(d.Kind));
        if (MedicalRules.Norm(q.Kind) is { } k) query = query.Where(d => d.Kind == k);
        if (MedicalRules.Norm(q.Status) is { } s) query = query.Where(d => d.Status == s);
        if (q.WorkerId is { } w) query = query.Where(d => d.WorkerId == w);
        if (MedicalRules.Norm(q.SourceType) is { } st) query = query.Where(d => d.SourceType == st);
        if (q.SourceId is { } sid) query = query.Where(d => d.SourceId == sid);
        var days = HistoryWindow.Of(q.From, q.To);
        if (days.From is { } since) query = query.Where(d => d.CreatedAt >= since);
        if (days.Before is { } before) query = query.Where(d => d.CreatedAt < before);
        var total = await query.CountAsync(ct);
        var items = await MedicalQueries.DocumentItemsAsync(_m, caller, query.OrderByDescending(d => d.CreatedAt).Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedDocumentListItem>>.Ok(new MedPage<MedDocumentListItem>(items.OrderByDescending(d => d.CreatedAt).ToList(), p, size, total));
    }

    private async Task<MedicalDocument?> InScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var d = await Db.MedicalDocuments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null || !caller.CanAccessFactory(d.FactoryId)) return null;
        return MedicalRules.DocumentTypeOf(d.Kind) is { } t && MedicalRules.CanReadDocument(caller, t) ? d : null;
    }

    private async Task<MedDocumentDetail> DetailAsync(AccessContext caller, MedicalDocument d, CancellationToken ct)
    {
        var worker = d.WorkerId is { } w ? await _m.WorkerDtoAsync(w, ct) : null;
        var revisions = await Db.MedicalDocumentRevisions.AsNoTracking().Where(r => r.DocumentId == d.Id).OrderByDescending(r => r.Number)
            .Select(r => new MedDocumentRevisionDto(r.Id, r.Number, r.FileName, r.ContentType, r.SizeBytes, r.Sha256, r.Note, r.CreatedAt, r.CreatedByEmail)).ToListAsync(ct);
        var key = d.Id.ToString();
        var history = await Db.MedicalAuditLog.AsNoTracking().Where(a => a.EntityType == "document" && a.EntityId == key && a.Action != "document.viewed" && a.Action != "document.downloaded")
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id)
            .Select(a => new MedDocumentHistoryDto(a.OccurredAt, a.Action, a.ActorEmail, a.FromState, a.ToState, a.Detail)).ToListAsync(ct);
        var type = MedicalRules.DocumentTypeOf(d.Kind)!;
        var create = MedicalRules.CanCreateDocument(caller, type);
        var can = new MedDocumentCapabilities(
            create && d.Kind != "ATTACHMENT" && d.Status is "DRAFT" or "REJECTED",
            create && d.Status is "DRAFT" or "REJECTED",
            caller.Has(Permissions.MedicalDocumentsApprove) && d.Status == "SUBMITTED" && d.CreatedByUserId != caller.UserId);
        return new MedDocumentDetail(MedicalQueries.ToItem(d, worker), d.DecisionNote, revisions, history, d.Version, can);
    }

    public async Task<AccessResult<MedDocumentDetail>> DocumentAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } d) return NotFound<MedDocumentDetail>("document");
        var detail = await DetailAsync(caller, d, ct);
        if (d.WorkerId is not null) await _m.AuditReadAsync(caller, d.FactoryId, "document.viewed", "document", d.Id, d.WorkerId, d.Reference, traceId, ct);
        return AccessResult<MedDocumentDetail>.Ok(detail);
    }

    // ── Generation ─────────────────────────────────────────────────────────

    private sealed record Built(RenderModel Model, string Title, Guid? WorkerId, object Snapshot);

    private static string D(DateOnly d) => d.ToString("dd MMM yyyy", Inv);
    private static string T(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, Zone).ToString("dd MMM yyyy HH:mm", Inv);
    private static string T(DateTimeOffset? t) => t is { } x ? T(x) : "—";
    private static string N(decimal? v) => v?.ToString("0.##", Inv) ?? "—";
    private static string N(int? v) => v?.ToString(Inv) ?? "—";
    private static string S(string? v) => string.IsNullOrWhiteSpace(v) ? "—" : v;
    private static string H(string v) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(v.Replace('_', ' ').ToLowerInvariant());
    private static string W(MedWorker w) => $"{w.FullName} ({w.WorkerCode})";

    private async Task<string> FactoryNameAsync(Guid id, CancellationToken ct) =>
        await Db.Factories.AsNoTracking().Where(f => f.Id == id).Select(f => f.Name).FirstOrDefaultAsync(ct) ?? "Factory";

    private static RenderModel Model(string title, string factory, IReadOnlyList<(string, string)> facts, IReadOnlyList<(string, string)> fields,
        IReadOnlyList<RenderTable> tables, string author, params string[] notes) =>
        new(title, $"{factory} · Medical centre", facts, fields, tables,
            notes.Append("Confidential medical record. Share only with authorised medical staff and the worker.").ToList(),
            $"Generated {T(DateTimeOffset.UtcNow)} (Dhaka) by {author}");

    private async Task<(Built? Built, string? Error)> BuildAsync(AccessContext caller, MedicalRules.DocumentType type, Guid factoryId, Guid? sourceId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var factory = await FactoryNameAsync(factoryId, ct);
        switch (type.Code)
        {
            case "CONSULTATION_SUMMARY":
            {
                var v = await Db.MedicalVisits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sourceId && x.FactoryId == factoryId, ct);
                if (v is null) return (null, "Choose a visit of this factory.");
                if (v.Status != "COMPLETED") return (null, "A consultation summary is made once the visit is completed.");
                var w = await _m.WorkerDtoAsync(v.WorkerId, ct);
                var a = await Db.ClinicalAssessments.AsNoTracking().Where(x => x.VisitId == v.Id).OrderBy(x => x.RecordedAt).ToListAsync(ct);
                var rx = await Db.Prescriptions.AsNoTracking().Include(x => x.Items).Where(x => x.VisitId == v.Id && x.Status != "DRAFT" && x.Status != "CANCELLED").ToListAsync(ct);
                var fu = v.FollowUpId is null ? null : await Db.MedicalFollowUps.AsNoTracking().FirstOrDefaultAsync(x => x.Id == v.FollowUpId, ct);
                var follow = await Db.MedicalFollowUps.AsNoTracking().Where(x => x.SourceType == "VISIT" && x.SourceId == v.Id).OrderBy(x => x.DueDate).FirstOrDefaultAsync(ct) ?? fu;
                var tables = new List<RenderTable>
                {
                    new("Assessments", new[] { "Time", "Temp °C", "Pulse", "BP", "SpO₂", "Pain", "Triage", "By" },
                        a.Select(x => (IReadOnlyList<string>)new[] { T(x.RecordedAt), N(x.TemperatureC), N(x.PulseBpm), x.SystolicBp is null ? "—" : $"{x.SystolicBp}/{x.DiastolicBp}", N(x.SpO2), N(x.PainScore), H(x.Triage), x.RecordedByEmail }).ToList()),
                    new("Prescribed medicines", new[] { "Prescription", "Medicine", "Dose", "Frequency", "Days", "Qty" },
                        rx.SelectMany(p => p.Items.OrderBy(i => i.Position).Select(i => (IReadOnlyList<string>)new[] { p.Reference, i.MedicineName, i.Dose, i.Frequency, i.DurationDays.ToString(Inv), N(i.Quantity) })).ToList()),
                };
                var model = Model("Consultation summary", factory,
                    new[] { ("Visit", v.Reference), ("Worker", W(w)), ("Department", S(w.Department)), ("Arrived", T(v.ArrivedAt)), ("Type", H(v.VisitType)), ("Clinician", S(v.ClinicianEmail)) },
                    new[] { ("Chief complaint", v.ChiefComplaint), ("Clinical notes", S(v.ClinicalNotes)), ("Diagnosis", S(v.Diagnosis)), ("Treatment plan", S(v.TreatmentPlan)),
                        ("Outcome", v.Outcome is null ? "—" : H(v.Outcome)), ("Follow-up", follow is null ? "None" : $"{D(follow.DueDate)} — {follow.Reason}") },
                    tables, caller.Email);
                return (new Built(model, $"Consultation summary {v.Reference}", v.WorkerId, new { v.Reference, Assessments = a.Count, Prescriptions = rx.Select(p => p.Reference) }), null);
            }
            case "PRESCRIPTION":
            {
                var p = await Db.Prescriptions.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == sourceId && x.FactoryId == factoryId, ct);
                if (p is null) return (null, "Choose a prescription of this factory.");
                if (p.Status is "DRAFT" or "CANCELLED") return (null, "Only a finalised prescription is printed.");
                var w = await _m.WorkerDtoAsync(p.WorkerId, ct);
                var allergies = await Db.MedicalProfiles.AsNoTracking().Where(x => x.WorkerId == p.WorkerId).Select(x => x.Allergies).FirstOrDefaultAsync(ct);
                var model = Model("Prescription", factory,
                    new[] { ("Prescription", p.Reference), ("Worker", W(w)), ("Age / gender", $"{N(w.Age)} / {S(w.Gender)}"), ("Department", S(w.Department)),
                        ("Prescribed by", S(p.PrescriberEmail)), ("Finalised", T(p.FinalizedAt)) },
                    new[] { ("Known allergies", S(allergies)), ("Notes", S(p.Notes)) },
                    new[] { new RenderTable("Medicines (Rx)", new[] { "#", "Medicine", "Dose", "Frequency", "Days", "Qty", "Instructions" },
                        p.Items.OrderBy(i => i.Position).Select((i, n) => (IReadOnlyList<string>)new[] { (n + 1).ToString(Inv), i.MedicineName, i.Dose, i.Frequency, i.DurationDays.ToString(Inv), N(i.Quantity), S(i.Instructions) }).ToList()) },
                    caller.Email, "Take medicines exactly as written. Come back to the medical centre if you feel worse.", "ওষুধ লেখা অনুযায়ী খাবেন। খারাপ লাগলে আবার মেডিকেল সেন্টারে আসবেন।");
                return (new Built(model, $"Prescription {p.Reference}", p.WorkerId, new { p.Reference, Items = p.Items.Count }), null);
            }
            case "REFERRAL_FORM":
            {
                var r = await Db.HospitalReferrals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sourceId && x.FactoryId == factoryId, ct);
                if (r is null) return (null, "Choose a referral of this factory.");
                var w = await _m.WorkerDtoAsync(r.WorkerId, ct);
                var h = await Db.Hospitals.AsNoTracking().FirstAsync(x => x.Id == r.HospitalId, ct);
                var profile = await Db.MedicalProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.WorkerId == r.WorkerId, ct);
                var model = Model("Hospital referral", factory,
                    new[] { ("Referral", r.Reference), ("Urgency", H(r.Urgency)), ("To", h.Name), ("Hospital address", S(h.Address)), ("Referred by", r.ReferredByEmail), ("Date", T(r.CreatedAt)) },
                    new[] { ("Patient", W(w)), ("Age / gender", $"{N(w.Age)} / {S(w.Gender)}"), ("Reason for referral", r.Reason), ("Clinical summary", S(r.ClinicalSummary)),
                        ("Blood group", S(profile?.BloodGroup)), ("Allergies", S(profile?.Allergies)), ("Current medication", S(profile?.CurrentMedications)),
                        ("Transport", S(r.Transport)), ("Escort", S(r.Escort)), ("Appointment", T(r.AppointmentAt)) },
                    Array.Empty<RenderTable>(), caller.Email, "Please return the findings and discharge advice with the worker to the factory medical centre.");
                return (new Built(model, $"Referral form {r.Reference}", r.WorkerId, new { r.Reference, Hospital = h.Name }), null);
            }
            case "ACCIDENT_REPORT":
            {
                var o = await Db.OccupationalIncidents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sourceId && x.FactoryId == factoryId, ct);
                if (o is null) return (null, "Choose an occupational health incident of this factory.");
                var w = o.WorkerId is { } wid ? await _m.WorkerDtoAsync(wid, ct) : null;
                var actions = await Db.CorrectiveActions.AsNoTracking().Where(x => x.IncidentId == o.Id).OrderBy(x => x.CreatedAt).ToListAsync(ct);
                var model = Model("Workplace accident / injury report", factory,
                    new[] { ("Incident", o.Reference), ("Kind", H(o.Kind)), ("Severity", H(o.Severity)), ("Occurred", T(o.OccurredAt)), ("Location", S(o.Location)), ("Line", S(o.LineId)) },
                    new[] { ("Worker", w is null ? "Not recorded" : W(w)), ("What happened", o.Description), ("Body part", S(o.BodyPart)), ("Days lost", N(o.LostDays)),
                        ("Exposure", o.ExposureLevel is null ? "—" : $"{N(o.ExposureLevel)} {o.ExposureUnit}"), ("Root cause", S(o.RootCause)), ("Status", H(o.Status)), ("Reported by", o.ReportedByEmail) },
                    new[] { new RenderTable("Corrective actions", new[] { "Action", "Owner", "Due", "Status", "Done" },
                        actions.Select(x => (IReadOnlyList<string>)new[] { x.Action, S(x.Owner), x.DueDate is { } dd ? D(dd) : "—", H(x.Status), T(x.DoneAt) }).ToList()) },
                    caller.Email);
                return (new Built(model, $"Accident report {o.Reference}", o.WorkerId, new { o.Reference, Actions = actions.Count }), null);
            }
            case "CHECKUP_REPORT":
            {
                var c = await Db.CheckupCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sourceId && x.FactoryId == factoryId, ct);
                if (c is null) return (null, "Choose a checkup campaign of this factory.");
                var rec = await MedicalQueries.CheckupRecordsAsync(_m, Db.CheckupRecords.AsNoTracking().Where(x => x.CampaignId == c.Id), true, ct);
                var model = Model("Health checkup report", factory,
                    new[] { ("Campaign", c.Title), ("Type", H(c.Kind)), ("Dates", $"{D(c.StartDate)} – {D(c.EndDate)}"), ("Status", H(c.Status)),
                        ("Workers", rec.Count.ToString(Inv)), ("Checked", rec.Count(x => x.Status is "MEASURED" or "REVIEWED").ToString(Inv)) },
                    new[] { ("Absent", rec.Count(x => x.Status == "ABSENT").ToString(Inv)), ("Normal", rec.Count(x => x.Result == "NORMAL").ToString(Inv)),
                        ("Needs follow-up", rec.Count(x => x.Result == "NEEDS_FOLLOW_UP").ToString(Inv)), ("Referred", rec.Count(x => x.Result == "REFER").ToString(Inv)) },
                    new[] { new RenderTable("Results", new[] { "Worker", "BP", "Pulse", "BMI", "Hb", "Vision L/R", "Result", "Reviewed by" },
                        rec.OrderBy(x => x.Worker.WorkerCode).Select(x => (IReadOnlyList<string>)new[] { W(x.Worker), x.SystolicBp is null ? "—" : $"{x.SystolicBp}/{x.DiastolicBp}", N(x.PulseBpm), N(x.Bmi),
                            N(x.HemoglobinGdl), $"{S(x.VisionLeft)} / {S(x.VisionRight)}", x.Result is null ? H(x.Status) : H(x.Result), S(x.ReviewedByEmail) }).ToList()) },
                    caller.Email);
                return (new Built(model, $"Checkup report: {c.Title}", null, new { c.Title, Records = rec.Count }), null);
            }
            case "CAMPAIGN_REPORT":
            {
                var c = (await MedicalQueries.AwarenessCampaignItemsAsync(_m, Db.AwarenessCampaigns.AsNoTracking().Where(x => x.Id == sourceId && x.FactoryId == factoryId), ct)).FirstOrDefault();
                if (c is null) return (null, "Choose an awareness session of this factory.");
                var feedback = await Db.AwarenessParticipation.AsNoTracking().Where(x => x.CampaignId == c.Id && x.Feedback != null).Select(x => x.Feedback!).Take(50).ToListAsync(ct);
                var model = Model("Health awareness session report", factory,
                    new[] { ("Session", c.Title), ("Topic", H(c.Category)), ("Date", D(c.SessionDate)), ("Location", S(c.Location)), ("Facilitator", S(c.Facilitator)), ("Department", S(c.TargetDepartment)) },
                    new[] { ("Content", S(c.ContentTitle)), ("Invited", c.Participants.ToString(Inv)), ("Attended", c.Attended.ToString(Inv)), ("Average rating", c.AverageRating is { } x ? $"{x:0.0} / 5" : "—"), ("Notes", S(c.Notes)) },
                    new[] { new RenderTable("Feedback (anonymous)", new[] { "Comment" }, feedback.Select(f => (IReadOnlyList<string>)new[] { f }).ToList()) },
                    caller.Email);
                return (new Built(model, $"Awareness report: {c.Title}", null, new { c.Title, c.Attended }), null);
            }
        }

        // Period documents.
        if (from is not { } f || to is not { } t) return (null, "Choose the period (from and to).");
        if (t < f) return (null, "The period ends before it starts.");
        if (t.DayNumber - f.DayNumber > 366) return (null, "A period is at most a year.");
        var start = DayStart(f);
        var end = DayStart(t.AddDays(1));
        var period = $"{D(f)} – {D(t)}";
        switch (type.Code)
        {
            case "VISIT_REGISTER":
            {
                var rows = await Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == factoryId && v.ArrivedAt >= start && v.ArrivedAt < end).OrderBy(v => v.ArrivedAt).ToListAsync(ct);
                var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
                var triage = await Db.ClinicalAssessments.AsNoTracking().Where(a => a.FactoryId == factoryId && a.RecordedAt >= start && a.RecordedAt < end)
                    .GroupBy(a => a.VisitId).Select(g => new { g.Key, Triage = g.OrderByDescending(a => a.RecordedAt).Select(a => a.Triage).First() }).ToDictionaryAsync(x => x.Key, x => x.Triage, ct);
                var model = Model("Medical visit register", factory, new[] { ("Period", period), ("Visits", rows.Count.ToString(Inv)) }, Array.Empty<(string, string)>(),
                    new[] { new RenderTable("Visits", new[] { "Ref", "Arrived", "Worker", "Type", "Triage", "Complaint", "Outcome", "Clinician" },
                        rows.Select(v => (IReadOnlyList<string>)new[] { v.Reference, T(v.ArrivedAt), W(map[v.WorkerId]), H(v.VisitType), triage.TryGetValue(v.Id, out var tr) ? H(tr) : "—",
                            v.ChiefComplaint, v.Outcome is null ? H(v.Status) : H(v.Outcome), S(v.ClinicianEmail) }).ToList()) }, caller.Email);
                return (new Built(model, $"Visit register {period}", null, new { From = f, To = t, Visits = rows.Count }), null);
            }
            case "FIRST_AID_REGISTER":
            {
                var rows = await Db.EmergencyIncidents.AsNoTracking().Where(e => e.FactoryId == factoryId && e.ReportedAt >= start && e.ReportedAt < end).OrderBy(e => e.ReportedAt).ToListAsync(ct);
                var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
                var model = Model("First-aid & emergency register", factory, new[] { ("Period", period), ("Emergencies", rows.Count.ToString(Inv)) }, Array.Empty<(string, string)>(),
                    new[] { new RenderTable("Emergencies", new[] { "Ref", "Reported", "Person", "Location", "Type", "Severity", "Response (min)", "First aid", "Status", "Responder" },
                        rows.Select(e => (IReadOnlyList<string>)new[] { e.Reference, T(e.ReportedAt), e.WorkerId is { } wid ? W(map[wid]) : S(e.PersonDescription), e.Location, H(e.EmergencyType),
                            e.Severity is null ? "—" : H(e.Severity), e.AcknowledgedAt is { } ack ? ((int)Math.Round((ack - e.ReportedAt).TotalMinutes)).ToString(Inv) : "—", S(e.FirstAidGiven), H(e.Status), S(e.ResponderEmail) }).ToList()) },
                    caller.Email);
                return (new Built(model, $"First-aid register {period}", null, new { From = f, To = t, Emergencies = rows.Count }), null);
            }
            case "DISTRIBUTION_REGISTER":
            {
                var rows = await MedicalQueries.DispensationsAsync(_m, Db.MedicineDispensations.AsNoTracking().Where(d => d.FactoryId == factoryId && d.DispensedAt >= start && d.DispensedAt < end), true, ct);
                var model = Model("Medicine distribution register", factory, new[] { ("Period", period), ("Lines", rows.Count.ToString(Inv)) }, Array.Empty<(string, string)>(),
                    new[] { new RenderTable("Dispensed", new[] { "Date", "Prescription", "Worker", "Medicine", "Batch", "Expiry", "Qty", "By" },
                        rows.OrderBy(r => r.DispensedAt).Select(r => (IReadOnlyList<string>)new[] { T(r.DispensedAt), S(r.PrescriptionReference), r.Worker is null ? "—" : W(r.Worker), r.MedicineName,
                            r.BatchNumber, D(r.ExpiryDate), N(r.Quantity), r.DispensedByEmail }).ToList()) }, caller.Email);
                return (new Built(model, $"Distribution register {period}", null, new { From = f, To = t, Lines = rows.Count }), null);
            }
            case "FOLLOWUP_REGISTER":
            {
                var rows = await Db.MedicalFollowUps.AsNoTracking().Where(x => x.FactoryId == factoryId && x.DueDate >= f && x.DueDate <= t).OrderBy(x => x.DueDate).ToListAsync(ct);
                var map = await _m.WorkersAsync(rows.Select(r => r.WorkerId), ct);
                var model = Model("Follow-up register", factory, new[] { ("Period", period), ("Follow-ups", rows.Count.ToString(Inv)), ("Done", rows.Count(r => r.Status == "DONE").ToString(Inv)),
                        ("Missed", rows.Count(r => r.Status == "MISSED").ToString(Inv)) }, Array.Empty<(string, string)>(),
                    new[] { new RenderTable("Follow-ups", new[] { "Due", "Worker", "From", "Reason", "Status", "Completed" },
                        rows.Select(x => (IReadOnlyList<string>)new[] { D(x.DueDate), W(map[x.WorkerId]), H(x.SourceType), x.Reason, H(x.Status), T(x.CompletedAt) }).ToList()) }, caller.Email);
                return (new Built(model, $"Follow-up register {period}", null, new { From = f, To = t, FollowUps = rows.Count }), null);
            }
            case "MONTHLY_REPORT":
            {
                var visits = await Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == factoryId && v.ArrivedAt >= start && v.ArrivedAt < end && v.Status != "CANCELLED")
                    .GroupBy(v => v.VisitType).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
                var outcomes = await Db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == factoryId && v.ArrivedAt >= start && v.ArrivedAt < end && v.Outcome != null)
                    .GroupBy(v => v.Outcome!).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
                var em = await Db.EmergencyIncidents.AsNoTracking().Where(e => e.FactoryId == factoryId && e.ReportedAt >= start && e.ReportedAt < end && e.Status != "CANCELLED")
                    .Select(e => new { e.EmergencyType, e.Severity, e.ReportedAt, e.AcknowledgedAt }).ToListAsync(ct);
                var meds = await (from d in Db.MedicineDispensations.AsNoTracking().Where(d => d.FactoryId == factoryId && d.DispensedAt >= start && d.DispensedAt < end)
                                  join m in Db.Medicines.AsNoTracking() on d.MedicineId equals m.Id
                                  group d by new { m.GenericName, m.Strength, m.Unit } into g
                                  select new { g.Key.GenericName, g.Key.Strength, g.Key.Unit, Qty = g.Sum(x => x.Quantity), Workers = g.Select(x => x.WorkerId).Distinct().Count() })
                                  .OrderByDescending(x => x.Qty).Take(15).ToListAsync(ct);
                var referrals = await Db.HospitalReferrals.AsNoTracking().Where(r => r.FactoryId == factoryId && r.CreatedAt >= start && r.CreatedAt < end)
                    .GroupBy(r => r.Urgency).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
                var checkups = await Db.CheckupRecords.AsNoTracking().Where(r => r.FactoryId == factoryId && r.MeasuredAt >= start && r.MeasuredAt < end).CountAsync(ct);
                var occ = await Db.OccupationalIncidents.AsNoTracking().Where(o => o.FactoryId == factoryId && o.OccurredAt >= start && o.OccurredAt < end)
                    .GroupBy(o => o.Kind).Select(g => new { g.Key, N = g.Count(), Lost = g.Sum(x => x.LostDays ?? 0) }).ToListAsync(ct);
                var ackMins = em.Where(e => e.AcknowledgedAt is not null).Select(e => (e.AcknowledgedAt!.Value - e.ReportedAt).TotalMinutes).ToList();
                static IReadOnlyList<IReadOnlyList<string>> Rows(IEnumerable<(string Key, int Count)> g) =>
                    MedicalRules.Suppress(g).Select(x => (IReadOnlyList<string>)new[] { H(x.Key), x.Count.ToString(Inv) }).ToList();
                var model = Model("Monthly medical report", factory,
                    new[] { ("Period", period), ("Visits", visits.Sum(v => v.N).ToString(Inv)), ("Emergencies", em.Count.ToString(Inv)),
                        ("Median response", ackMins.Count == 0 ? "—" : $"{ackMins.OrderBy(x => x).ElementAt(ackMins.Count / 2):0} min"),
                        ("Referrals", referrals.Sum(r => r.N).ToString(Inv)), ("Checkups done", checkups.ToString(Inv)) },
                    new[] { ("Occupational incidents", occ.Sum(o => o.N).ToString(Inv)), ("Days lost (injury/illness)", occ.Sum(o => o.Lost).ToString(Inv)) },
                    new[]
                    {
                        new RenderTable("Visits by type", new[] { "Type", "Visits" }, Rows(visits.Select(v => (v.Key, v.N)))),
                        new RenderTable("Visit outcomes", new[] { "Outcome", "Visits" }, Rows(outcomes.Select(v => (v.Key, v.N)))),
                        new RenderTable("Emergencies by type", new[] { "Type", "Count" }, Rows(em.GroupBy(e => e.EmergencyType).Select(g => (g.Key, g.Count())))),
                        new RenderTable("Emergencies by severity", new[] { "Severity", "Count" }, Rows(em.GroupBy(e => e.Severity ?? "UNCLASSIFIED").Select(g => (g.Key, g.Count())))),
                        new RenderTable("Medicine use (top 15)", new[] { "Medicine", "Quantity", "Workers" },
                            meds.Select(x => (IReadOnlyList<string>)new[] { x.GenericName + (x.Strength is null ? "" : " " + x.Strength), $"{N(x.Qty)} {x.Unit}", x.Workers.ToString(Inv) }).ToList()),
                        new RenderTable("Referrals by urgency", new[] { "Urgency", "Count" }, Rows(referrals.Select(r => (r.Key, r.N)))),
                        new RenderTable("Occupational health", new[] { "Kind", "Count" }, Rows(occ.Select(o => (o.Key, o.N)))),
                    },
                    caller.Email, "Anonymised: no names; groups smaller than 3 are combined.");
                return (new Built(model, $"Monthly medical report {f:MMMM yyyy}", null, new { From = f, To = t }), null);
            }
        }
        return (null, "This document type can't be generated.");
    }

    private (string Type, Guid? Id) SourceOf(MedicalRules.DocumentType type, Guid? sourceId) => type.Source switch
    {
        "PERIOD" or "UPLOAD" => (type.Source, null),
        _ => (type.Source, sourceId),
    };

    private async Task<MedicalDocumentRevision> StoreRevisionAsync(AccessContext caller, MedicalDocument d, int number, byte[] bytes, string ext, string contentType, string fileName,
        string? contentJson, string? note, CancellationToken ct)
    {
        var key = await _files.SaveAsync(bytes, ext, ct);
        var rev = new MedicalDocumentRevision
        {
            DocumentId = d.Id, FactoryId = d.FactoryId, Number = number, ContentJson = contentJson, StorageKey = key, ContentType = contentType,
            FileName = Clip(fileName, 255)!, SizeBytes = bytes.LongLength, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            Note = Clip(note, 500), CreatedByUserId = caller.UserId, CreatedByEmail = caller.Email,
        };
        Db.MedicalDocumentRevisions.Add(rev);
        return rev;
    }

    private static string FileNameFor(string reference, string title)
    {
        var slug = new string($"{reference}-{title}".ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-').ToArray());
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return (slug.Length > 80 ? slug[..80] : slug).Trim('-') + ".pdf";
    }

    public async Task<AccessResult<MedDocumentDetail>> GenerateAsync(AccessContext caller, MedDocumentGenerate b, string? traceId, CancellationToken ct)
    {
        if (MedicalRules.DocumentTypeOf(MedicalRules.Norm(b.Kind)) is not { } type || type.Code == "ATTACHMENT")
            return AccessResult<MedDocumentDetail>.Invalid("invalid_kind", "Choose the kind of document to generate.");
        if (!MedicalRules.CanCreateDocument(caller, type)) return Denied<MedDocumentDetail>($"Your role can't create a {type.Name.ToLowerInvariant()}.");
        if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is not { } factoryId) return NoFactory<MedDocumentDetail>();
        if (!type.Period && b.SourceId is null) return AccessResult<MedDocumentDetail>.Invalid("source_required", "Choose the record the document is made from.");
        var (built, error) = await BuildAsync(caller, type, factoryId, b.SourceId, b.From, b.To, ct);
        if (built is null) return AccessResult<MedDocumentDetail>.Invalid("cannot_generate", error!);
        var (sourceType, sourceId) = SourceOf(type, b.SourceId);
        var d = new MedicalDocument
        {
            Reference = await _m.NextReferenceAsync("MD", ct), FactoryId = factoryId, Kind = type.Code, Title = Clip(built.Title, 200)!, WorkerId = built.WorkerId,
            SourceType = sourceType == "PERIOD" ? null : sourceType, SourceId = sourceId, PeriodFrom = type.Period ? b.From : null, PeriodTo = type.Period ? b.To : null,
            CreatedByUserId = caller.UserId, CreatedByEmail = caller.Email,
        };
        Db.MedicalDocuments.Add(d);
        byte[] pdf;
        try { pdf = DocumentRender.Pdf(built.Model); }
        catch (Exception ex)
        {
            _m.Log.LogError(ex, "Medical document render failed for {Kind}", type.Code);
            return AccessResult<MedDocumentDetail>.Conflict("render_failed", "The PDF couldn't be produced. Try again; if it keeps failing, tell the administrator.");
        }
        var rev = await StoreRevisionAsync(caller, d, 1, pdf, "pdf", "application/pdf", FileNameFor(d.Reference, d.Title), JsonSerializer.Serialize(built.Snapshot), "Generated", ct);
        _m.Audit(caller, factoryId, "document.generated", "document", d.Id, d.WorkerId, null, d.Status, $"{d.Reference} · {type.Code} · rev 1", traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch
        {
            await _files.DeleteAsync(rev.StorageKey, CancellationToken.None);
            throw;
        }
        return AccessResult<MedDocumentDetail>.Created(await DetailAsync(caller, d, ct));
    }

    public async Task<AccessResult<MedDocumentDetail>> UploadAsync(AccessContext caller, MedDocumentUpload b, string? traceId, CancellationToken ct)
    {
        var type = MedicalRules.DocumentTypeOf("ATTACHMENT")!;
        if (!MedicalRules.CanCreateDocument(caller, type)) return Denied<MedDocumentDetail>("Your role can't upload medical documents.");
        if (b.Content.Length == 0) return AccessResult<MedDocumentDetail>.Invalid("empty_file", "The file is empty.");
        if (!DocumentFileReader.TryInspect(b.Content, b.FileName, MedicalFileStore.MaxUploadBytes, out var info, out var err))
            return AccessResult<MedDocumentDetail>.Invalid("invalid_file", DocumentFileReader.Describe(err!, MedicalFileStore.MaxUploadBytes));
        if (!MedicalFileStore.Extensions.Contains(info!.Extension)) return AccessResult<MedDocumentDetail>.Invalid("invalid_file", "Upload a PDF or a photo (JPG, PNG, WebP).");
        Guid factoryId; Guid? workerId = null;
        var sourceType = MedicalRules.Norm(b.SourceType);
        if (b.WorkerId is { } wid)
        {
            if (await _m.WorkerAsync(caller, wid, ct) is not { } w) return AccessResult<MedDocumentDetail>.Invalid("worker_not_found", "No such worker in your factory.");
            factoryId = w.FactoryId; workerId = w.Id;
        }
        else if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is { } f) factoryId = f;
        else return NoFactory<MedDocumentDetail>();
        if (sourceType is not null)
        {
            if (sourceType is not ("VISIT" or "REFERRAL" or "EMERGENCY" or "OCCUPATIONAL")) return AccessResult<MedDocumentDetail>.Invalid("invalid_source", "Attach to a visit, referral, emergency or incident.");
            if (b.SourceId is not { } sid) return AccessResult<MedDocumentDetail>.Invalid("source_required", "Choose the record to attach to.");
            Guid? owner = sourceType switch
            {
                "VISIT" => await Db.MedicalVisits.Where(x => x.Id == sid && x.FactoryId == factoryId).Select(x => (Guid?)x.WorkerId).FirstOrDefaultAsync(ct),
                "REFERRAL" => await Db.HospitalReferrals.Where(x => x.Id == sid && x.FactoryId == factoryId).Select(x => (Guid?)x.WorkerId).FirstOrDefaultAsync(ct),
                "EMERGENCY" => await Db.EmergencyIncidents.Where(x => x.Id == sid && x.FactoryId == factoryId).Select(x => x.WorkerId ?? Guid.Empty).FirstOrDefaultAsync(ct),
                _ => await Db.OccupationalIncidents.Where(x => x.Id == sid && x.FactoryId == factoryId).Select(x => x.WorkerId ?? Guid.Empty).FirstOrDefaultAsync(ct),
            };
            if (owner is null) return AccessResult<MedDocumentDetail>.Invalid("source_not_found", "That record isn't in this factory.");
            if (owner != Guid.Empty)
            {
                if (workerId is not null && workerId != owner) return AccessResult<MedDocumentDetail>.Invalid("worker_mismatch", "The record belongs to a different worker.");
                workerId = owner;
            }
        }
        var title = Clip(Clean(b.Title) ?? Path.GetFileNameWithoutExtension(b.FileName), 200);
        if (string.IsNullOrWhiteSpace(title)) return AccessResult<MedDocumentDetail>.Invalid("title_required", "Give the document a title.");
        var d = new MedicalDocument
        {
            Reference = await _m.NextReferenceAsync("MD", ct), FactoryId = factoryId, Kind = "ATTACHMENT", Title = title, WorkerId = workerId,
            SourceType = sourceType, SourceId = sourceType is null ? null : b.SourceId, CreatedByUserId = caller.UserId, CreatedByEmail = caller.Email,
        };
        Db.MedicalDocuments.Add(d);
        var safeName = new string(Path.GetFileNameWithoutExtension(b.FileName).Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray());
        var rev = await StoreRevisionAsync(caller, d, 1, b.Content, info.Extension, info.ContentType, $"{Clip(safeName, 80)}.{info.Extension}", null, "Uploaded", ct);
        _m.Audit(caller, factoryId, "document.uploaded", "document", d.Id, workerId, null, d.Status, $"{d.Reference} · {info.Extension}", traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch
        {
            await _files.DeleteAsync(rev.StorageKey, CancellationToken.None);
            throw;
        }
        return AccessResult<MedDocumentDetail>.Created(await DetailAsync(caller, d, ct));
    }

    public async Task<AccessResult<MedDocumentDetail>> RegenerateAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } d) return NotFound<MedDocumentDetail>("document");
        var type = MedicalRules.DocumentTypeOf(d.Kind)!;
        if (!MedicalRules.CanCreateDocument(caller, type)) return Denied<MedDocumentDetail>($"Your role can't create a {type.Name.ToLowerInvariant()}.");
        if (d.Kind == "ATTACHMENT") return AccessResult<MedDocumentDetail>.Conflict("not_generated", "An uploaded file isn't regenerated; upload a new one.");
        if (d.Status is not ("DRAFT" or "REJECTED")) return AccessResult<MedDocumentDetail>.Conflict("locked", d.Status == "APPROVED" ? "An approved document is final." : "The document is waiting for approval.");
        var (built, error) = await BuildAsync(caller, type, d.FactoryId, d.SourceId, d.PeriodFrom, d.PeriodTo, ct);
        if (built is null) return AccessResult<MedDocumentDetail>.Conflict("cannot_generate", error!);
        var pdf = DocumentRender.Pdf(built.Model);
        var from = d.Status;
        d.CurrentRevision += 1; d.Status = "DRAFT"; d.UpdatedAt = DateTimeOffset.UtcNow;
        var rev = await StoreRevisionAsync(caller, d, d.CurrentRevision, pdf, "pdf", "application/pdf", FileNameFor(d.Reference, d.Title), JsonSerializer.Serialize(built.Snapshot), "Regenerated", ct);
        _m.Audit(caller, d.FactoryId, "document.regenerated", "document", d.Id, d.WorkerId, from, d.Status, $"rev {d.CurrentRevision}", traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (Exception ex)
        {
            await _files.DeleteAsync(rev.StorageKey, CancellationToken.None);
            if (ex is DbUpdateConcurrencyException or DbUpdateException) return Stale<MedDocumentDetail>();
            throw;
        }
        return AccessResult<MedDocumentDetail>.Ok(await DetailAsync(caller, d, ct));
    }

    public async Task<AccessResult<MedDocumentDetail>> SubmitAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } d) return NotFound<MedDocumentDetail>("document");
        if (!MedicalRules.CanCreateDocument(caller, MedicalRules.DocumentTypeOf(d.Kind)!)) return Denied<MedDocumentDetail>("Your role can't submit this document.");
        if (d.Status is not ("DRAFT" or "REJECTED")) return AccessResult<MedDocumentDetail>.Conflict("not_draft", $"The document is {d.Status.ToLowerInvariant()}.");
        var from = d.Status;
        d.Status = "SUBMITTED"; d.SubmittedAt = DateTimeOffset.UtcNow; d.UpdatedAt = d.SubmittedAt.Value;
        _m.Audit(caller, d.FactoryId, "document.submitted", "document", d.Id, d.WorkerId, from, d.Status, $"rev {d.CurrentRevision}", traceId);
        await _m.NotifyHoldersAsync(d.FactoryId, Permissions.MedicalDocumentsApprove, "medical.document", "Medical document to approve",
            $"{d.Reference}: {d.Title}", $"/app/medical/documents/{d.Id}", "medical_document", d.Id, caller.UserId, ct);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedDocumentDetail>(); }
        return AccessResult<MedDocumentDetail>.Ok(await DetailAsync(caller, d, ct));
    }

    public async Task<AccessResult<MedDocumentDetail>> DecideAsync(AccessContext caller, Guid id, bool approve, string? note, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } d) return NotFound<MedDocumentDetail>("document");
        if (!caller.Has(Permissions.MedicalDocumentsApprove)) return Denied<MedDocumentDetail>("Your role can't approve medical documents.");
        if (d.Status != "SUBMITTED") return AccessResult<MedDocumentDetail>.Conflict("not_submitted", "Only a submitted document is approved or rejected.");
        if (d.CreatedByUserId == caller.UserId) return AccessResult<MedDocumentDetail>.Forbidden("own_document", "You created this document; someone else approves it.");
        if (!approve && Clean(note) is null) return AccessResult<MedDocumentDetail>.Invalid("note_required", "Say what to fix when rejecting.");
        d.Status = approve ? "APPROVED" : "REJECTED"; d.DecidedAt = DateTimeOffset.UtcNow; d.DecidedByUserId = caller.UserId; d.DecidedByEmail = caller.Email;
        d.DecisionNote = Clip(Clean(note), 1000); d.UpdatedAt = d.DecidedAt.Value;
        _m.Audit(caller, d.FactoryId, approve ? "document.approved" : "document.rejected", "document", d.Id, d.WorkerId, "SUBMITTED", d.Status, $"rev {d.CurrentRevision}", traceId);
        if (d.CreatedByUserId is { } author)
            _m.Notify(author, d.FactoryId, "medical.document", approve ? "Medical document approved" : "Medical document rejected", $"{d.Reference}: {d.Title}",
                $"/app/medical/documents/{d.Id}", "medical_document", d.Id);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedDocumentDetail>(); }
        return AccessResult<MedDocumentDetail>.Ok(await DetailAsync(caller, d, ct));
    }

    public async Task<AccessResult<MedFile>> FileAsync(AccessContext caller, Guid id, int? revision, string? traceId, CancellationToken ct)
    {
        if (await InScopeAsync(caller, id, ct) is not { } d) return NotFound<MedFile>("document");
        var number = revision ?? d.CurrentRevision;
        var rev = await Db.MedicalDocumentRevisions.AsNoTracking().FirstOrDefaultAsync(r => r.DocumentId == d.Id && r.Number == number, ct);
        if (rev is null) return NotFound<MedFile>("revision");
        var stream = await _files.OpenReadAsync(rev.StorageKey, ct);
        if (stream is null)
        {
            _m.Log.LogError("Medical document file missing: {Reference} rev {Number}", d.Reference, number);
            return AccessResult<MedFile>.Conflict("file_missing", "The stored file is missing on the server. Regenerate or upload it again, and tell the administrator.");
        }
        await _m.AuditReadAsync(caller, d.FactoryId, "document.downloaded", "document", d.Id, d.WorkerId, $"{d.Reference} rev {number}", traceId, ct);
        return AccessResult<MedFile>.Ok(new MedFile(stream, rev.ContentType, rev.FileName));
    }
}
