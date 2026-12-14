using System.Text.Json.Nodes;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Application.Planning;
using static BunonBrain.Application.ExcelAi.Skills.SkillValues;

namespace BunonBrain.Application.ExcelAi.Skills;

/// <summary>
/// A line as the allocator sees it. <see cref="Days"/>: every date of the window with its productive minutes for capacity
/// (0 on weekly days off and factory holidays, D-6). <see cref="Committed"/>: pieces already committed on the line in the
/// window (approved allocations, prorated by overlapping working days). <see cref="Unavailable"/>: why the line can't take
/// work (deactivated, removed in a scenario), else null.
/// </summary>
public sealed record PlanLine(
    string Id, string Name, int? Operators, decimal? EfficiencyPct, IReadOnlyList<CapacityDay> Days, decimal Committed,
    string? Unavailable = null, bool RunsOtherStyle = false, string? OperatorsSource = null, string? EfficiencySource = null);

/// <summary>Pieces to place; earlier due dates are placed first.</summary>
public sealed record PlanRequest(string Label, int Quantity, DateOnly? DueDate);

/// <summary>Overtime: <see cref="HoursPerDay"/> extra hours on the first <see cref="Days"/> working days of the window, on <see cref="Lines"/> (null = every line).</summary>
public sealed record OvertimeSpec(decimal HoursPerDay, int Days, IReadOnlyList<string>? Lines);

public sealed record PlanInput(
    decimal Smv, string SmvSource, DateOnly From, DateOnly To, IReadOnlyList<PlanLine> Lines, IReadOnlyList<PlanRequest> Requests, OvertimeSpec? Overtime);

/// <summary>A what-if (section 9.2). Every field is optional; nothing it describes is written anywhere.</summary>
public sealed record Scenario(
    string? Label = null, OvertimeSpec? Overtime = null, decimal EfficiencyChangePts = 0, int OperatorsChange = 0,
    IReadOnlyList<string>? UnavailableLines = null, int MaterialDelayDays = 0, int? Quantity = null, DateOnly? DueDate = null)
{
    public bool IsEmpty => Overtime is null && EfficiencyChangePts == 0 && OperatorsChange == 0 && (UnavailableLines?.Count ?? 0) == 0
                           && MaterialDelayDays == 0 && Quantity is null && DueDate is null;
}

public sealed record LineCapacity(
    PlanLine Line, IReadOnlyList<string> Missing, int WorkingDays, decimal BaseCapacity, decimal OvertimeCapacity, decimal ChangeoverLoss,
    decimal Capacity, decimal CapLimit, decimal Room, IReadOnlyList<(DateOnly Date, decimal Pieces)> Daily)
{
    public bool Complete => Missing.Count == 0;
}

public sealed record LinePlacement(LineCapacity Capacity, int Added, decimal NewTotal, decimal? UtilizationPct, DateOnly? ProjectedCompletion, string Risk, string Action, string Reason);

public sealed record AllocationResult(
    IReadOnlyList<LinePlacement> Lines, int Requested, int Allocated, int Unallocated, IReadOnlyList<string> Warnings, IReadOnlyList<string> Assumptions);

/// <summary>
/// Capacity, allocation and simulation (section 9.1–9.2), on the Planning module's capacity function
/// (<see cref="CapacityEstimator.Estimate"/>, XL-01) plus the ruleset's cap and overtime.
/// <code>
/// pieces per day     = operators × productive minutes × efficiency ÷ 100 ÷ SMV          (CapacityEstimator)
/// window capacity    = Σ working days of the window (weekly days off and holidays excluded)
///                    + overtime: operators × overtime minutes × overtime efficiency ÷ 100 ÷ SMV
///                    − changeover loss (ruleset, default off)
/// cap                = window capacity × max planned utilisation ÷ 100                   (ruleset)
/// room               = max(0, ⌊cap − already committed⌋)
/// </code>
/// Method (deterministic, explainable): requests by due date (then label); each fills the lines with the most room first;
/// equal room → line name, then id. A line gets nothing when its room is 0, it is unavailable, its inputs are incomplete,
/// or its share would fall under the ruleset's minimum batch.
/// </summary>
public static class Allocator
{
    public const string Formula = "pieces per day = operators × productive minutes × efficiency ÷ 100 ÷ SMV; window capacity = Σ working days (days off and holidays excluded) + overtime; cap = capacity × max planned utilisation; room = cap − already committed.";

