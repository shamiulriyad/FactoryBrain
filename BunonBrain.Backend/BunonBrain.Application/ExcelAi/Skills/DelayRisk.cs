using System.Text.Json.Nodes;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Application.Planning;
using static BunonBrain.Application.ExcelAi.Skills.SkillValues;

namespace BunonBrain.Application.ExcelAi.Skills;

/// <summary>
/// One order for the delay check. <see cref="Produced"/>: verified (or recorded) output attributed to the order, null when
/// none is; <see cref="CompletedDays"/>: its production days with pieces (oldest first). <see cref="PlannedPerDay"/>: what
/// the plan expects per working day (allocated pieces ÷ the allocations' working days), null when nothing is allocated ahead.
/// </summary>
public sealed record DelayOrder(
    string Order, string? Buyer, string? Style, int Quantity, int? Produced, DateOnly Due, int Allocated, decimal? PlannedPerDay,
    IReadOnlyList<(DateOnly Date, int Pieces)> CompletedDays, string Basis);

/// <summary>
/// Delay and shortfall risk (section 9.4), rules-based and explainable. The pace is the Planning module's forecast
/// (<see cref="OrderForecasts.Forecast"/>: the mean of the last production days with verified output); without enough
/// output it falls back to the plan's pace. Days left count working days after today up to the due date (weekly days off
/// and factory holidays excluded).
/// <code>
/// remaining      = quantity − produced
/// needed per day = remaining ÷ working days left
/// LATE           projected completion after the due date (or due date passed with pieces remaining)
/// AT_RISK        pace &lt; needed per day × (1 + margin ÷ 100)      (margin: ruleset)
/// ON_TRACK       otherwise;  NO_DATA when there is neither output nor a plan
/// </code>
/// Drivers named from what is measured: not allocated, plan too slow for the date, output below plan, no output yet.
/// It claims no statistical confidence.
/// </summary>
public static class DelayRisk
{
    public const string Late = "LATE";
    public const string AtRisk = "AT_RISK";
    public const string OnTrack = "ON_TRACK";
    public const string NoData = "NO_DATA";
    public const string Complete = "COMPLETE";

