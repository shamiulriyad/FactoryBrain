using System.Globalization;
using BunonBrain.Application.Access;
using BunonBrain.Application.Abstractions;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Dtos.Agents;
using BunonBrain.Application.Planning;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Services;

/// <summary>
/// The readings of the department agents (merchandising, planning, store,
/// quality, workforce), each from one company's own records. Like the floor
/// readings, only items that need attention are kept, most urgent first, and
/// each slice is capped. Nothing is written. Workforce readings are counts per
/// line only: no worker is named.
/// </summary>
internal static class AgentDepartmentReadings
{
    public const string Merch = "merch";
    public const string Planning = "planning";
    public const string Stock = "stock";
    public const string Quality = "quality";
    public const string Workforce = "workforce";

    /// <summary>The department slices, in the order they are read.</summary>
    public static readonly IReadOnlyList<string> All = new[] { Merch, Planning, Stock, Quality, Workforce };

    /// <summary>How far ahead the merchandising and planning readings look.</summary>
    public const int LookAheadDays = 14;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The factory-local date (Asia/Dhaka): due dates are factory days.</summary>
    public static DateOnly Today()
    {
        var tz = AttendanceRules.ResolveTimeZone(AttendanceRules.DefaultTimeZone) ?? TimeZoneInfo.Utc;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
    }

    private static string Days(int n) => n == 1 ? "1 day" : $"{n} days";
    private static string Num(decimal v) => v.ToString("0.##", Inv);

    // ── Merchandising: buyer orders, their milestones (TNA), documents and conflicts ──

    public static async Task ReadMerchAsync(BunonBrainDbContext db, Guid factoryId, int max, List<AgentReading> into, CancellationToken ct)
    {
        const string src = "Merchandising orders";
        var today = Today();
        var horizon = today.AddDays(LookAheadDays);
        var orders = await db.MerchOrders.AsNoTracking()
            .Where(o => o.FactoryId == factoryId && o.Status == MerchOrderStatus.Active)
            .Select(o => new { o.Id, o.Reference, o.Buyer, o.BuyerOrderNumber, o.DeliveryDate, o.ProductionOrderId, o.RequiredDocumentTypes })
            .ToListAsync(ct);
        if (orders.Count == 0) return;
        var ids = orders.Select(o => o.Id).ToList();

        var milestones = await db.MerchMilestones.AsNoTracking()
            .Where(m => ids.Contains(m.OrderId) && m.Status == MerchMilestoneStatus.Pending && m.DueDate <= horizon)
            .Select(m => new { m.OrderId, m.Name, m.DueDate }).ToListAsync(ct);
        var conflicts = await db.MerchConflicts.AsNoTracking()
            .Where(c => ids.Contains(c.OrderId) && c.Status == MerchConflictStatus.Open)
            .Select(c => new { c.OrderId, c.FieldKey }).ToListAsync(ct);
        var docTypes = await db.MerchDocuments.AsNoTracking()
            .Where(d => ids.Contains(d.OrderId) && d.CurrentVersionId != null)
            .Select(d => new { d.OrderId, d.Type }).ToListAsync(ct);

        var items = new List<(int Urgency, AgentReading Reading)>();
        foreach (var o in orders)
        {
            var label = $"Order {o.Reference} ({o.Buyer} PO {o.BuyerOrderNumber})";
            var problems = new List<string>();
            int urgency = int.MaxValue;

            var late = milestones.Where(m => m.OrderId == o.Id && m.DueDate < today).OrderBy(m => m.DueDate).ToList();
            if (late.Count > 0)
            {
                var worst = today.DayNumber - late[0].DueDate.DayNumber;
                problems.Add($"{late.Count} milestone(s) overdue: " + string.Join(", ", late.Take(3).Select(m => $"{m.Name} (due {m.DueDate:yyyy-MM-dd}, {Days(today.DayNumber - m.DueDate.DayNumber)} late)")));
                urgency = Math.Min(urgency, -worst);
            }
            var soon = milestones.Where(m => m.OrderId == o.Id && m.DueDate >= today).OrderBy(m => m.DueDate).ToList();
            if (soon.Count > 0)
            {
                problems.Add("coming up: " + string.Join(", ", soon.Take(3).Select(m => $"{m.Name} in {Days(m.DueDate.DayNumber - today.DayNumber)}")));
                urgency = Math.Min(urgency, soon[0].DueDate.DayNumber - today.DayNumber);
            }
            if (o.DeliveryDate is { } ship)
            {
                var left = ship.DayNumber - today.DayNumber;
                if (left < 0) { problems.Add($"delivery date {ship:yyyy-MM-dd} passed {Days(-left)} ago and the order is still active"); urgency = Math.Min(urgency, left); }
                else if (left <= LookAheadDays && o.ProductionOrderId is null) { problems.Add($"ships in {Days(left)} ({ship:yyyy-MM-dd}) but is not linked to a production order"); urgency = Math.Min(urgency, left); }
            }
            var open = conflicts.Where(c => c.OrderId == o.Id).Select(c => c.FieldKey).Distinct().ToList();
            if (open.Count > 0)
            {
                problems.Add($"{open.Count} open document conflict(s) on: {string.Join(", ", open.Take(4))}");
                urgency = Math.Min(urgency, LookAheadDays);
            }
            var have = docTypes.Where(d => d.OrderId == o.Id).Select(d => Wire(d.Type)).ToHashSet();
            var missing = o.RequiredDocumentTypes.Where(t => !have.Contains(t)).ToList();
            if (missing.Count > 0)
            {
                problems.Add($"missing required document(s): {string.Join(", ", missing.Select(t => t.Replace('_', ' ')))}");
                urgency = Math.Min(urgency, LookAheadDays + 1);
            }
            if (problems.Count == 0) continue;
            var delivery = o.DeliveryDate is { } d2 ? $"; delivery {d2:yyyy-MM-dd}" : "";
            items.Add((urgency, new AgentReading(Merch, label, string.Join("; ", problems) + delivery, src)));
        }
        into.AddRange(items.OrderBy(i => i.Urgency).Take(max).Select(i => i.Reading));
    }