    public const string Ok = "ok";
    public const string NearCap = "near_cap";
    public const string OverCap = "over_cap";
    public const string NoRoom = "no_room";
    public const string Late = "late";
    public const string Incomplete = "incomplete";
    public const string Unavailable = "unavailable";
    /// <summary>Utilisation this close to the cap (percentage points) is flagged.</summary>
    public const decimal NearCapPoints = 5m;

    public static LineCapacity Capacity(PlanLine l, decimal smv, OvertimeSpec? overtime, SkillRuleset r)
    {
        // The Planning module's own function, unchanged (XL-01); quantities here are pieces, so no planned quantity or commitments.
        var est = CapacityEstimator.Estimate(new CapacityInput((double)smv, null, (double?)l.EfficiencyPct, l.Operators, l.OperatorsSource, null, l.Days, 0,
            Array.Empty<CapacityCommitment>(), Array.Empty<MachineTypeCheck>()));
        var missing = est.Missing.Select(m => m.Message).ToList();
        var working = l.Days.Where(d => d.ProductiveMinutes > 0).OrderBy(d => d.Date).ToList();
        if (missing.Count > 0 || est.CapacityPieces is null)
            return new LineCapacity(l, missing, est.WorkingDays, 0, 0, 0, 0, 0, 0, Array.Empty<(DateOnly, decimal)>());

        var ops = (decimal)l.Operators!.Value;
        var eff = l.EfficiencyPct!.Value;
        var baseCap = Round((decimal)est.CapacityPieces.Value);
        var daily = working.Select(d => (d.Date, Pieces: ops * (decimal)d.ProductiveMinutes * eff / 100m / smv)).ToList();

        decimal otCap = 0;
        if (overtime is { HoursPerDay: > 0, Days: > 0 } ot && (ot.Lines is null || ot.Lines.Any(x => Same(x, l))))
        {
            var otEff = r.OvertimeEfficiencyPct ?? eff;
            var perDay = ops * ot.HoursPerDay * 60m * otEff / 100m / smv;
            for (var i = 0; i < Math.Min(ot.Days, daily.Count); i++)
            {
                daily[i] = (daily[i].Date, daily[i].Pieces + perDay);
                otCap += perDay;
            }
            otCap = Round(otCap);
        }
        var capacity = baseCap + otCap;
        decimal loss = 0;
        if (r.ChangeoverLossPct > 0 && l.RunsOtherStyle)
        {
            loss = Round(capacity * r.ChangeoverLossPct / 100m);
            capacity -= loss;
            var factor = 1 - r.ChangeoverLossPct / 100m;
            daily = daily.Select(x => (x.Date, x.Pieces * factor)).ToList();
        }
        var cap = Round(capacity * r.MaxUtilizationPct / 100m);
        var room = Math.Max(0, Math.Floor(cap - l.Committed));
        return new LineCapacity(l, missing, working.Count, baseCap, otCap, loss, capacity, cap, room, daily);
    }

