using BunonBrain.Application.Attendance;
using BunonBrain.Application.Documents;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Attendance;

/// <summary>
/// Loads the attendance calendar of some factories for a date range: factory holidays and the
/// approved leave of their workers. Leave is recorded as Leave Record documents (<c>hr.leave</c>);
/// one counts when it is approved (or archived after approval) — drafts, submitted, rejected or
/// reopened records don't. The worker is the record's Worker ID in the document's factory.
/// </summary>
public static class AttendanceCalendarLoader
{
    /// <param name="lanes">Optional: the reads of each round then run side by side (from inside a lane only on lanes free at once).</param>
    public static async Task<AttendanceCalendar> LoadAsync(BunonBrainDbContext db, IReadOnlyCollection<Guid> factoryIds, DateOnly from, DateOnly to, CancellationToken ct,
        ReadLanes? lanes = null)
    {
        if (factoryIds.Count == 0 || to < from) return AttendanceCalendar.Empty;
        var ids = factoryIds.ToList();
        // Round 1: the holidays and the approved or archived leave records.
        var first = ReadLanes.Start(lanes, db, ct);
        var holidaysT = first.Run(x => x.FactoryHolidays.AsNoTracking().Where(h => ids.Contains(h.FactoryId) && h.Date >= from && h.Date <= to)
            .Select(h => new HolidayDay(h.FactoryId, h.Date, h.Name, h.Kind)).ToListAsync(ct));
        var docsT = first.Run(x => (from d in x.FactoryDocuments.AsNoTracking()
                                    join v in x.FactoryDocumentVersions.AsNoTracking() on new { Id = d.Id, N = d.CurrentVersion } equals new { Id = v.DocumentId, N = v.Number }
                                    where ids.Contains(d.FactoryId) && d.TypeCode == "hr.leave"
                                          && (d.Status == DocumentStatuses.Approved || d.Status == DocumentStatuses.Archived)
                                          && d.PeriodFrom <= to && d.PeriodTo >= @from
                                    select new { d.Id, d.FactoryId, d.Status, d.Reference, v.DataJson }).ToListAsync(ct));
        await Task.WhenAll(holidaysT, docsT);
        var holidays = holidaysT.Result;
        var docs = docsT.Result;
        if (docs.Count == 0) return new AttendanceCalendar(Array.Empty<ApprovedLeave>(), holidays);

        // Round 2: the last decisions of archived records (one counts only if its last decision was an approval)
        // and the workers named by any record; only the records that count are matched to workers below.
        var archived = docs.Where(d => d.Status == DocumentStatuses.Archived).Select(d => d.Id).ToList();
        var named = docs.Select(d => DocJson.Str(DocJson.Parse(d.DataJson)["workerCode"])?.ToUpperInvariant()).Where(c => c is not null).Select(c => c!).Distinct().ToList();
        var second = ReadLanes.Start(lanes, db, ct);
        var eventsT = archived.Count == 0 ? null : second.Run(x => x.FactoryDocumentEvents.AsNoTracking()
            .Where(e => archived.Contains(e.DocumentId) && (e.Action == "approved" || e.Action == "filed" || e.Action == "rejected" || e.Action == "reopened_for_revision"))
            .Select(e => new { e.DocumentId, e.Id, e.Action }).ToListAsync(ct));
        var workersT = second.Run(x => x.Workers.AsNoTracking().Where(w => ids.Contains(w.FactoryId) && named.Contains(w.WorkerCode.ToUpper()))
            .Select(w => new { w.Id, w.FactoryId, Code = w.WorkerCode.ToUpper() }).ToListAsync(ct));
        if (eventsT is not null) await Task.WhenAll(eventsT, workersT); else await workersT;
        var decisions = eventsT is null ? new Dictionary<Guid, string>()
            : eventsT.Result.GroupBy(e => e.DocumentId).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).First().Action);

        var parsed = docs
            .Where(d => d.Status == DocumentStatuses.Approved || decisions.GetValueOrDefault(d.Id) is "approved" or "filed")
            .Select(d => (Doc: d, Data: DocJson.Parse(d.DataJson)))
            .Select(x => (x.Doc, Code: DocJson.Str(x.Data["workerCode"])?.ToUpperInvariant(), From: DocJson.Date(x.Data["fromDate"]), To: DocJson.Date(x.Data["toDate"]),
                Type: DocJson.Str(x.Data["leaveType"]) ?? "LEAVE"))
            .Where(x => x.Code is not null && x.From is not null && x.To is not null && x.To >= x.From)
            .ToList();
        var workers = workersT.Result;
        var leave = new List<ApprovedLeave>();
        foreach (var x in parsed)
            if (workers.FirstOrDefault(w => w.FactoryId == x.Doc.FactoryId && w.Code == x.Code) is { } w)
                leave.Add(new ApprovedLeave(w.Id, x.From!.Value, x.To!.Value, x.Type, x.Doc.Reference));
        return new AttendanceCalendar(leave, holidays);
    }
}
