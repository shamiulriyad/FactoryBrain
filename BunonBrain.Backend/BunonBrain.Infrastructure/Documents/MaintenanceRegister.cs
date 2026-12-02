using System.Globalization;
using System.Text.Json.Nodes;
using BunonBrain.Application.Documents;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Documents;

/// <summary>
/// The factory's machine maintenance, from approved documents only:
/// <c>maintenance.pm_plan</c> gives the preventive tasks (a newer plan replaces
/// an older one task by task) and <c>maintenance.record</c> the work done. A
/// task's last done date is the later of the plan's "last done" and the latest
/// approved preventive record of that machine for that task (a record without a
/// task counts for every task of the machine). Nothing is assumed: a task never
/// done is due from the day its plan starts.
/// </summary>
public static class MaintenanceRegister
{
    public const string PlanType = "maintenance.pm_plan";
    public const string RecordType = "maintenance.record";

    public sealed record PmEntry(Guid PlanId, string PlanReference, string MachineCode, string? MachineType, string Task, string Frequency,
        DateOnly? LastDone, DateOnly NextDue, int DaysLeft, string Status);

    public sealed record Work(string Reference, JsonObject Data, DateOnly Date);

    /// <summary>The current content of approved (or archived after approval) documents of a type.</summary>
    internal static async Task<List<(Guid Id, string Reference, JsonObject Data)>> ApprovedAsync(BunonBrainDbContext db, Guid factoryId, string typeCode, CancellationToken ct)
    {
        var rows = await (from x in db.FactoryDocuments.AsNoTracking()
                          join v in db.FactoryDocumentVersions.AsNoTracking() on new { Id = x.Id, N = x.CurrentVersion } equals new { Id = v.DocumentId, N = v.Number }
                          where x.FactoryId == factoryId && x.TypeCode == typeCode
                                && (x.Status == DocumentStatuses.Approved || (x.Status == DocumentStatuses.Archived && x.DecidedAt != null))
                          select new { x.Id, x.Reference, v.DataJson }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.Reference, DocJson.Parse(r.DataJson))).ToList();
    }

    /// <summary>Approved maintenance work done on or before <paramref name="to"/> (and on or after <paramref name="from"/> when given).</summary>
    public static async Task<List<Work>> WorkAsync(BunonBrainDbContext db, Guid factoryId, DateOnly? from, DateOnly to, CancellationToken ct) =>
        (await ApprovedAsync(db, factoryId, RecordType, ct))
            .Select(r => (r.Reference, r.Data, Date: DocJson.Date(r.Data["maintenanceDate"])))
            .Where(r => r.Date is { } dt && dt <= to && (from is null || dt >= from))
            .Select(r => new Work(r.Reference, r.Data, r.Date!.Value)).ToList();

    /// <summary>Every preventive task in force on <paramref name="asOf"/>, with its next due date; overdue first.</summary>
    public static async Task<List<PmEntry>> CurrentAsync(BunonBrainDbContext db, Guid factoryId, DateOnly asOf, CancellationToken ct)
    {
        var plans = (await ApprovedAsync(db, factoryId, PlanType, ct))
            .Select(p => (p.Id, p.Reference, p.Data, From: DocJson.Date(p.Data["effectiveFrom"])))
            .Where(p => p.From is { } f && f <= asOf)
            .OrderBy(p => p.From).ThenBy(p => p.Reference, StringComparer.Ordinal).ToList();
        // A newer plan replaces the same machine + task of an older one.
        var tasks = new Dictionary<string, (Guid PlanId, string Plan, DateOnly From, JsonObject Row)>(StringComparer.Ordinal);
        foreach (var p in plans)
            foreach (var row in DocJson.Rows(p.Data, "tasks").OfType<JsonObject>())
                if (DocJson.Str(row["machineCode"]) is { } m && DocJson.Str(row["task"]) is { } t)
                    tasks[MaintenancePlan.TaskKey(m, t)] = (p.Id, p.Reference, p.From!.Value, row);
        if (tasks.Count == 0) return new List<PmEntry>();

        var preventive = (await WorkAsync(db, factoryId, null, asOf, ct)).Where(w => DocJson.Str(w.Data["maintenanceType"]) == "PREVENTIVE").ToList();
        var result = new List<PmEntry>();
        foreach (var (key, t) in tasks)
        {
            var machine = DocJson.Str(t.Row["machineCode"])!;
            var task = DocJson.Str(t.Row["task"])!;
            var frequency = DocJson.Str(t.Row["frequency"]) ?? "";
            var last = DocJson.Date(t.Row["lastDoneOn"]);
            foreach (var w in preventive)
            {
                if (!string.Equals(DocJson.Str(w.Data["machineCode"]), machine, StringComparison.OrdinalIgnoreCase)) continue;
                var doneTask = DocJson.Str(w.Data["pmTask"]);
                if (doneTask is not null && MaintenancePlan.TaskKey(machine, doneTask) != key) continue;
                if (last is null || w.Date > last) last = w.Date;
            }
            if ((last is { } l ? MaintenancePlan.NextDue(l, frequency) : t.From) is not { } due) continue; // unknown frequency
            var left = due.DayNumber - asOf.DayNumber;
            result.Add(new PmEntry(t.PlanId, t.Plan, machine, DocJson.Str(t.Row["machineType"]), task, frequency, last, due, left, MaintenancePlan.StatusOf(left)));
        }
        return result.OrderBy(e => e.NextDue).ThenBy(e => e.MachineCode, StringComparer.Ordinal).ThenBy(e => e.Task, StringComparer.Ordinal).ToList();
    }

    /// <summary>The reminder a task is due for: "due" within a week, "overdue" after the due date; null otherwise.</summary>
    public static string? ReminderStep(int daysLeft) => daysLeft < 0 ? "overdue" : daysLeft <= MaintenancePlan.DueSoonDays ? "due" : null;

    public static JsonObject Row(PmEntry e) => new()
    {
        ["machine"] = e.MachineCode, ["task"] = e.Task, ["frequency"] = e.Frequency, ["lastDone"] = e.LastDone?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["nextDue"] = e.NextDue.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["daysLeft"] = e.DaysLeft, ["status"] = e.Status, ["plan"] = e.PlanReference,
    };
}