    public static AllocationResult Allocate(PlanInput input, SkillRuleset r)
    {
        var caps = input.Lines.Select(l => Capacity(l, input.Smv, input.Overtime, r)).ToList();
        var room = caps.ToDictionary(c => c.Line.Id, c => c.Line.Unavailable is null && c.Complete ? c.Room : 0m);
        var added = caps.ToDictionary(c => c.Line.Id, _ => 0);
        var dueOf = new Dictionary<string, DateOnly?>();
        var skippedBatch = new HashSet<string>();
        var warnings = new List<string>();
        var requested = 0;
        var unallocated = 0;

        foreach (var req in input.Requests.OrderBy(q => q.DueDate ?? DateOnly.MaxValue).ThenBy(q => q.Label, StringComparer.Ordinal))
        {
            requested += req.Quantity;
            var left = req.Quantity;
            var order = caps.Where(c => room[c.Line.Id] > 0)
                .OrderByDescending(c => room[c.Line.Id]).ThenBy(c => c.Line.Name, StringComparer.Ordinal).ThenBy(c => c.Line.Id, StringComparer.Ordinal);
            foreach (var c in order)
            {
                if (left <= 0) break;
                var take = (int)Math.Min(room[c.Line.Id], left);
                if (r.MinBatch > 0 && take < r.MinBatch && take < left) { skippedBatch.Add(c.Line.Id); continue; }
                room[c.Line.Id] -= take;
                added[c.Line.Id] += take;
                left -= take;
                if (req.DueDate is { } due && (!dueOf.TryGetValue(c.Line.Id, out var prev) || prev is null || due < prev)) dueOf[c.Line.Id] = due;
            }
            if (left > 0)
            {
                unallocated += left;
                warnings.Add($"{left} of {req.Quantity} pieces of {req.Label} could not be placed within the {r.MaxUtilizationPct}% cap in this window: consider overtime, another line, a later window or a later date.");
            }
        }

        var lines = new List<LinePlacement>();
        foreach (var c in caps)
        {
            var l = c.Line;
            var add = added[l.Id];
            var total = l.Committed + add;
            decimal? util = c.Complete && c.Capacity > 0 ? Round(total / c.Capacity * 100m) : null;
            DateOnly? done = add > 0 ? Completion(c.Daily, total) : null;
            dueOf.TryGetValue(l.Id, out var lineDue);
            string risk, action, reason;
            if (l.Unavailable is not null) { risk = Unavailable; action = "none"; reason = l.Unavailable; }
            else if (!c.Complete) { risk = Incomplete; action = "none"; reason = "Capacity can't be worked out: " + string.Join(" ", c.Missing); }
            else if (add == 0 && l.Committed > c.CapLimit)
            {
                risk = OverCap; action = "none";
                reason = $"Already committed {Fmt(l.Committed)} pieces, above the {r.MaxUtilizationPct}% cap of {Fmt(c.CapLimit)}: no room.";
            }
            else if (add == 0 && skippedBatch.Contains(l.Id))
            {
                risk = Ok; action = "none";
                reason = $"Its remaining room ({Fmt(c.Room)}) is below the minimum batch of {r.MinBatch} pieces.";
            }
            else if (add == 0)
            {
                risk = c.Room <= 0 ? NoRoom : Ok; action = "none";
                reason = c.Room <= 0 ? $"No room under the {r.MaxUtilizationPct}% cap ({Fmt(c.CapLimit)} pieces, {Fmt(l.Committed)} already committed)."
                    : "Not needed: the request fitted on lines with more room.";
            }
            else
            {
                action = "proposed";
                var late = lineDue is { } d2 && (done is null || done > d2);
                risk = late ? Late : util >= r.MaxUtilizationPct - NearCapPoints ? NearCap : Ok;
                reason = $"Most room under the {r.MaxUtilizationPct}% cap: {Fmt(c.Room)} pieces free ({Fmt(c.CapLimit)} cap − {Fmt(l.Committed)} committed); takes {add}.";
                if (late) reason += $" It would finish after the due date {Iso(lineDue!.Value)}.";
            }
            lines.Add(new LinePlacement(c, add, total, util, done, risk, action, reason));
        }

        var allocated = added.Values.Sum();
        var assumptions = new List<string>
        {
            $"SMV {Fmt(input.Smv)} min per piece ({input.SmvSource}).",
            $"Window {Iso(input.From)} – {Iso(input.To)}: weekly days off and factory holidays have no production time.",
            $"Max planned utilisation {r.MaxUtilizationPct}% ({r.Label}).",
            "Already committed = approved allocations on the line in the window, spread evenly over their working days.",
        };
        if (input.Overtime is { } ot2)
            assumptions.Add($"Overtime: {Fmt(ot2.HoursPerDay)} h a day on the first {ot2.Days} working day(s) of the window, at {(r.OvertimeEfficiencyPct is { } oe ? $"{oe}% efficiency" : "each line's own efficiency")}, on {(ot2.Lines is null ? "every line" : string.Join(", ", ot2.Lines))}.");
        if (r.ChangeoverLossPct > 0) assumptions.Add($"A line already running another style loses {r.ChangeoverLossPct}% of its capacity to changeover.");
        if (r.MinBatch > 0) assumptions.Add($"Minimum batch per line: {r.MinBatch} pieces.");
        assumptions.Add("Machines, skills and material are not checked by this calculation; confirm them before acting.");
        if (lines.Any(p => p.Risk == Incomplete)) warnings.Add("Some lines have missing capacity inputs and were left out: set them in the planning capacity settings.");
        return new AllocationResult(lines, requested, allocated, unallocated, warnings, assumptions);
    }

    /// <summary>The first day the line's cumulative capacity reaches <paramref name="pieces"/> (committed work first), null when the window is too short.</summary>
    public static DateOnly? Completion(IReadOnlyList<(DateOnly Date, decimal Pieces)> daily, decimal pieces)
    {
        decimal sum = 0;
        foreach (var (date, p) in daily)
        {
            sum += p;
            if (sum >= pieces - 0.0001m) return date;
        }
        return null;
    }

    /// <summary>The table of an allocation (required columns of section 9.1).</summary>
    public static ToolTable Table(AllocationResult a, PlanInput input)
    {
        var columns = new[]
        {
            Group("line", "string", "Production line."),
            Metric("committed", "pcs", "Sum of pieces already committed on the line in the window."),
            Metric("added", "pcs", "Sum of pieces this proposal adds to the line."),
            Metric("new_total", "pcs", "Sum of committed and added pieces."),
            Metric("window_capacity", "pcs", "Sum of the line's capacity over the window's working days (plus overtime)."),
            Metric("max_planned", "pcs", "Window capacity × max planned utilisation (ruleset)."),
            Metric("utilization_pct", "%", "New total ÷ window capacity × 100."),
            Field("projected_completion", "date", "Day the line's committed and added pieces are done at capacity, when it gets pieces."),
            Field("risk", "string", "ok, near_cap, over_cap, no_room, late, incomplete or unavailable."),
            Field("action", "string", "proposed (a draft only; nothing is written) or none."),
            Field("reason", "string", "Why the line got what it got."),
        };
        var rows = a.Lines.Select(p => new object?[]
        {
            p.Capacity.Line.Name, Round(p.Capacity.Line.Committed), (decimal)p.Added, Round(p.NewTotal), p.Capacity.Complete ? p.Capacity.Capacity : null,
            p.Capacity.Complete ? p.Capacity.CapLimit : null, p.UtilizationPct, p.ProjectedCompletion is { } d ? Iso(d) : null, p.Risk, p.Action, p.Reason,
        }).ToList();
        var complete = a.Lines.Where(p => p.Capacity.Complete).ToList();
        var capTotal = complete.Sum(p => p.Capacity.Capacity);
        var newTotal = a.Lines.Sum(p => Round(p.NewTotal));
        var totals = new object?[]
        {
            null, a.Lines.Sum(p => Round(p.Capacity.Line.Committed)), (decimal)a.Allocated, newTotal, capTotal, complete.Sum(p => p.Capacity.CapLimit),
            capTotal > 0 ? Round(complete.Sum(p => p.NewTotal) / capTotal * 100m) : null, null, null, null, null,
        };
        var notes = new List<string>();
        if (a.Unallocated > 0) notes.Add($"{a.Unallocated} of {a.Requested} pieces could not be placed.");
        notes.Add("A proposal only: nothing is written to the plan.");
        return new ToolTable(columns, rows, totals, rows.Count, false, 0, notes, new BlockPeriod(input.From, input.To),
            $"Allocation proposal · {Iso(input.From)} – {Iso(input.To)}");
    }

    public static JsonObject Extra(AllocationResult a, PlanInput input, SkillRuleset r, string? scenario = null) => new()
    {
        ["skill"] = "allocation",
        ["requested"] = a.Requested,
        ["allocated"] = a.Allocated,
        ["unallocated"] = a.Unallocated,
        ["smv"] = input.Smv,
        ["from"] = Iso(input.From),
        ["to"] = Iso(input.To),
        ["scenario"] = scenario,
        ["ruleset"] = r.ToJson(),
        ["formula"] = Formula,
        ["assumptions"] = Strings(a.Assumptions),
        ["warnings"] = Strings(a.Warnings),
    };

    // ── Simulation (section 9.2) ────────────────────────────────────────────

    /// <summary>The scenario applied to an allocation's input. A material delay removes the window's first working days.</summary>
    public static PlanInput Apply(PlanInput input, Scenario s)
    {
        var unavailable = (s.UnavailableLines ?? Array.Empty<string>()).ToList();
        var lines = input.Lines.Select(l =>
        {
            var x = l with
            {
                Operators = l.Operators is { } o ? Math.Max(0, o + s.OperatorsChange) : null,
                EfficiencyPct = l.EfficiencyPct is { } e ? Math.Max(0, e + s.EfficiencyChangePts) : null,
            };
            if (unavailable.Any(u => Same(u, l))) x = x with { Unavailable = "Not available in this scenario." };
            if (s.MaterialDelayDays > 0)
            {
                var skip = l.Days.Where(d => d.ProductiveMinutes > 0).OrderBy(d => d.Date).Take(s.MaterialDelayDays).Select(d => d.Date).ToHashSet();
                x = x with { Days = l.Days.Select(d => skip.Contains(d.Date) ? d with { ProductiveMinutes = 0 } : d).ToList() };
            }
            return x;
        }).ToList();
        var requests = input.Requests.Select(q => q with
        {
            Quantity = s.Quantity is { } n && input.Requests.Count == 1 ? n : q.Quantity,
            DueDate = s.DueDate ?? q.DueDate,
        }).ToList();
        return input with { Lines = lines, Requests = requests, Overtime = s.Overtime ?? input.Overtime };
    }

    /// <summary>Before and after side by side (same lines), with the change in unallocated pieces and in risk.</summary>
    public static ToolTable CompareTable(AllocationResult before, AllocationResult after, PlanInput input, string label)
    {
        var columns = new[]
        {
            Group("line", "string", "Production line."),
            Metric("added_before", "pcs", "Sum of pieces the proposal adds to the line, before the scenario."),
            Metric("added_after", "pcs", "Sum of pieces the proposal adds to the line, with the scenario."),
            Metric("added_change", "pcs", "Sum of the change in added pieces (after − before)."),
            Metric("capacity_before", "pcs", "Window capacity before the scenario."),
            Metric("capacity_after", "pcs", "Window capacity with the scenario."),
            Metric("utilization_before_pct", "%", "Utilisation before the scenario."),
            Metric("utilization_after_pct", "%", "Utilisation with the scenario."),
            Field("risk_before", "string", "Line risk before the scenario."),
            Field("risk_after", "string", "Line risk with the scenario."),
            Field("completion_after", "date", "Projected completion with the scenario."),
        };
        var afterById = after.Lines.ToDictionary(p => p.Capacity.Line.Id);
        var rows = before.Lines.Select(b =>
        {
            var a = afterById[b.Capacity.Line.Id];
            return new object?[]
            {
                b.Capacity.Line.Name, (decimal)b.Added, (decimal)a.Added, (decimal)(a.Added - b.Added),
                b.Capacity.Complete ? b.Capacity.Capacity : null, a.Capacity.Complete ? a.Capacity.Capacity : null,
                b.UtilizationPct, a.UtilizationPct, b.Risk, a.Risk, a.ProjectedCompletion is { } d ? Iso(d) : null,
            };
        }).ToList();
        var totals = new object?[]
        {
            null, (decimal)before.Allocated, (decimal)after.Allocated, (decimal)(after.Allocated - before.Allocated),
            before.Lines.Where(p => p.Capacity.Complete).Sum(p => p.Capacity.Capacity), after.Lines.Where(p => p.Capacity.Complete).Sum(p => p.Capacity.Capacity),
            null, null, null, null, null,
        };
        var notes = new List<string>
        {
            $"Unallocated: {before.Unallocated} before, {after.Unallocated} with the scenario (change {after.Unallocated - before.Unallocated}).",
            "A simulation: nothing is written to the plan.",
        };
        return new ToolTable(columns, rows, totals, rows.Count, false, 0, notes, new BlockPeriod(input.From, input.To), $"Simulation · {label}");
    }

    public static JsonObject DescribeScenario(Scenario s) => new()
    {
        ["label"] = s.Label,
        ["overtime"] = s.Overtime is { } o ? new JsonObject { ["hoursPerDay"] = o.HoursPerDay, ["days"] = o.Days, ["lines"] = o.Lines is null ? null : Strings(o.Lines) } : null,
        ["efficiencyChangePts"] = s.EfficiencyChangePts,
        ["operatorsChange"] = s.OperatorsChange,
        ["unavailableLines"] = s.UnavailableLines is null ? null : Strings(s.UnavailableLines),
        ["materialDelayDays"] = s.MaterialDelayDays,
        ["quantity"] = s.Quantity,
        ["dueDate"] = s.DueDate is { } d ? Iso(d) : null,
    };

    private static bool Same(string nameOrId, PlanLine l) =>
        string.Equals(nameOrId.Trim(), l.Id, StringComparison.OrdinalIgnoreCase) || string.Equals(nameOrId.Trim(), l.Name, StringComparison.OrdinalIgnoreCase);

    private static string Fmt(decimal v) => Round(v).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    internal static JsonArray Strings(IEnumerable<string> xs) => new(xs.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
}