    public static SkillOutput Assess(IReadOnlyList<DelayOrder> orders, DateOnly today, Func<DateOnly, bool> isWorkingDay, SkillRuleset r, string scopeLabel)
    {
        var columns = new[]
        {
            Group("order", "string", "Production order."),
            Field("buyer", "string", "Buyer."),
            Field("style", "string", "Style."),
            Metric("quantity", "pcs", "Sum of ordered pieces."),
            Metric("produced", "pcs", "Sum of pieces counted for the order so far (empty: no output attributed)."),
            Metric("remaining", "pcs", "Sum of pieces still to make."),
            Field("due_date", "date", "Delivery deadline."),
            Metric("working_days_left", "days", "Working days after today up to the due date (days off and holidays excluded)."),
            Metric("needed_per_day", "pcs/day", "Remaining ÷ working days left."),
            Metric("pace_per_day", "pcs/day", "Mean of the recent production days with output, else the plan's pace."),
            Field("pace_basis", "string", "OUTPUT (recent production), PLAN (allocations) or NONE."),
            Field("projected_completion", "date", "Day the remaining pieces are done at that pace."),
            Metric("days_late", "days", "Calendar days after the due date (0 when on time)."),
            Field("risk", "string", "LATE, AT_RISK, ON_TRACK, NO_DATA or COMPLETE."),
            Field("driver", "string", "What the risk comes from, in plain words."),
        };
        var rows = new List<(int Rank, DateOnly Due, object?[] Row)>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var o in orders)
        {
            var produced = o.Produced ?? 0;
            var remaining = Math.Max(0, o.Quantity - produced);
            var left = 0;
            for (var d = today.AddDays(1); d <= o.Due; d = d.AddDays(1)) if (isWorkingDay(d)) left++;
            decimal? needed = remaining == 0 ? 0 : left > 0 ? Round(remaining / (decimal)left) : null;

            decimal? pace = null; string basis = "NONE"; DateOnly? projected = null;
            if (remaining > 0 && o.Produced is not null)
            {
                var f = OrderForecasts.Forecast(o.Quantity, produced, o.CompletedDays, today, o.Due, isWorkingDay, o.Basis);
                if (f.DailyRate is { } rate && rate > 0) { pace = Round((decimal)rate); basis = "OUTPUT"; projected = f.ProjectedCompletion; }
            }
            if (remaining > 0 && pace is null && o.PlannedPerDay is > 0)
            {
                pace = Round(o.PlannedPerDay.Value); basis = "PLAN";
                projected = Walk(today, remaining, o.PlannedPerDay.Value, isWorkingDay);
            }

            string risk;
            if (remaining == 0) risk = Complete;
            else if (o.Due < today || (projected is { } p && p > o.Due)) risk = Late;
            else if (pace is null) risk = NoData;
            else if (needed is null || pace < needed * (1 + r.AtRiskMarginPct / 100m)) risk = AtRisk;
            else risk = OnTrack;

            var drivers = new List<string>();
            var unallocated = o.Quantity - produced - o.Allocated;
            if (remaining > 0 && o.Allocated < o.Quantity && unallocated > 0) drivers.Add($"{Math.Min(unallocated, remaining)} pieces are not allocated to any line");
            if (risk is Late or AtRisk && o.PlannedPerDay is { } plan && needed is { } need && plan < need)
                drivers.Add($"the plan makes {Round(plan)} a day but {need} are needed");
            if (basis == "OUTPUT" && o.PlannedPerDay is { } plan2 && pace < plan2 * (1 - r.AtRiskMarginPct / 100m))
                drivers.Add($"output ({pace} a day) is below the plan ({Round(plan2)} a day): check efficiency, absenteeism and downtime on its lines");
            if (remaining > 0 && o.Produced is null) drivers.Add("no output is attributed to the order yet");
            if (o.Due < today && remaining > 0) drivers.Add("the due date has passed");
            var driver = drivers.Count == 0 ? (risk == OnTrack ? "on pace" : risk == Complete ? "done" : "") : string.Join("; ", drivers);

            counts[risk] = counts.GetValueOrDefault(risk) + 1;
            var daysLate = projected is { } pj && pj > o.Due ? pj.DayNumber - o.Due.DayNumber : o.Due < today && remaining > 0 ? today.DayNumber - o.Due.DayNumber : 0;
            var rank = risk switch { Late => 0, AtRisk => 1, NoData => 2, OnTrack => 3, _ => 4 };
            rows.Add((rank, o.Due, new object?[]
            {
                o.Order, o.Buyer, o.Style, (decimal)o.Quantity, o.Produced is { } pr ? (decimal)pr : null, (decimal)remaining, Iso(o.Due), (decimal)left, needed, pace, basis,
                projected is { } x ? Iso(x) : null, (decimal)daysLate, risk, driver,
            }));
        }
        var ordered = rows.OrderBy(x => x.Rank).ThenBy(x => x.Due).Select(x => x.Row).ToList();
        var notes = new List<string>
        {
            string.Join(", ", new[] { Late, AtRisk, NoData, OnTrack, Complete }.Where(counts.ContainsKey).Select(k => $"{counts[k]} {k}")),
            "Rules-based: pace from recent output (else the plan), no statistical confidence is claimed.",
        };
        var table = new ToolTable(columns, ordered, null, ordered.Count, false, 0, notes, null, $"Delay risk · {scopeLabel} · as of {Iso(today)}");
        var extra = new JsonObject
        {
            ["skill"] = "delay_risk",
            ["today"] = Iso(today),
            ["orders"] = orders.Count,
            ["late"] = counts.GetValueOrDefault(Late), ["atRisk"] = counts.GetValueOrDefault(AtRisk), ["onTrack"] = counts.GetValueOrDefault(OnTrack),
            ["noData"] = counts.GetValueOrDefault(NoData), ["complete"] = counts.GetValueOrDefault(Complete),
            ["atRiskMarginPct"] = r.AtRiskMarginPct,
            ["ruleset"] = r.ToJson(),
            ["method"] = "remaining = quantity − produced; needed per day = remaining ÷ working days left; pace = mean of up to "
                         + OrderForecasts.MaxObservedDays + " recent production days (at least " + OrderForecasts.MinObservedDays + "), else allocated pieces ÷ their working days.",
        };
        return new SkillOutput(table, extra);
    }

    /// <summary>The working day the remaining pieces are done at <paramref name="perDay"/>, starting tomorrow.</summary>
    public static DateOnly? Walk(DateOnly today, int remaining, decimal perDay, Func<DateOnly, bool> isWorkingDay)
    {
        if (perDay <= 0) return null;
        var need = (int)Math.Ceiling(remaining / perDay);
        var d = today; var counted = 0; var guard = 0;
        while (counted < need && guard++ < 3650)
        {
            d = d.AddDays(1);
            if (isWorkingDay(d)) counted++;
        }
        return counted < need ? null : d;
    }
}