    private static string Wire(MerchDocumentType t) => t switch
    {
        MerchDocumentType.PurchaseOrder => "purchase_order",
        MerchDocumentType.TechPack => "tech_pack",
        MerchDocumentType.MeasurementSheet => "measurement_sheet",
        MerchDocumentType.BuyerInstruction => "buyer_instruction",
        _ => "other"
    };

    // ── Planning: production orders, their line allocations and capacity ──

    public static async Task ReadPlanningAsync(BunonBrainDbContext db, AccessContext caller, Guid factoryId, int max, List<AgentReading> into, CancellationToken ct)
    {
        const string src = "Production orders and line allocations";
        var today = Today();
        var horizon = today.AddDays(LookAheadDays);
        var live = new[] { ProductionOrderStatus.Draft, ProductionOrderStatus.Planned, ProductionOrderStatus.InProgress, ProductionOrderStatus.OnHold };
        var orders = await db.ProductionOrders.AsNoTracking()
            .Where(o => o.FactoryId == factoryId && live.Contains(o.Status) && o.DueDate <= horizon)
            .OrderBy(o => o.DueDate).Take(200)
            .Select(o => new { o.Id, o.OrderNumber, o.Buyer, o.Quantity, o.DueDate, o.Status, o.StatusReason })
            .ToListAsync(ct);
        var ids = orders.Select(o => o.Id).ToList();
        var allocated = await db.ProductionAllocations.AsNoTracking()
            .Where(a => ids.Contains(a.OrderId) && a.Status != AllocationStatuses.Cancelled)
            .GroupBy(a => a.OrderId).Select(g => new { OrderId = g.Key, Qty = g.Sum(a => a.Quantity), LastEnd = g.Max(a => a.PlannedEnd) })
            .ToListAsync(ct);

        var items = new List<(int Urgency, AgentReading Reading)>();
        foreach (var o in orders)
        {
            var left = o.DueDate.DayNumber - today.DayNumber;
            var a = allocated.FirstOrDefault(x => x.OrderId == o.Id);
            var problems = new List<string>();
            if (left < 0) problems.Add($"due {o.DueDate:yyyy-MM-dd} passed {Days(-left)} ago, status {o.Status}");
            if (o.Status == ProductionOrderStatus.OnHold)
                problems.Add($"on hold{(string.IsNullOrWhiteSpace(o.StatusReason) ? "" : $" ({o.StatusReason})")} with {Days(Math.Max(left, 0))} to the due date");
            var onLines = a?.Qty ?? 0;
            if (onLines < o.Quantity && o.Status != ProductionOrderStatus.OnHold)
                problems.Add(onLines == 0
                    ? $"none of the {o.Quantity} pcs is on a line yet"
                    : $"only {onLines} of {o.Quantity} pcs are on a line ({o.Quantity - onLines} pcs unplanned)");
            if (a is not null && a.LastEnd > o.DueDate)
                problems.Add($"line plan ends {a.LastEnd:yyyy-MM-dd}, {Days(a.LastEnd.DayNumber - o.DueDate.DayNumber)} after the due date");
            if (problems.Count == 0) continue;
            var label = $"Order {o.OrderNumber}{(string.IsNullOrWhiteSpace(o.Buyer) ? "" : $" ({o.Buyer})")}";
            items.Add((left, new AgentReading(Planning, label, $"due {o.DueDate:yyyy-MM-dd} (in {Days(Math.Max(left, 0))}): " + string.Join("; ", problems), src)));
        }

        // Lines booked past their capacity on allocations still to run.
        var lineIds = ProductionScope.LineIds(db, caller, factoryId);
        var over = await db.ProductionAllocations.AsNoTracking()
            .Where(a => a.FactoryId == factoryId && a.OverAllocated && a.PlannedEnd >= today
                        && (a.Status == AllocationStatuses.Planned || a.Status == AllocationStatuses.Active) && lineIds.Contains(a.LineId))
            .GroupBy(a => a.LineId)
            .Select(g => new { LineId = g.Key, Count = g.Count(), Qty = g.Sum(a => a.Quantity), From = g.Min(a => a.PlannedStart), To = g.Max(a => a.PlannedEnd) })
            .ToListAsync(ct);
        if (over.Count > 0)
        {
            var names = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
            foreach (var l in over)
                items.Add((Math.Max(l.From.DayNumber - today.DayNumber, 0), new AgentReading(Planning, $"{names.GetValueOrDefault(l.LineId, l.LineId)} over capacity",
                    $"{l.Count} allocation(s), {l.Qty} pcs booked beyond the line's capacity between {l.From:yyyy-MM-dd} and {l.To:yyyy-MM-dd}", "Line capacity")));
        }
        into.AddRange(items.OrderBy(i => i.Urgency).Take(max).Select(i => i.Reading));
    }

