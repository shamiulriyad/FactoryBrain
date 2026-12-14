using System.Text.Json.Nodes;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.ExcelAi.Runtime;
using static BunonBrain.Application.ExcelAi.Skills.SkillValues;

namespace BunonBrain.Application.ExcelAi.Skills;

/// <summary>
/// Quality analytics (section 9.5). DHU = defects per hundred units inspected = Σ defects ÷ Σ inspected × 100, by the
/// chosen groups (line, defect type, date…). Without an inspected column each row counts as one inspected piece.
/// Groups above the ruleset's DHU threshold are flagged.
/// </summary>
public static class QualityDhu
{
    public const int MaxGroups = 3;
    public const int MaxRows = 500;

    public static SkillOutput Run(SkillTable t, string defects, string? inspected, IReadOnlyList<string> groupBy, SkillRuleset r)
    {
        var (di, de) = t.Column(defects, "defects"); if (de is not null) return SkillOutput.Fail(de);
        if (t.Columns[di].Type != ColumnTypes.Number) return SkillOutput.Fail($"'{defects}' is not a number column.");
        var ii = -1;
        if (!string.IsNullOrWhiteSpace(inspected))
        {
            string? ie; (ii, ie) = t.Column(inspected, "inspected"); if (ie is not null) return SkillOutput.Fail(ie);
            if (t.Columns[ii].Type != ColumnTypes.Number) return SkillOutput.Fail($"'{inspected}' is not a number column.");
        }
        if (groupBy.Count > MaxGroups) return SkillOutput.Fail($"Group by at most {MaxGroups} columns.");
        var gi = new List<int>();
        foreach (var g in groupBy) { var (i, e) = t.Column(g, "group"); if (e is not null) return SkillOutput.Fail(e); gi.Add(i); }

        var groups = new Dictionary<string, (object?[] Keys, decimal Defects, decimal Inspected)>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var row in t.Rows)
        {
            var dv = Num(row[di]);
            decimal? iv = ii < 0 ? 1 : Num(row[ii]);
            if (dv is null || iv is null || dv < 0 || iv < 0) { skipped++; continue; }
            var keys = gi.Select(i => (object?)Text(row[i])).ToArray();
            var k = string.Join("\u001f", keys.Select(Key));
            var cur = groups.TryGetValue(k, out var c) ? c : (keys, 0m, 0m);
            groups[k] = (cur.Item1, cur.Item2 + dv.Value, cur.Item3 + iv.Value);
        }

        var columns = new List<QueryColumn>();
        foreach (var g in groupBy) columns.Add(Group(g, "string", $"Group: {g}."));
        columns.Add(Metric("defects", "defects", $"Sum of {defects}."));
        columns.Add(Metric("inspected", "pcs", ii < 0 ? "Number of rows." : $"Sum of {inspected}."));
        columns.Add(Metric("dhu_pct", "%", "Defects ÷ inspected × 100."));
        columns.Add(Field("flag", "string", $"ABOVE_THRESHOLD when DHU > {r.DhuThresholdPct}% (ruleset), else OK."));

        var list = groups.Values.Select(g =>
        {
            decimal? dhu = g.Inspected > 0 ? Round(g.Defects / g.Inspected * 100m, 2) : null;
            return (Dhu: dhu, Row: g.Keys.Concat(new object?[] { g.Defects, g.Inspected, dhu, dhu > r.DhuThresholdPct ? "ABOVE_THRESHOLD" : "OK" }).ToArray());
        }).OrderByDescending(x => x.Dhu ?? -1).ToList();
        var total = list.Count;
        var rows = list.Take(MaxRows).Select(x => x.Row).ToList();
        var td = groups.Values.Sum(g => g.Defects); var tin = groups.Values.Sum(g => g.Inspected);
        var totals = gi.Select(_ => (object?)null).Concat(new object?[] { td, tin, tin > 0 ? Round(td / tin * 100m, 2) : null, null }).ToArray();
        var notes = new List<string> { $"{list.Count(x => x.Dhu > r.DhuThresholdPct)} group(s) above the {r.DhuThresholdPct}% DHU threshold." };
        if (skipped > 0) notes.Add($"{skipped} row(s) without valid defect or inspected numbers were left out.");
        if (ii < 0) notes.Add("No inspected column: each row counts as one inspected piece.");
        var table = new ToolTable(columns, rows, groupBy.Count == 0 ? null : totals, total, total > MaxRows, 0, notes, null, $"DHU · {t.Label}");
        var extra = new JsonObject
        {
            ["skill"] = "quality_dhu", ["source"] = t.Label, ["defectsColumn"] = defects, ["inspectedColumn"] = inspected,
            ["thresholdPct"] = r.DhuThresholdPct, ["ruleset"] = r.ToJson(), ["formula"] = "DHU = defects ÷ inspected × 100",
        };
        return new SkillOutput(table, extra);
    }
}

