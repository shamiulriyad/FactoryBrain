using BunonBrain.Application.History;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Medical.MedicalCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// Worker health awareness (Bangla-first content and sessions), healthcare
/// complaints / welfare requests (anonymous ones store no identity at all), and
/// occupational health incidents with corrective actions and anonymised trends.
/// </summary>
public sealed class MedicalWelfareService : IMedicalWelfareService
{
    private readonly MedicalCore _m;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalWelfareService(MedicalCore core) { _m = core; }

    // ── Awareness content ──────────────────────────────────────────────────

    public async Task<AccessResult<IReadOnlyList<MedAwarenessContentDto>>> ContentAsync(AccessContext caller, Guid? factoryId, string? category, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedAwarenessContentDto>>();
        var q = InScope(Db.AwarenessContent.AsNoTracking(), caller, factoryId);
        if (MedicalRules.Norm(category) is { } c) q = q.Where(x => x.Category == c);
        var list = await q.OrderByDescending(x => x.UpdatedAt).Take(300).ToListAsync(ct);
        return AccessResult<IReadOnlyList<MedAwarenessContentDto>>.Ok(list.Select(MedicalQueries.ToDto).ToList());
    }

    public async Task<AccessResult<MedAwarenessContentDto>> SaveContentAsync(AccessContext caller, Guid? id, MedAwarenessContentWrite b, string? traceId, CancellationToken ct)
    {
        HealthAwarenessContent c;
        if (id is { } cid)
        {
            var found = await Db.AwarenessContent.FirstOrDefaultAsync(x => x.Id == cid, ct);
            if (found is null || !caller.CanAccessFactory(found.FactoryId)) return NotFound<MedAwarenessContentDto>("awareness content");
            if (b.ExpectedVersion is { } v && v != found.Version) return Stale<MedAwarenessContentDto>();
            c = found;
        }
        else
        {
            if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is not { } f) return NoFactory<MedAwarenessContentDto>();
            c = new HealthAwarenessContent { FactoryId = f, CreatedByEmail = caller.Email };
        }
        var cat = MedicalRules.Norm(b.Category) ?? (id is null ? null : c.Category);
        if (!MedicalRules.Is(cat, MedicalRules.AwarenessCategories)) return AccessResult<MedAwarenessContentDto>.Invalid("invalid_category", "Choose the topic from the list.");
        c.Category = cat!;
        if (Clean(b.TitleBn) is { } tbn) c.TitleBn = Clip(tbn, 200)!;
        if (Clean(b.BodyBn) is { } bbn) c.BodyBn = Clip(bbn, 8000)!;
        if (id is null && (c.TitleBn is null || c.BodyBn is null))
            return AccessResult<MedAwarenessContentDto>.Invalid("bangla_required", "Write the title and message in Bangla (বাংলা) first; English is optional.");
        if (b.TitleEn is not null) c.TitleEn = Clip(Clean(b.TitleEn), 200);
        if (b.BodyEn is not null) c.BodyEn = Clip(Clean(b.BodyEn), 8000);
        var wasPublished = c.IsPublished;
        if (b.IsPublished is { } pub) c.IsPublished = pub;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null) Db.AwarenessContent.Add(c);
        _m.Audit(caller, c.FactoryId, id is null ? "awareness.created" : (wasPublished != c.IsPublished ? (c.IsPublished ? "awareness.published" : "awareness.unpublished") : "awareness.updated"),
            "awareness_content", c.Id, null, null, c.IsPublished ? "published" : "draft", c.TitleEn ?? c.Category, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedAwarenessContentDto>(); }
        return id is null ? AccessResult<MedAwarenessContentDto>.Created(MedicalQueries.ToDto(c)) : AccessResult<MedAwarenessContentDto>.Ok(MedicalQueries.ToDto(c));
    }

    // ── Awareness sessions ─────────────────────────────────────────────────

    public async Task<AccessResult<IReadOnlyList<MedAwarenessCampaignDto>>> AwarenessCampaignsAsync(AccessContext caller, Guid? factoryId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedAwarenessCampaignDto>>();
        var q = InScope(Db.AwarenessCampaigns.AsNoTracking(), caller, factoryId);
        if (from is { } f) q = q.Where(c => c.SessionDate >= f);
        if (to is { } t) q = q.Where(c => c.SessionDate <= t);
        var list = await MedicalQueries.AwarenessCampaignItemsAsync(_m, q.OrderByDescending(c => c.SessionDate).Take(200), ct);
        return AccessResult<IReadOnlyList<MedAwarenessCampaignDto>>.Ok(list);
    }

    private async Task<MedAwarenessCampaignDetail> CampaignDetailAsync(Guid id, CancellationToken ct)
    {
        var dto = (await MedicalQueries.AwarenessCampaignItemsAsync(_m, Db.AwarenessCampaigns.AsNoTracking().Where(c => c.Id == id), ct))[0];
        var content = dto.ContentId is { } cid ? await Db.AwarenessContent.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid, ct) : null;
        var parts = await Db.AwarenessParticipation.AsNoTracking().Where(p => p.CampaignId == id).ToListAsync(ct);
        var map = await _m.WorkersAsync(parts.Select(p => p.WorkerId), ct);
        return new MedAwarenessCampaignDetail(dto, content is null ? null : MedicalQueries.ToDto(content),
            parts.OrderBy(p => map[p.WorkerId].WorkerCode).Select(p => new MedParticipationDto(p.Id, map[p.WorkerId], p.Attended, p.Rating, p.Feedback, p.RecordedAt)).ToList());
    }

    private async Task<HealthAwarenessCampaign?> CampaignInScopeAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var c = await Db.AwarenessCampaigns.FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is not null && caller.CanAccessFactory(c.FactoryId) ? c : null;
    }

    public async Task<AccessResult<MedAwarenessCampaignDetail>> AwarenessCampaignAsync(AccessContext caller, Guid id, CancellationToken ct) =>
        await CampaignInScopeAsync(caller, id, ct) is { } c ? AccessResult<MedAwarenessCampaignDetail>.Ok(await CampaignDetailAsync(c.Id, ct)) : NotFound<MedAwarenessCampaignDetail>("awareness session");

    public async Task<AccessResult<MedAwarenessCampaignDetail>> SaveAwarenessCampaignAsync(AccessContext caller, Guid? id, MedAwarenessCampaignWrite b, string? traceId, CancellationToken ct)
    {
        HealthAwarenessCampaign c;
        if (id is { } cid)
        {
            if (await CampaignInScopeAsync(caller, cid, ct) is not { } found) return NotFound<MedAwarenessCampaignDetail>("awareness session");
            if (found.Status == "CANCELLED") return AccessResult<MedAwarenessCampaignDetail>.Conflict("cancelled", "The session was cancelled.");
            if (b.ExpectedVersion is { } v && v != found.Version) return Stale<MedAwarenessCampaignDetail>();
            c = found;
        }
        else
        {
            if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is not { } f) return NoFactory<MedAwarenessCampaignDetail>();
            c = new HealthAwarenessCampaign { FactoryId = f, CreatedByEmail = caller.Email };
        }
        if (b.ContentId is { } content)
        {
            var cont = await Db.AwarenessContent.AsNoTracking().FirstOrDefaultAsync(x => x.Id == content && x.FactoryId == c.FactoryId, ct);
            if (cont is null) return AccessResult<MedAwarenessCampaignDetail>.Invalid("content_not_found", "Choose awareness content of this factory.");
            c.ContentId = content;
            c.Category = cont.Category;
            c.Title ??= cont.TitleEn ?? cont.TitleBn;
        }
        if (Clean(b.Title) is { } title) c.Title = Clip(title, 200)!;
        if (MedicalRules.Norm(b.Category) is { } cat)
        {
            if (!MedicalRules.Is(cat, MedicalRules.AwarenessCategories)) return AccessResult<MedAwarenessCampaignDetail>.Invalid("invalid_category", "Choose the topic from the list.");
            c.Category = cat;
        }
        if (b.SessionDate is { } date) c.SessionDate = date;
        if (id is null && (c.Title is null || c.Category is null || b.SessionDate is null))
            return AccessResult<MedAwarenessCampaignDetail>.Invalid("fields_required", "Title, topic and session date are required.");
        if (b.TargetDepartmentId is { } dept)
        {
            if (!await Db.Departments.AnyAsync(d => d.Id == dept && d.FactoryId == c.FactoryId, ct)) return AccessResult<MedAwarenessCampaignDetail>.Invalid("invalid_department", "That department isn't in this factory.");
            c.TargetDepartmentId = dept;
        }
        if (b.Location is not null) c.Location = Clip(Clean(b.Location), 160);
        if (b.Facilitator is not null) c.Facilitator = Clip(Clean(b.Facilitator), 160);
        if (b.Notes is not null) c.Notes = Clip(Clean(b.Notes), 2000);
        var from = c.Status;
        if (MedicalRules.Norm(b.Status) is { } st && st != c.Status)
        {
            if (!(c.Status == "PLANNED" && st is "HELD" or "CANCELLED")) return AccessResult<MedAwarenessCampaignDetail>.Conflict("invalid_transition", "A planned session is marked held or cancelled.");
            if (st == "HELD" && c.SessionDate > Today) return AccessResult<MedAwarenessCampaignDetail>.Conflict("not_yet", "A session can't be marked held before its date.");
            c.Status = st;
        }
        c.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null) Db.AwarenessCampaigns.Add(c);
        _m.Audit(caller, c.FactoryId, id is null ? "awareness_session.created" : (from != c.Status ? "awareness_session.status" : "awareness_session.updated"),
            "awareness_campaign", c.Id, null, id is null ? null : from, c.Status, c.Title, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedAwarenessCampaignDetail>(); }
        var d = await CampaignDetailAsync(c.Id, ct);
        return id is null ? AccessResult<MedAwarenessCampaignDetail>.Created(d) : AccessResult<MedAwarenessCampaignDetail>.Ok(d);
    }

    public async Task<AccessResult<MedAwarenessCampaignDetail>> RecordAttendanceAsync(AccessContext caller, Guid id, MedAttendanceWrite b, string? traceId, CancellationToken ct)
    {
        if (await CampaignInScopeAsync(caller, id, ct) is not { } c) return NotFound<MedAwarenessCampaignDetail>("awareness session");
        if (c.Status == "CANCELLED") return AccessResult<MedAwarenessCampaignDetail>.Conflict("cancelled", "The session was cancelled.");
        var ids = b.WorkerIds?.Distinct().ToList() ?? new List<Guid>();
        if (ids.Count == 0 && b.DepartmentId is null) return AccessResult<MedAwarenessCampaignDetail>.Invalid("selection_required", "Choose the workers or a department.");
        var attended = b.Attended ?? c.Status == "HELD";
        if (attended && c.SessionDate > Today) return AccessResult<MedAwarenessCampaignDetail>.Conflict("not_yet", "Attendance is recorded on or after the session date; add them as invited instead.");
        var workers = await Db.Workers.AsNoTracking().Where(w => w.FactoryId == c.FactoryId && w.Status == "Active" && (ids.Contains(w.Id) || (b.DepartmentId != null && w.DepartmentId == b.DepartmentId)))
            .Select(w => w.Id).ToListAsync(ct);
        if (ids.Except(workers).Any()) return AccessResult<MedAwarenessCampaignDetail>.Invalid("worker_not_found", "Some chosen workers are not active workers of this factory.");
        if (workers.Count > 3000) return AccessResult<MedAwarenessCampaignDetail>.Invalid("too_many", "Record at most 3000 workers at once.");
        var existing = await Db.AwarenessParticipation.Where(p => p.CampaignId == id && workers.Contains(p.WorkerId)).ToDictionaryAsync(p => p.WorkerId, ct);
        foreach (var w in workers)
        {
            if (existing.TryGetValue(w, out var p)) { p.Attended = attended; p.RecordedAt = DateTimeOffset.UtcNow; p.RecordedByEmail = caller.Email; }
            else Db.AwarenessParticipation.Add(new AwarenessParticipation { CampaignId = id, FactoryId = c.FactoryId, WorkerId = w, Attended = attended, RecordedByEmail = caller.Email });
        }
        _m.Audit(caller, c.FactoryId, "awareness_session.attendance", "awareness_campaign", c.Id, null, null, attended ? "attended" : "invited", $"{workers.Count} worker(s)", traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsUnique(ex)) { return AccessResult<MedAwarenessCampaignDetail>.Conflict("concurrent", "Someone recorded attendance at the same time. Reload."); }
        return AccessResult<MedAwarenessCampaignDetail>.Ok(await CampaignDetailAsync(c.Id, ct));
    }

    private static string? CheckFeedback(MedFeedbackWrite b) =>
        b.Rating is { } r && (r < 1 || r > 5) ? "The rating is 1 to 5." : b.Rating is null && Clean(b.Feedback) is null ? "Give a rating or a comment." : null;

    public async Task<AccessResult<MedAwarenessCampaignDetail>> RecordFeedbackAsync(AccessContext caller, Guid participationId, MedFeedbackWrite b, string? traceId, CancellationToken ct)
    {
        var p = await Db.AwarenessParticipation.FirstOrDefaultAsync(x => x.Id == participationId, ct);
        if (p is null || !caller.CanAccessFactory(p.FactoryId)) return NotFound<MedAwarenessCampaignDetail>("participant");
        if (CheckFeedback(b) is { } err) return AccessResult<MedAwarenessCampaignDetail>.Invalid("invalid_feedback", err);
        if (!p.Attended) return AccessResult<MedAwarenessCampaignDetail>.Conflict("not_attended", "Record attendance before feedback.");
        p.Rating = b.Rating ?? p.Rating; p.Feedback = Clip(Clean(b.Feedback), 1000) ?? p.Feedback; p.RecordedAt = DateTimeOffset.UtcNow; p.RecordedByEmail = caller.Email;
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedAwarenessCampaignDetail>.Ok(await CampaignDetailAsync(p.CampaignId, ct));
    }

    public async Task<AccessResult<MedAwarenessCampaignDto>> SelfFeedbackAsync(AccessContext caller, Guid campaignId, MedFeedbackWrite b, string? traceId, CancellationToken ct)
    {
        if (await _m.SelfWorkerAsync(caller, ct) is not { } w) return AccessResult<MedAwarenessCampaignDto>.Forbidden("no_worker_profile", "Your account is not linked to a worker profile.");
        var p = await Db.AwarenessParticipation.FirstOrDefaultAsync(x => x.CampaignId == campaignId && x.WorkerId == w.Id, ct);
        if (p is null || !p.Attended) return AccessResult<MedAwarenessCampaignDto>.Conflict("not_attended", "You can rate a session you attended.");
        if (CheckFeedback(b) is { } err) return AccessResult<MedAwarenessCampaignDto>.Invalid("invalid_feedback", err);
        p.Rating = b.Rating ?? p.Rating; p.Feedback = Clip(Clean(b.Feedback), 1000) ?? p.Feedback; p.RecordedAt = DateTimeOffset.UtcNow; p.RecordedByEmail = caller.Email;
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedAwarenessCampaignDto>.Ok((await MedicalQueries.AwarenessCampaignItemsAsync(_m, Db.AwarenessCampaigns.AsNoTracking().Where(c => c.Id == campaignId), ct))[0]);
    }

    // ── Complaints & welfare requests ──────────────────────────────────────

    public async Task<AccessResult<MedPage<MedComplaintListItem>>> ComplaintsAsync(AccessContext caller, Guid? factoryId, string? status, string? kind, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedComplaintListItem>>();
        var (p, size) = Paging(page, pageSize);
        var q = InScope(Db.HealthcareComplaints.AsNoTracking(), caller, factoryId);
        if (MedicalRules.Norm(status) is { } st) q = st == "OPEN" ? q.Where(c => c.Status != "RESOLVED" && c.Status != "CLOSED") : q.Where(c => c.Status == st);
        if (MedicalRules.Norm(kind) is { } k) q = q.Where(c => c.Kind == k);
        var days = HistoryWindow.Of(from, to);
        if (days.From is { } since) q = q.Where(x => x.CreatedAt >= since);
        if (days.Before is { } before) q = q.Where(x => x.CreatedAt < before);
        var total = await q.CountAsync(ct);
        var items = await MedicalQueries.ComplaintItemsAsync(_m, q.OrderByDescending(c => c.Priority == "HIGH").ThenByDescending(c => c.EscalationLevel).ThenByDescending(c => c.CreatedAt)
            .Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedComplaintListItem>>.Ok(new MedPage<MedComplaintListItem>(items, p, size, total));
    }

    private async Task<MedComplaintDetail> ComplaintDetailAsync(Guid id, CancellationToken ct)
    {
        var c = await Db.HealthcareComplaints.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var item = (await MedicalQueries.ComplaintItemsAsync(_m, Db.HealthcareComplaints.AsNoTracking().Where(x => x.Id == id), ct))[0];
        var updates = await Db.ComplaintUpdates.AsNoTracking().Where(u => u.ComplaintId == id).OrderBy(u => u.At).ThenBy(u => u.Id)
            .Select(u => new MedComplaintUpdateDto(u.Id, u.At, u.Kind, u.FromStatus, u.ToStatus, u.Note, u.ActorEmail)).ToListAsync(ct);
        return new MedComplaintDetail(item, c.Description, c.SubmittedVia, c.Resolution, c.ResolvedAt, c.FeedbackRating, c.Feedback, c.ClosedAt, updates, c.Version);
    }

    public async Task<AccessResult<MedComplaintDetail>> ComplaintAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var c = await Db.HealthcareComplaints.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is not null && caller.CanAccessFactory(c.FactoryId) ? AccessResult<MedComplaintDetail>.Ok(await ComplaintDetailAsync(id, ct)) : NotFound<MedComplaintDetail>("complaint");
    }

    private void Update(HealthcareComplaint c, AccessContext? caller, string kind, string? from, string? to, string? note) =>
        Db.ComplaintUpdates.Add(new ComplaintUpdate { ComplaintId = c.Id, FactoryId = c.FactoryId, Kind = kind, FromStatus = from, ToStatus = to, Note = Clip(note, 2000),
            ActorEmail = caller?.Email ?? "anonymous" });

    private async Task<(HealthcareComplaint? Complaint, AccessResult<T>? Error)> NewComplaintAsync<T>(AccessContext caller, Guid factoryId, Guid? workerId, bool anonymous, string? kind,
        string? subject, string? description, string? priority, string via, string? traceId, CancellationToken ct)
    {
        var k = MedicalRules.Norm(kind) ?? "SERVICE_COMPLAINT";
        if (!MedicalRules.Is(k, MedicalRules.ComplaintKinds)) return (null, AccessResult<T>.Invalid("invalid_kind", "Choose: complaint about the medical service, medical help, welfare help or feedback."));
        if (Clean(subject) is not { } subj) return (null, AccessResult<T>.Invalid("subject_required", "Write a short subject."));
        if (Clean(description) is not { } desc) return (null, AccessResult<T>.Invalid("description_required", "Describe the problem or request."));
        var prio = MedicalRules.Norm(priority) ?? "NORMAL";
        if (prio is not ("NORMAL" or "HIGH")) return (null, AccessResult<T>.Invalid("invalid_priority", "Priority is normal or high."));
        var c = new HealthcareComplaint
        {
            Reference = await _m.NextReferenceAsync("HC", ct), FactoryId = factoryId, WorkerId = anonymous ? null : workerId, IsAnonymous = anonymous, Kind = k,
            Subject = Clip(subj, 200)!, Description = Clip(desc, 4000)!, Priority = prio, SubmittedVia = via, SubmittedByUserId = anonymous ? null : caller.UserId,
        };
        Db.HealthcareComplaints.Add(c);
        Update(c, anonymous ? null : caller, "SUBMITTED", null, c.Status, null);
        // Anonymous: the audit names no actor and no worker.
        _m.Audit(anonymous ? null : caller, factoryId, "complaint.submitted", "complaint", c.Id, anonymous ? null : workerId, null, c.Status, $"{c.Reference} · {k}", anonymous ? null : traceId);
        await _m.NotifyHoldersAsync(factoryId, Permissions.MedicalComplaintsManage, "medical.complaint", prio == "HIGH" ? "Urgent healthcare request" : "New healthcare complaint or request",
            $"{c.Reference}: {c.Subject}", $"/app/medical/complaints/{c.Id}", "medical_complaint", c.Id, anonymous ? null : caller.UserId, ct);
        return (c, null);
    }

    public async Task<AccessResult<MedComplaintDetail>> CreateComplaintAsync(AccessContext caller, MedComplaintCreate b, string? traceId, CancellationToken ct)
    {
        Guid factoryId;
        var anonymous = b.Anonymous == true;
        if (!anonymous && b.WorkerId is { } wid)
        {
            if (await _m.WorkerAsync(caller, wid, ct) is not { } w) return AccessResult<MedComplaintDetail>.Invalid("worker_not_found", "No such worker in your factory.");
            factoryId = w.FactoryId;
        }
        else if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is { } f) factoryId = f;
        else return NoFactory<MedComplaintDetail>();
        var (c, err) = await NewComplaintAsync<MedComplaintDetail>(caller, factoryId, anonymous ? null : b.WorkerId, anonymous, b.Kind, b.Subject, b.Description, b.Priority, "STAFF", traceId, ct);
        if (c is null) return err!;
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedComplaintDetail>.Created(await ComplaintDetailAsync(c.Id, ct));
    }

    public async Task<AccessResult<MedComplaintDetail>> ActOnComplaintAsync(AccessContext caller, Guid id, MedComplaintAction b, string? traceId, CancellationToken ct)
    {
        var c = await Db.HealthcareComplaints.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null || !caller.CanAccessFactory(c.FactoryId)) return NotFound<MedComplaintDetail>("complaint");
        if (b.ExpectedVersion is { } v && v != c.Version) return Stale<MedComplaintDetail>();
        var action = MedicalRules.Norm(b.Action);
        var note = Clean(b.Note);
        switch (action)
        {
            case "ASSIGN":
            {
                if (c.Status is "RESOLVED" or "CLOSED") return AccessResult<MedComplaintDetail>.Conflict("closed", "Reopen it before assigning.");
                if (b.AssigneeUserId is not { } uid || !(await _m.HoldersAsync(c.FactoryId, Permissions.MedicalComplaintsManage, ct)).Contains(uid))
                    return AccessResult<MedComplaintDetail>.Invalid("invalid_assignee", "Assign to someone who handles healthcare complaints in this factory.");
                var email = await Db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Email).FirstAsync(ct);
                var from = c.Status;
                c.AssignedToUserId = uid; c.AssignedToEmail = email;
                if (c.Status == "SUBMITTED") c.Status = "ASSIGNED";
                Update(c, caller, "ASSIGNED", from, c.Status, $"Assigned to {email}" + (note is null ? "" : $": {note}"));
                _m.Audit(caller, c.FactoryId, "complaint.assigned", "complaint", c.Id, c.WorkerId, from, c.Status, $"{c.Reference} → {email}", traceId);
                if (uid != caller.UserId) _m.Notify(uid, c.FactoryId, "medical.complaint", "Complaint assigned to you", $"{c.Reference}: {c.Subject}", $"/app/medical/complaints/{c.Id}", "medical_complaint", c.Id);
                break;
            }
            case "ESCALATE":
            {
                if (c.Status is "RESOLVED" or "CLOSED") return AccessResult<MedComplaintDetail>.Conflict("closed", "A resolved complaint isn't escalated; reopen it.");
                if (c.EscalationLevel >= 3) return AccessResult<MedComplaintDetail>.Conflict("max_escalation", "Already at the highest escalation level.");
                if (note is null) return AccessResult<MedComplaintDetail>.Invalid("note_required", "Say why it is escalated.");
                c.EscalationLevel += 1; c.Priority = "HIGH";
                Update(c, caller, "ESCALATED", null, null, $"Level {c.EscalationLevel}: {note}");
                _m.Audit(caller, c.FactoryId, "complaint.escalated", "complaint", c.Id, c.WorkerId, null, $"level {c.EscalationLevel}", c.Reference, traceId);
                await _m.NotifyHoldersAsync(c.FactoryId, Permissions.MedicalSettingsManage, "medical.complaint", $"Complaint escalated (level {c.EscalationLevel})",
                    $"{c.Reference}: {c.Subject}", $"/app/medical/complaints/{c.Id}", "medical_complaint", c.Id, caller.UserId, ct, $"esc:{c.Id}:{c.EscalationLevel}");
                break;
            }
            case "STATUS":
            {
                var to = MedicalRules.Norm(b.Status);
                if (to is null || !MedicalRules.CanMoveComplaint(c.Status, to))
                    return AccessResult<MedComplaintDetail>.Conflict("invalid_transition", $"A {c.Status.ToLowerInvariant()} complaint can't become {to?.ToLowerInvariant() ?? "that"}.");
                if (to == "RESOLVED" && Clean(b.Resolution) is null) return AccessResult<MedComplaintDetail>.Invalid("resolution_required", "Write what was done to resolve it.");
                var from = c.Status;
                c.Status = to;
                if (to == "RESOLVED") { c.Resolution = Clip(Clean(b.Resolution), 2000); c.ResolvedAt = DateTimeOffset.UtcNow; }
                if (to == "CLOSED") c.ClosedAt = DateTimeOffset.UtcNow;
                if (from == "RESOLVED" && to == "INVESTIGATING") { c.ResolvedAt = null; }
                Update(c, caller, "STATUS", from, to, note ?? (to == "RESOLVED" ? c.Resolution : null));
                _m.Audit(caller, c.FactoryId, "complaint.status", "complaint", c.Id, c.WorkerId, from, to, c.Reference, traceId);
                if (to == "RESOLVED" && c.SubmittedByUserId is { } sub && sub != caller.UserId)
                    _m.Notify(sub, c.FactoryId, "medical.complaint", "Your request was resolved", $"{c.Reference}: {c.Subject}. Tell us if you are satisfied.", "/app/me/health", "medical_complaint", c.Id);
                break;
            }
            case "NOTE":
                if (note is null) return AccessResult<MedComplaintDetail>.Invalid("note_required", "Write the note.");
                Update(c, caller, "NOTE", null, null, note);
                break;
            default:
                return AccessResult<MedComplaintDetail>.Invalid("invalid_action", "Choose assign, escalate, status or note.");
        }
        c.UpdatedAt = DateTimeOffset.UtcNow;
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedComplaintDetail>(); }
        return AccessResult<MedComplaintDetail>.Ok(await ComplaintDetailAsync(c.Id, ct));
    }

    public async Task<AccessResult<MedComplaintListItem>> SelfComplaintAsync(AccessContext caller, MedSelfComplaint b, string? traceId, CancellationToken ct)
    {
        if (await _m.SelfWorkerAsync(caller, ct) is not { } w) return AccessResult<MedComplaintListItem>.Forbidden("no_worker_profile", "Your account is not linked to a worker profile.");
        var anonymous = b.Anonymous == true;
        var dayAgo = DateTimeOffset.UtcNow.AddDays(-1);
        if (!anonymous && await Db.HealthcareComplaints.CountAsync(c => c.SubmittedByUserId == caller.UserId && c.CreatedAt > dayAgo, ct) >= 5)
            return AccessResult<MedComplaintListItem>.Conflict("too_many", "You have sent 5 requests today. The welfare team will contact you.");
        var (c, err) = await NewComplaintAsync<MedComplaintListItem>(caller, w.FactoryId, w.Id, anonymous, b.Kind, b.Subject, b.Description, null, "SELF", traceId, ct);
        if (c is null) return err!;
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedComplaintListItem>.Created((await MedicalQueries.ComplaintItemsAsync(_m, Db.HealthcareComplaints.AsNoTracking().Where(x => x.Id == c.Id), ct))[0]);
    }

    public async Task<AccessResult<MedComplaintListItem>> SelfComplaintFeedbackAsync(AccessContext caller, Guid id, MedFeedbackWrite b, string? traceId, CancellationToken ct)
    {
        var c = await Db.HealthcareComplaints.FirstOrDefaultAsync(x => x.Id == id && x.SubmittedByUserId == caller.UserId, ct);
        if (c is null) return NotFound<MedComplaintListItem>("complaint");
        if (c.Status is not ("RESOLVED" or "CLOSED")) return AccessResult<MedComplaintListItem>.Conflict("not_resolved", "You can give feedback once it is resolved.");
        if (CheckFeedback(b) is { } err) return AccessResult<MedComplaintListItem>.Invalid("invalid_feedback", err);
        c.FeedbackRating = b.Rating ?? c.FeedbackRating; c.Feedback = Clip(Clean(b.Feedback), 1000) ?? c.Feedback;
        var from = c.Status;
        if (c.Status == "RESOLVED") { c.Status = "CLOSED"; c.ClosedAt = DateTimeOffset.UtcNow; }
        c.UpdatedAt = DateTimeOffset.UtcNow;
        Update(c, caller, "FEEDBACK", from, c.Status, c.Feedback);
        _m.Audit(caller, c.FactoryId, "complaint.feedback", "complaint", c.Id, c.WorkerId, from, c.Status, c.Reference, traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedComplaintListItem>.Ok((await MedicalQueries.ComplaintItemsAsync(_m, Db.HealthcareComplaints.AsNoTracking().Where(x => x.Id == c.Id), ct))[0]);
    }

    // ── Occupational health ────────────────────────────────────────────────

    private async Task<List<MedOccupationalListItem>> OccItemsAsync(IQueryable<OccupationalHealthIncident> q, CancellationToken ct)
    {
        var today = Today;
        var rows = await q.Select(o => new
        {
            O = o,
            Dept = Db.Departments.Where(d => d.Id == o.DepartmentId).Select(d => d.Name).FirstOrDefault(),
            Open = Db.CorrectiveActions.Count(a => a.IncidentId == o.Id && a.Status == "OPEN"),
        }).ToListAsync(ct);
        var map = await _m.WorkersAsync(rows.Select(r => r.O.WorkerId), ct);
        return rows.Select(r => new MedOccupationalListItem(r.O.Id, r.O.Reference, r.O.FactoryId, r.O.WorkerId is { } w ? map.GetValueOrDefault(w) : null, r.O.Kind, r.O.OccurredAt,
            r.O.Location, r.O.LineId, r.Dept, r.O.Severity, r.O.Status, r.O.LostDays, r.Open)).ToList();
    }

    public async Task<AccessResult<MedPage<MedOccupationalListItem>>> OccupationalAsync(AccessContext caller, Guid? factoryId, string? kind, string? status, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedOccupationalListItem>>();
        var (p, size) = Paging(page, pageSize);
        var q = InScope(Db.OccupationalIncidents.AsNoTracking(), caller, factoryId);
        if (MedicalRules.Norm(kind) is { } k) q = q.Where(o => o.Kind == k);
        if (MedicalRules.Norm(status) is { } st) q = st == "OPEN" ? q.Where(o => o.Status != "CLOSED") : q.Where(o => o.Status == st);
        var days = HistoryWindow.Of(from, to);
        if (days.From is { } since) q = q.Where(x => x.OccurredAt >= since);
        if (days.Before is { } before) q = q.Where(x => x.OccurredAt < before);
        var total = await q.CountAsync(ct);
        var items = await OccItemsAsync(q.OrderByDescending(o => o.OccurredAt).Skip((p - 1) * size).Take(size), ct);
        return AccessResult<MedPage<MedOccupationalListItem>>.Ok(new MedPage<MedOccupationalListItem>(items.OrderByDescending(o => o.OccurredAt).ToList(), p, size, total));
    }

    private async Task<MedOccupationalDetail> OccDetailAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var o = await Db.OccupationalIncidents.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var item = (await OccItemsAsync(Db.OccupationalIncidents.AsNoTracking().Where(x => x.Id == id), ct))[0];
        var today = Today;
        var actions = await Db.CorrectiveActions.AsNoTracking().Where(a => a.IncidentId == id).OrderBy(a => a.CreatedAt)
            .Select(a => new MedCorrectiveActionDto(a.Id, a.Action, a.Owner, a.DueDate, a.Status, a.Status == "OPEN" && a.DueDate != null && a.DueDate < today, a.DoneAt, a.DoneByEmail, a.CreatedByEmail, a.Version))
            .ToListAsync(ct);
        var emRef = o.EmergencyId is { } e ? await Db.EmergencyIncidents.AsNoTracking().Where(x => x.Id == e).Select(x => x.Reference).FirstOrDefaultAsync(ct) : null;
        // The visit reference only for clinical readers (the visit itself is a clinical record).
        var visitRef = o.VisitId is { } v && caller.Has(Permissions.MedicalRecordsView)
            ? await Db.MedicalVisits.AsNoTracking().Where(x => x.Id == v).Select(x => x.Reference).FirstOrDefaultAsync(ct) : null;
        var docs = await MedicalQueries.DocumentItemsAsync(_m, caller, Db.MedicalDocuments.AsNoTracking().Where(d => d.SourceType == "OCCUPATIONAL" && d.SourceId == id), ct);
        return new MedOccupationalDetail(item, o.DepartmentId, o.Description, o.BodyPart, o.ExposureLevel, o.ExposureUnit, o.RootCause, o.EmergencyId, emRef,
            visitRef is null ? null : o.VisitId, visitRef, o.ReportedByEmail, o.ClosedAt, actions, docs, o.Version);
    }

    public async Task<AccessResult<MedOccupationalDetail>> OccupationalIncidentAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var o = await Db.OccupationalIncidents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return o is not null && caller.CanAccessFactory(o.FactoryId) ? AccessResult<MedOccupationalDetail>.Ok(await OccDetailAsync(caller, id, ct)) : NotFound<MedOccupationalDetail>("incident");
    }

    public async Task<AccessResult<MedOccupationalDetail>> SaveOccupationalAsync(AccessContext caller, Guid? id, MedOccupationalWrite b, string? traceId, CancellationToken ct)
    {
        OccupationalHealthIncident o;
        if (id is { } oid)
        {
            var found = await Db.OccupationalIncidents.FirstOrDefaultAsync(x => x.Id == oid, ct);
            if (found is null || !caller.CanAccessFactory(found.FactoryId)) return NotFound<MedOccupationalDetail>("incident");
            if (b.ExpectedVersion is { } v && v != found.Version) return Stale<MedOccupationalDetail>();
            o = found;
        }
        else
        {
            Guid factoryId;
            if (b.WorkerId is { } wid)
            {
                if (await _m.WorkerAsync(caller, wid, ct) is not { } w) return AccessResult<MedOccupationalDetail>.Invalid("worker_not_found", "No such worker in your factory.");
                factoryId = w.FactoryId;
                o = new OccupationalHealthIncident { FactoryId = factoryId, WorkerId = w.Id, LineId = w.LineId, DepartmentId = w.DepartmentId };
            }
            else if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is { } f) o = new OccupationalHealthIncident { FactoryId = f };
            else return NoFactory<MedOccupationalDetail>();
            o.Reference = await _m.NextReferenceAsync("OH", ct);
            o.ReportedByEmail = caller.Email;
        }
        var kind = MedicalRules.Norm(b.Kind) ?? (id is null ? null : o.Kind);
        if (!MedicalRules.Is(kind, MedicalRules.OccupationalKinds)) return AccessResult<MedOccupationalDetail>.Invalid("invalid_kind", "Choose the kind of incident.");
        o.Kind = kind!;
        var sev = MedicalRules.Norm(b.Severity) ?? (id is null ? null : o.Severity);
        if (!MedicalRules.Is(sev, MedicalRules.OccupationalSeverities)) return AccessResult<MedOccupationalDetail>.Invalid("invalid_severity", "Severity is minor, moderate or severe.");
        o.Severity = sev!;
        if (Clean(b.Description) is { } desc) o.Description = Clip(desc, 4000)!;
        else if (id is null) return AccessResult<MedOccupationalDetail>.Invalid("description_required", "Describe what happened.");
        if (b.OccurredAt is { } at)
        {
            if (at > DateTimeOffset.UtcNow.AddMinutes(5)) return AccessResult<MedOccupationalDetail>.Invalid("in_future", "The time can't be in the future.");
            o.OccurredAt = at;
        }
        else if (id is null) o.OccurredAt = DateTimeOffset.UtcNow;
        if (b.LostDays is { } lost && (lost < 0 || lost > 365)) return AccessResult<MedOccupationalDetail>.Invalid("invalid_lost_days", "Days lost must be 0–365.");
        if (b.LineId is not null)
        {
            var line = Clean(b.LineId);
            if (line is not null && !await Db.ProductionLines.AnyAsync(l => l.Id == line && l.FactoryId == o.FactoryId, ct)) return AccessResult<MedOccupationalDetail>.Invalid("invalid_line", "That line isn't in this factory.");
            o.LineId = line;
        }
        if (b.DepartmentId is { } dept)
        {
            if (!await Db.Departments.AnyAsync(d => d.Id == dept && d.FactoryId == o.FactoryId, ct)) return AccessResult<MedOccupationalDetail>.Invalid("invalid_department", "That department isn't in this factory.");
            o.DepartmentId = dept;
        }
        if (b.EmergencyId is { } em)
        {
            if (!await Db.EmergencyIncidents.AnyAsync(e => e.Id == em && e.FactoryId == o.FactoryId, ct)) return AccessResult<MedOccupationalDetail>.Invalid("invalid_emergency", "No such emergency in this factory.");
            o.EmergencyId = em;
        }
        if (b.VisitId is { } vid)
        {
            if (!await Db.MedicalVisits.AnyAsync(x => x.Id == vid && x.FactoryId == o.FactoryId, ct)) return AccessResult<MedOccupationalDetail>.Invalid("invalid_visit", "No such visit in this factory.");
            o.VisitId = vid;
        }
        if (b.Location is not null) o.Location = Clip(Clean(b.Location), 200);
        if (b.BodyPart is not null) o.BodyPart = Clip(Clean(b.BodyPart), 80);
        if (b.LostDays is not null) o.LostDays = b.LostDays;
        if (b.ExposureLevel is not null) o.ExposureLevel = b.ExposureLevel;
        if (b.ExposureUnit is not null) o.ExposureUnit = Clip(Clean(b.ExposureUnit), 24);
        if (b.RootCause is not null) o.RootCause = Clip(Clean(b.RootCause), 2000);
        var from = id is null ? null : o.Status;
        if (MedicalRules.Norm(b.Status) is { } st && st != o.Status)
        {
            if (!MedicalRules.CanMoveOccupational(o.Status, st)) return AccessResult<MedOccupationalDetail>.Conflict("invalid_transition", $"An incident can't go from {H(o.Status)} to {H(st)}.");
            if (st == "CLOSED")
            {
                if (o.Kind != "NEAR_MISS" && Clean(o.RootCause) is null) return AccessResult<MedOccupationalDetail>.Invalid("root_cause_required", "Record the root cause before closing.");
                if (id is { } existing && await Db.CorrectiveActions.AnyAsync(a => a.IncidentId == existing && a.Status == "OPEN", ct))
                    return AccessResult<MedOccupationalDetail>.Conflict("open_actions", "Complete the open corrective actions before closing.");
                o.ClosedAt = DateTimeOffset.UtcNow;
            }
            else o.ClosedAt = null;
            o.Status = st;
        }
        o.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null)
        {
            Db.OccupationalIncidents.Add(o);
            if (o.Severity == "SEVERE")
                await _m.NotifyHoldersAsync(o.FactoryId, Permissions.MedicalOccupationalManage, "medical.occupational", "Severe workplace incident",
                    $"{o.Reference}: {H(o.Kind)} at {o.Location ?? o.LineId ?? "the factory"}.", $"/app/medical/occupational/{o.Id}", "medical_occupational", o.Id, caller.UserId, ct);
        }
        _m.Audit(caller, o.FactoryId, id is null ? "occupational.reported" : (from != o.Status ? "occupational.status" : "occupational.updated"), "occupational", o.Id, o.WorkerId,
            from, o.Status, $"{o.Reference} · {o.Kind}", traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedOccupationalDetail>(); }
        var d = await OccDetailAsync(caller, o.Id, ct);
        return id is null ? AccessResult<MedOccupationalDetail>.Created(d) : AccessResult<MedOccupationalDetail>.Ok(d);
    }

    private static string H(string v) => v.Replace('_', ' ').ToLowerInvariant();

    public async Task<AccessResult<MedOccupationalDetail>> AddCorrectiveActionAsync(AccessContext caller, Guid id, MedCorrectiveActionWrite b, string? traceId, CancellationToken ct)
    {
        var o = await Db.OccupationalIncidents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null || !caller.CanAccessFactory(o.FactoryId)) return NotFound<MedOccupationalDetail>("incident");
        if (o.Status == "CLOSED") return AccessResult<MedOccupationalDetail>.Conflict("closed", "Reopen the incident (investigating) to add actions.");
        if (Clean(b.Action) is not { } text) return AccessResult<MedOccupationalDetail>.Invalid("action_required", "Describe the corrective action.");
        if (b.DueDate is { } due && due < Today) return AccessResult<MedOccupationalDetail>.Invalid("in_past", "The due date can't be in the past.");
        var a = new OccupationalCorrectiveAction { IncidentId = o.Id, FactoryId = o.FactoryId, Action = Clip(text, 1000)!, Owner = Clip(Clean(b.Owner), 160), DueDate = b.DueDate, CreatedByEmail = caller.Email };
        Db.CorrectiveActions.Add(a);
        if (o.Status is "REPORTED" or "INVESTIGATING") { _m.Audit(caller, o.FactoryId, "occupational.status", "occupational", o.Id, o.WorkerId, o.Status, "ACTION_PLANNED", o.Reference, traceId); o.Status = "ACTION_PLANNED"; }
        o.UpdatedAt = DateTimeOffset.UtcNow;
        _m.Audit(caller, o.FactoryId, "occupational.action_added", "occupational", o.Id, o.WorkerId, null, "OPEN", Clip(text, 120), traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedOccupationalDetail>.Ok(await OccDetailAsync(caller, o.Id, ct));
    }

    public async Task<AccessResult<MedOccupationalDetail>> CompleteCorrectiveActionAsync(AccessContext caller, Guid actionId, string? traceId, CancellationToken ct)
    {
        var a = await Db.CorrectiveActions.FirstOrDefaultAsync(x => x.Id == actionId, ct);
        if (a is null || !caller.CanAccessFactory(a.FactoryId)) return NotFound<MedOccupationalDetail>("corrective action");
        if (a.Status == "DONE") return AccessResult<MedOccupationalDetail>.Conflict("already_done", "Already done.");
        a.Status = "DONE"; a.DoneAt = DateTimeOffset.UtcNow; a.DoneByEmail = caller.Email;
        _m.Audit(caller, a.FactoryId, "occupational.action_done", "occupational", a.IncidentId, null, "OPEN", "DONE", Clip(a.Action, 120), traceId);
        await Db.SaveChangesAsync(ct);
        return AccessResult<MedOccupationalDetail>.Ok(await OccDetailAsync(caller, a.IncidentId, ct));
    }

    public async Task<AccessResult<MedOccupationalTrends>> OccupationalTrendsAsync(AccessContext caller, Guid? factoryId, int months, CancellationToken ct)
    {
        if (await _m.ViewFactoryAsync(caller, factoryId, ct) is not { } f) return NoFactory<MedOccupationalTrends>();
        months = Math.Clamp(months, 1, 24);
        var first = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-(months - 1));
        var start = DayStart(first);
        var rows = await Db.OccupationalIncidents.AsNoTracking().Where(o => o.FactoryId == f && o.OccurredAt >= start)
            .Select(o => new { o.OccurredAt, o.Kind, o.Severity, o.LostDays, Dept = Db.Departments.Where(d => d.Id == o.DepartmentId).Select(d => d.Name).FirstOrDefault() })
            .ToListAsync(ct);
        var byMonth = rows.GroupBy(r => (Month: LocalDate(r.OccurredAt).ToString("yyyy-MM"), r.Kind)).Select(g => new MedTrendRow(g.Key.Month, g.Key.Kind, g.Count()))
            .Where(r => r.Count >= MedicalRules.SuppressBelow).OrderBy(r => r.Period).ThenBy(r => r.Key).ToList();
        var byDept = MedicalRules.Suppress(rows.GroupBy(r => r.Dept ?? "Unassigned").Select(g => (g.Key, g.Count()))).Select(x => new MedTrendRow("all", x.Key, x.Count)).ToList();
        var bySev = MedicalRules.Suppress(rows.GroupBy(r => r.Severity).Select(g => (g.Key, g.Count()))).Select(x => new MedTrendRow("all", x.Key, x.Count)).ToList();
        var today = Today;
        var open = await Db.CorrectiveActions.AsNoTracking().CountAsync(a => a.FactoryId == f && a.Status == "OPEN", ct);
        var overdue = await Db.CorrectiveActions.AsNoTracking().CountAsync(a => a.FactoryId == f && a.Status == "OPEN" && a.DueDate != null && a.DueDate < today, ct);
        return AccessResult<MedOccupationalTrends>.Ok(new MedOccupationalTrends(byMonth, byDept, bySev, rows.Sum(r => r.LostDays ?? 0), open, overdue, MedicalRules.SuppressBelow));
    }
}