    // ── Store: stock on hand against reorder level and recent issues ──

    public static async Task ReadStockAsync(BunonBrainDbContext db, Guid factoryId, int max, List<AgentReading> into, CancellationToken ct)
    {
        const string src = "Store stock (receipts and issues)";
        var items = await db.InventoryItems.AsNoTracking()
            .Where(i => i.FactoryId == factoryId && i.IsActive)
            .Select(i => new { i.Id, i.Code, i.Name, i.Unit, i.ReorderLevel }).ToListAsync(ct);
        if (items.Count == 0) return;
        var ids = items.Select(i => i.Id).ToList();
        var since = Today().AddDays(-(AgentRunService.ReadingDays - 1));
        var sums = await db.StockMovements.AsNoTracking().Where(m => m.FactoryId == factoryId && ids.Contains(m.ItemId))
            .GroupBy(m => m.ItemId)
            .Select(g => new
            {
                ItemId = g.Key,
                Received = g.Where(m => m.Kind == "RECEIPT").Sum(m => m.Quantity),
                Issued = g.Where(m => m.Kind == "ISSUE").Sum(m => m.Quantity),
                RecentIssued = g.Where(m => m.Kind == "ISSUE" && m.MovementDate >= since).Sum(m => m.Quantity)
            }).ToListAsync(ct);

        var flagged = new List<(decimal Cover, AgentReading Reading)>();
        foreach (var i in items)
        {
            var s = sums.FirstOrDefault(x => x.ItemId == i.Id);
            if (s is null) continue; // never received or issued: nothing to judge
            var onHand = s.Received - s.Issued;
            var perDay = s.RecentIssued / AgentRunService.ReadingDays;
            var below = i.ReorderLevel is { } r && onHand <= r;
            var cover = perDay > 0 ? onHand / perDay : (decimal?)null;
            var runningOut = cover is { } c && c <= AgentRunService.ReadingDays;
            if (!below && onHand > 0 && !runningOut) continue;
            var parts = new List<string> { onHand <= 0 ? $"out of stock ({Num(onHand)} {i.Unit})" : $"on hand {Num(onHand)} {i.Unit}" };
            if (i.ReorderLevel is { } lvl) parts.Add($"reorder level {Num(lvl)}{(below ? " (at or below)" : "")}");
            parts.Add($"issued {Num(s.RecentIssued)} in the last {AgentRunService.ReadingDays} days");
            if (cover is { } days && onHand > 0) parts.Add($"about {Num(Math.Floor(days))} day(s) of stock left at that rate");
            flagged.Add((onHand <= 0 ? -1 : cover ?? 999, new AgentReading(Stock, $"Item {i.Code} ({i.Name})", string.Join(", ", parts), src)));
        }
        into.AddRange(flagged.OrderBy(f => f.Cover).Take(max).Select(f => f.Reading));
    }