/// <summary>
/// A pivot (section 9.6): one row per value of <c>rows</c>, one column per value of <c>columns</c> (at most
/// <see cref="MaxPivotColumns"/>, the rest added into "other"), cells = the aggregate of <c>value</c>, with a row total.
/// </summary>
public static class Pivot
{
    public const int MaxPivotColumns = 20;
    public const int MaxRows = 500;
    public static readonly IReadOnlyList<string> Aggs = new[] { "sum", "count", "avg", "min", "max" };

    public static SkillOutput Run(SkillTable t, string rowsCol, string colsCol, string? valueCol, string agg)
    {
        agg = agg.Trim().ToLowerInvariant();
        if (!Aggs.Contains(agg)) return SkillOutput.Fail($"agg must be one of {string.Join(", ", Aggs)}.");
        var (ri, re) = t.Column(rowsCol, "rows"); if (re is not null) return SkillOutput.Fail(re);
        var (ci, ce) = t.Column(colsCol, "columns"); if (ce is not null) return SkillOutput.Fail(ce);
        var vi = -1;
        if (agg != "count")
        {
            string? ve; (vi, ve) = t.Column(valueCol, "value"); if (ve is not null) return SkillOutput.Fail(ve);
            if (t.Columns[vi].Type != ColumnTypes.Number) return SkillOutput.Fail($"'{valueCol}' is not a number column.");
        }

        // Column headers: the most frequent values first (ties by text), the rest go into "other".
        var colCounts = t.Rows.GroupBy(r => Text(r[ci]) ?? "(empty)").Select(g => (g.Key, g.Count()))
            .OrderByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
        var headers = colCounts.Take(MaxPivotColumns).Select(x => x.Key).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var hasOther = colCounts.Count > MaxPivotColumns;
        if (hasOther) headers.Add("other");
        var headerIndex = headers.Select((h, i) => (h, i)).ToDictionary(x => x.h, x => x.i, StringComparer.Ordinal);

        var cells = new Dictionary<string, (string Row, List<decimal>[] Values)>(StringComparer.Ordinal);
        var all = new Dictionary<string, List<decimal>>(StringComparer.Ordinal);
        foreach (var r in t.Rows)
        {
            var rk = Text(r[ri]) ?? "(empty)";
            var ck = Text(r[ci]) ?? "(empty)";
            var idx = headerIndex.TryGetValue(ck, out var hi) ? hi : headerIndex["other"];
            decimal? v = agg == "count" ? 1 : Num(r[vi]);
            if (v is null) continue;
            if (!cells.TryGetValue(rk, out var c)) cells[rk] = c = (rk, headers.Select(_ => new List<decimal>()).ToArray());
            c.Values[idx].Add(v.Value);
            if (!all.TryGetValue(rk, out var a)) all[rk] = a = new List<decimal>();
            a.Add(v.Value);
        }

        decimal? Agg(List<decimal> xs) => xs.Count == 0 ? null : agg switch
        {
            "sum" or "count" => xs.Sum(),
            "avg" => Round(xs.Average(), 2),
            "min" => xs.Min(),
            _ => xs.Max(),
        };
        var additive = agg is "sum" or "count";
        var columns = new List<QueryColumn> { Group(rowsCol, "string", $"Values of {rowsCol}.") };
        foreach (var h in headers) columns.Add(Metric(h, null, additive ? $"Sum of {(agg == "count" ? "rows" : valueCol)} where {colsCol} = {h}." : $"{agg} of {valueCol} where {colsCol} = {h}."));
        columns.Add(Metric("total", null, additive ? $"Sum of {(agg == "count" ? "rows" : valueCol)} over the row." : $"{agg} of {valueCol} over the row."));
        var ordered = cells.Values.OrderBy(c => c.Row, StringComparer.Ordinal).ToList();
        var rows = ordered.Take(MaxRows).Select(c => new object?[] { c.Row }.Concat(c.Values.Select(Agg).Cast<object?>()).Append(Agg(all[c.Row])).ToArray()).ToList();
        object?[]? totals = null;
        if (additive)
        {
            totals = new object?[] { null }.Concat(headers.Select((_, i) => (object?)ordered.Sum(c => c.Values[i].Sum()))).Append(ordered.Sum(c => all[c.Row].Sum())).ToArray();
        }
        var notes = new List<string>();
        if (hasOther) notes.Add($"{colCounts.Count - MaxPivotColumns} less frequent value(s) of {colsCol} are added into \"other\".");
        var table = new ToolTable(columns, rows, totals, ordered.Count, ordered.Count > MaxRows, 0, notes, null, $"Pivot · {t.Label}");
        var extra = new JsonObject { ["skill"] = "pivot", ["source"] = t.Label, ["rows"] = rowsCol, ["columns"] = colsCol, ["value"] = valueCol, ["agg"] = agg };
        return new SkillOutput(table, extra);
    }
}