    // ── Quality: inspections, their outcomes and the defects found ──

    public static async Task ReadQualityAsync(BunonBrainDbContext db, AccessContext caller, Guid factoryId, int max, List<AgentReading> into, CancellationToken ct)
    {
        const string src = "QC inspections";
        var since = DateTime.UtcNow.Date.AddDays(-(AgentRunService.ReadingDays - 1));
        var lineIds = ProductionScope.LineIds(db, caller, factoryId);
        var inspections = await db.QcInspections.AsNoTracking()
            .Where(q => q.FactoryId == factoryId && q.CreatedAt >= since && (q.LineId == null || lineIds.Contains(q.LineId)))
            .Select(q => new { q.Id, q.LineId, q.Status, q.Outcome }).ToListAsync(ct);
        if (inspections.Count == 0) return;
        var ids = inspections.Select(q => q.Id).ToList();
        var findings = await db.QcInspectionFindings.AsNoTracking()
            .Where(f => ids.Contains(f.InspectionId) && f.Decision != QcFindingDecision.Rejected)
            .Select(f => new { f.InspectionId, Category = f.CorrectedCategoryCode ?? f.CategoryCode ?? f.RawLabel, Severity = f.CorrectedSeverity ?? f.Severity })
            .ToListAsync(ct);
        var names = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        string LineName(string? id) => id is null ? "No line given" : names.GetValueOrDefault(id, id);
        var lineOf = inspections.ToDictionary(q => q.Id, q => q.LineId);

        var readings = new List<(double Rank, AgentReading Reading)>();
        foreach (var g in inspections.GroupBy(q => q.LineId))
        {
            int n = g.Count(), rework = g.Count(q => q.Outcome == QcInspectionOutcome.Rework), reject = g.Count(q => q.Outcome == QcInspectionOutcome.Reject);
            var waiting = g.Count(q => q.Status == QcInspectionStatus.Completed); // analysed, not yet reviewed
            var serious = findings.Count(f => lineOf[f.InspectionId] == g.Key && f.Severity != QcDefectSeverity.Minor);
            if (rework + reject + waiting + serious == 0) continue;
            var failRate = n == 0 ? 0 : (rework + reject) * 100.0 / n;
            readings.Add((-failRate - serious, new AgentReading(Quality, LineName(g.Key),
                string.Create(Inv, $"{n} inspection(s): {reject} reject, {rework} rework ({failRate:0.#}% not passed), {serious} major/critical defect(s), {waiting} waiting for review"), src)));
        }
        foreach (var c in findings.Where(f => !string.IsNullOrWhiteSpace(f.Category)).GroupBy(f => f.Category!)
                                  .OrderByDescending(g => g.Count()).Take(3))
        {
            var worstLine = c.GroupBy(f => lineOf[f.InspectionId]).OrderByDescending(x => x.Count()).First();
            readings.Add((-c.Count(), new AgentReading(Quality, $"Defect {c.Key}",
                $"found {c.Count()} time(s) ({c.Count(f => f.Severity != QcDefectSeverity.Minor)} major/critical), most on {LineName(worstLine.Key)} ({worstLine.Count()})", "QC findings")));
        }
        into.AddRange(readings.OrderBy(r => r.Rank).Take(max).Select(r => r.Reading));
    }

    // ── Workforce: attendance and overtime, as counts per line ──

    public static async Task ReadWorkforceAsync(BunonBrainDbContext db, AccessContext caller, Guid factoryId, int max, List<AgentReading> into, CancellationToken ct)
    {
        const string src = "Attendance and overtime (counts only)";
        var today = Today();
        var since = today.AddDays(-(AgentRunService.ReadingDays - 1));
        var lineIds = ProductionScope.LineIds(db, caller, factoryId);
        var byLine = await db.AttendanceSessions.AsNoTracking()
            .Where(s => s.FactoryId == factoryId && s.WorkDate >= since && s.WorkDate <= today && (s.LineId == null || lineIds.Contains(s.LineId)))
            .GroupBy(s => s.LineId)
            .Select(g => new
            {
                LineId = g.Key,
                Sessions = g.Count(),
                Late = g.Count(s => s.IsLate),
                LateMinutes = g.Sum(s => s.LateMinutes),
                Early = g.Count(s => s.IsEarlyDeparture),
                OverBreak = g.Sum(s => s.OverBreakMinutes),
                Review = g.Count(s => s.NeedsReview || s.Status == SessionStatuses.MissingCheckIn || s.Status == SessionStatuses.MissingCheckOut),
                Beyond = g.Sum(s => s.BeyondShiftMinutes - s.ApprovedOvertimeMinutes)
            }).ToListAsync(ct);
        var waitingOt = await db.OvertimeRequests.AsNoTracking()
            .Where(o => o.FactoryId == factoryId && (o.Status == OvertimeStatuses.Requested || o.Status == OvertimeStatuses.PendingApproval)
                        && (o.LineId == null || lineIds.Contains(o.LineId)))
            .GroupBy(o => o.LineId).Select(g => new { LineId = g.Key, Count = g.Count(), Minutes = g.Sum(o => o.RequestedMinutes) })
            .ToListAsync(ct);
        if (byLine.Count == 0 && waitingOt.Count == 0) return;
        var names = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        string LineName(string? id) => id is null ? "No line assigned" : names.GetValueOrDefault(id, id);

        var readings = new List<(double Rank, AgentReading Reading)>();
        foreach (var l in byLine)
        {
            var ot = waitingOt.FirstOrDefault(o => o.LineId == l.LineId);
            var unapproved = Math.Max(l.Beyond, 0);
            if (l.Late + l.Early + l.Review + (ot?.Count ?? 0) == 0 && l.OverBreak == 0 && unapproved == 0) continue;
            var latePct = l.Sessions == 0 ? 0 : l.Late * 100.0 / l.Sessions;
            var parts = new List<string> { string.Create(Inv, $"{l.Sessions} shift(s) worked, {l.Late} late ({latePct:0.#}%, {l.LateMinutes} min in total), {l.Early} left early") };
            if (l.OverBreak > 0) parts.Add($"{l.OverBreak} min over break");
            if (unapproved > 0) parts.Add($"{unapproved} min worked beyond shift without approved overtime");
            if (l.Review > 0) parts.Add($"{l.Review} record(s) need review (missing check-in/out)");
            if (ot is not null) parts.Add($"{ot.Count} overtime request(s) waiting for approval ({ot.Minutes} min)");
            readings.Add((-latePct - l.Review - unapproved / 60.0, new AgentReading(Workforce, LineName(l.LineId), string.Join(", ", parts), src)));
        }
        foreach (var ot in waitingOt.Where(o => byLine.All(l => l.LineId != o.LineId)))
            readings.Add((-ot.Count, new AgentReading(Workforce, LineName(ot.LineId), $"{ot.Count} overtime request(s) waiting for approval ({ot.Minutes} min)", src)));
        into.AddRange(readings.OrderBy(r => r.Rank).Take(max).Select(r => r.Reading));
    }
}
