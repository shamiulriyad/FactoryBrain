using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BunonBrain.Application.ExcelAi.Catalog;

public static class Aggs
{
    public const string Sum = "sum";
    public const string Avg = "avg";
    public const string Min = "min";
    public const string Max = "max";
    public const string Count = "count";
    public const string CountDistinct = "count_distinct";
    public static readonly IReadOnlyList<string> All = new[] { Sum, Avg, Min, Max, Count, CountDistinct };
}

public static class FilterOps
{
    public const string Eq = "eq";
    public const string Neq = "neq";
    public const string In = "in";
    public const string NotIn = "not_in";
    public const string Gt = "gt";
    public const string Gte = "gte";
    public const string Lt = "lt";
    public const string Lte = "lte";
    public const string Contains = "contains";
    public const string IsNull = "is_null";
    public const string NotNull = "not_null";
    public static readonly IReadOnlyList<string> All = new[] { Eq, Neq, In, NotIn, Gt, Gte, Lt, Lte, Contains, IsNull, NotNull };
}

/// <summary>A metric to compute: a catalog ratio by name, or an aggregation of a column (<c>count</c> may omit the column).</summary>
public sealed record QueryMetric(string? Agg = null, string? Column = null, string? Ratio = null, string? As = null);

/// <summary>A filter on one column. Values are text and are read as the column's type (numbers with a dot, dates yyyy-MM-dd, true/false).</summary>
public sealed record QueryFilter(string Column, string Op, string? Value = null, IReadOnlyList<string>? Values = null);

public sealed record QuerySort(string By, bool Desc = false);

/// <summary>
/// What to compute from a source's rows. No metrics and no group-by returns the rows themselves (not allowed for
/// person-level sources or sources with a minimum group size).
/// </summary>
public sealed record InternalQuery(
    IReadOnlyList<QueryMetric>? Metrics = null,
    IReadOnlyList<string>? GroupBy = null,
    IReadOnlyList<QueryFilter>? Filters = null,
    IReadOnlyList<QuerySort>? Sort = null,
    int? Limit = null);

public sealed record QueryError(string Code, string Message);

/// <param name="Role"><c>group</c>, <c>metric</c> or <c>column</c> (raw rows).</param>
public sealed record QueryColumn(string Name, string Type, string? Unit, string Role, string Definition);

/// <param name="InputRows">Rows the source returned for the scope and period.</param>
/// <param name="MatchedRows">Rows left after the filters.</param>
/// <param name="GroupCount">Result rows before the limit (groups, or matched rows without grouping).</param>
/// <param name="HiddenGroups">Groups hidden by the source's minimum group size.</param>
/// <param name="Totals">The metrics over all matched rows (not only the rows shown); null without grouping.</param>
public sealed record QueryTable(
    IReadOnlyList<QueryColumn> Columns,
    IReadOnlyList<object?[]> Rows,
    object?[]? Totals,
    int InputRows,
    int MatchedRows,
    int GroupCount,
    int HiddenGroups,
    bool Truncated,
    IReadOnlyList<string> Notes);

/// <summary>
/// Validates a query against the catalog and runs it over rows already read in the caller's scope. Pure and
/// deterministic (XL-02): the same rows and query always give the same table. Row values are
/// <c>string</c>, <c>decimal</c>, <c>DateOnly</c>, <c>bool</c> or null, in the source's column order.
/// </summary>
public static partial class QueryEngine
{
    public const int MaxGroupBy = 4;
    public const int MaxMetrics = 12;
    public const int MaxFilters = 10;
    public const int MaxFilterValues = 200;
    public const int MaxSort = 3;

    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex AliasPattern();

    /// <summary>The output name of a metric: its alias, else the ratio name, else <c>agg_column</c> (or <c>count</c>).</summary>
    public static string NameOf(QueryMetric m) =>
        !string.IsNullOrWhiteSpace(m.As) ? m.As.Trim()
        : !string.IsNullOrWhiteSpace(m.Ratio) ? m.Ratio.Trim()
        : m.Column is null ? (m.Agg ?? "").Trim()
        : $"{m.Agg?.Trim()}_{m.Column.Trim()}";

    public static bool IsAggregate(InternalQuery q) => (q.Metrics?.Count ?? 0) > 0 || (q.GroupBy?.Count ?? 0) > 0;

    public static IReadOnlyList<QueryError> Validate(CatalogSource s, InternalQuery q)
    {
        var errors = new List<QueryError>();
        void Err(string code, string message) => errors.Add(new QueryError(code, message));
        var groupBy = q.GroupBy ?? Array.Empty<string>();
        var metrics = q.Metrics ?? Array.Empty<QueryMetric>();
        var filters = q.Filters ?? Array.Empty<QueryFilter>();
        var sort = q.Sort ?? Array.Empty<QuerySort>();
        var aggregate = IsAggregate(q);

        if (!aggregate && (s.PersonLevel || s.MinGroup is not null))
            Err("aggregate_required", $"{s.Id} returns aggregates only: add metrics or group_by.");

        // Group by: dimensions of the source, each once.
        if (groupBy.Count > MaxGroupBy) Err("too_many_group_by", $"Group by at most {MaxGroupBy} columns.");
        foreach (var g in groupBy)
        {
            var c = s.Column(g);
            if (c is null) Err("unknown_column", $"{s.Id} has no column '{g}'.");
            else if (c.Measure) Err("group_by_measure", $"'{g}' is a measure: aggregate it in metrics instead of grouping by it.");
        }
        if (groupBy.Distinct(StringComparer.Ordinal).Count() != groupBy.Count) Err("duplicate_group_by", "A column appears twice in group_by.");

        // Metrics.
        if (metrics.Count > MaxMetrics) Err("too_many_metrics", $"At most {MaxMetrics} metrics.");
        var names = new HashSet<string>(groupBy, StringComparer.Ordinal);
        foreach (var m in metrics)
        {
            if (!string.IsNullOrWhiteSpace(m.As) && !AliasPattern().IsMatch(m.As.Trim()))
                Err("invalid_alias", $"Alias '{m.As}' must be lower-case letters, digits and _ (max 40), starting with a letter.");
            if (!string.IsNullOrWhiteSpace(m.Ratio))
            {
                var r = s.Ratio(m.Ratio.Trim());
                if (r is null) { Err("unknown_ratio", $"{s.Id} has no ratio '{m.Ratio}'. Ratios: {Join(s.Ratios.Select(x => x.Name))}."); continue; }
                if (m.Agg is not null || m.Column is not null) Err("invalid_metric", $"Ratio '{r.Name}' takes no agg or column.");
                if (r.InvalidGroupBy is { } bad && groupBy.Any(bad.Contains))
                    Err("ratio_not_valid_for_group", $"'{r.Name}' can't be grouped by {Join(groupBy.Where(bad.Contains))}: {r.Description}");
            }
            else
            {
                var agg = m.Agg?.Trim();
                if (agg is null || !Aggs.All.Contains(agg)) { Err("unknown_agg", $"Aggregation must be one of: {Join(Aggs.All)}."); continue; }
                if (m.Column is null)
                {
                    if (agg != Aggs.Count) Err("column_required", $"'{agg}' needs a column.");
                }
                else
                {
                    var c = s.Column(m.Column.Trim());
                    if (c is null) Err("unknown_column", $"{s.Id} has no column '{m.Column}'.");
                    else if (agg is Aggs.Sum or Aggs.Avg && !c.Measure) Err("not_a_measure", $"'{agg}' needs a measure; '{c.Name}' is not one.");
                    else if (agg is Aggs.Min or Aggs.Max && !c.Measure && c.Type != ColumnTypes.Date) Err("not_a_measure", $"'{agg}' needs a measure or a date; '{c.Name}' is neither.");
                }
            }
            var name = NameOf(m);
            if (!names.Add(name)) Err("duplicate_name", $"Two outputs are named '{name}': give one an alias.");
        }

        // Filters.
        if (filters.Count > MaxFilters) Err("too_many_filters", $"At most {MaxFilters} filters.");
        foreach (var f in filters)
        {
            var c = s.Column(f.Column ?? "");
            if (c is null) { Err("unknown_column", $"{s.Id} has no column '{f.Column}'."); continue; }
            var op = f.Op?.Trim();
            if (op is null || !FilterOps.All.Contains(op)) { Err("unknown_operator", $"Filter operator must be one of: {Join(FilterOps.All)}."); continue; }
            if (op is FilterOps.IsNull or FilterOps.NotNull) continue;
            if (op == FilterOps.Contains && c.Type != ColumnTypes.String) { Err("invalid_filter", $"'contains' works on text; '{c.Name}' is {c.Type}."); continue; }
            if (op is FilterOps.Gt or FilterOps.Gte or FilterOps.Lt or FilterOps.Lte && c.Type is ColumnTypes.String or ColumnTypes.Boolean)
            { Err("invalid_filter", $"'{op}' works on numbers and dates; '{c.Name}' is {c.Type}."); continue; }
            var raw = op is FilterOps.In or FilterOps.NotIn ? f.Values : f.Value is null ? null : new[] { f.Value };
            if (raw is null || raw.Count == 0) { Err("filter_value_required", $"Filter on '{c.Name}' ({op}) needs {(op is FilterOps.In or FilterOps.NotIn ? "values" : "a value")}."); continue; }
            if (raw.Count > MaxFilterValues) { Err("too_many_values", $"At most {MaxFilterValues} values in one filter."); continue; }
            if (op != FilterOps.Contains)
                foreach (var v in raw)
                    if (!TryParse(c.Type, v, out _)) { Err("filter_value_invalid", $"'{v}' is not a valid {c.Type} for '{c.Name}'."); break; }
        }

        // Sort and limit.
        if (sort.Count > MaxSort) Err("too_many_sort", $"Sort by at most {MaxSort} keys.");
        var metricNames = metrics.Select(NameOf).ToHashSet(StringComparer.Ordinal);
        foreach (var o in sort)
        {
            var ok = aggregate ? groupBy.Contains(o.By) || metricNames.Contains(o.By) : s.Column(o.By) is not null;
            if (!ok) Err("invalid_sort", $"Sort by '{o.By}': choose {(aggregate ? "a group_by column or a metric" : "a column")}.");
        }
        if (q.Limit is { } lim && (lim < 1 || lim > DataCatalog.HardMaxRows)) Err("invalid_limit", $"Limit must be 1–{DataCatalog.HardMaxRows}.");

        // People are never ranked (XL-09): no sorting individuals by a measure.
        var groupsPeople = aggregate ? groupBy.Any(g => s.Column(g)?.Personal == true) : s.Columns.Any(c => c.Personal);
        if (groupsPeople && sort.Any(o => aggregate ? metricNames.Contains(o.By) : s.Column(o.By)?.Measure == true))
            Err("ranking_not_allowed", "Individual workers can't be ranked or sorted by a measure. Group by line, department or shift instead.");
        return errors;
    }

    public static QueryTable Run(CatalogSource s, IReadOnlyList<object?[]> rows, InternalQuery q)
    {
        var notes = new List<string>();
        var matched = rows.Where(r => (q.Filters ?? Array.Empty<QueryFilter>()).All(f => Matches(s, r, f))).ToList();
        var limit = Math.Min(q.Limit ?? s.DefaultLimit, DataCatalog.HardMaxRows);

        if (!IsAggregate(q))
        {
            var visible = s.Columns.Select((c, i) => (c, i)).Where(x => !x.c.Hidden).ToList();
            var cols = visible.Select(x => new QueryColumn(x.c.Name, x.c.Type, x.c.Unit, "column", x.c.Description)).ToList();
            var sorted = Sort(matched, (q.Sort ?? Array.Empty<QuerySort>()).Select(o => (s.IndexOf(o.By), o.Desc)).ToList());
            var shown = sorted.Take(limit).Select(r => visible.Select(x => r[x.i]).ToArray()).ToList();
            return new QueryTable(cols, shown, null, rows.Count, matched.Count, matched.Count, 0, matched.Count > limit, notes);
        }

        var groupBy = q.GroupBy ?? Array.Empty<string>();
        var metrics = q.Metrics ?? Array.Empty<QueryMetric>();
        var gIdx = groupBy.Select(s.IndexOf).ToArray();
        var columns = groupBy.Select(g => s.Column(g)!).Select(c => new QueryColumn(c.Name, c.Type, c.Unit, "group", c.Description))
            .Concat(metrics.Select(m => MetricColumn(s, m))).ToList();

        // Groups in first-seen order.
        var groups = new Dictionary<string, (object?[] Key, List<object?[]> Rows)>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var r in matched)
        {
            var key = KeyOf(gIdx.Select(i => r[i]));
            if (!groups.TryGetValue(key, out var g)) { g = (gIdx.Select(i => r[i]).ToArray(), new List<object?[]>()); groups[key] = g; order.Add(key); }
            g.Rows.Add(r);
        }
        // No grouping: one group over everything (even when nothing matched, so counts say 0).
        if (gIdx.Length == 0 && groups.Count == 0) { groups[""] = (Array.Empty<object?>(), new List<object?[]>()); order.Add(""); }

        var result = new List<object?[]>();
        var hidden = 0;
        foreach (var key in order)
        {
            var (k, grp) = groups[key];
            if (TooSmall(s, grp)) { hidden++; continue; }
            result.Add(k.Concat(metrics.Select(m => Compute(s, m, grp))).ToArray());
        }
        if (hidden > 0) notes.Add($"{hidden} group(s) covering fewer than {s.MinGroup!.Min} {s.MinGroup.What} are hidden to protect individuals; they are still in the totals.");

        var keys = (q.Sort ?? Array.Empty<QuerySort>()).Select(o => (columns.FindIndex(c => c.Name == o.By), o.Desc)).ToList();
        if (keys.Count == 0) keys = Enumerable.Range(0, gIdx.Length).Select(i => (i, false)).ToList();
        var ordered = Sort(result, keys);
        var groupCount = ordered.Count;
        var page = ordered.Take(limit).ToList();

        object?[]? totals = null;
        if (gIdx.Length > 0 && metrics.Count > 0)
            totals = TooSmall(s, matched) ? null : groupBy.Select(_ => (object?)null).Concat(metrics.Select(m => Compute(s, m, matched))).ToArray();
        if (gIdx.Length > 0 && metrics.Count > 0 && totals is null) notes.Add($"Totals are hidden: the whole result covers fewer than {s.MinGroup!.Min} {s.MinGroup.What}.");
        return new QueryTable(columns, page, totals, rows.Count, matched.Count, groupCount, hidden, groupCount > limit, notes);
    }

    // ── Metrics ────────────────────────────────────────────────────────────

    private static QueryColumn MetricColumn(CatalogSource s, QueryMetric m)
    {
        if (!string.IsNullOrWhiteSpace(m.Ratio))
        {
            var r = s.Ratio(m.Ratio.Trim())!;
            return new QueryColumn(NameOf(m), ColumnTypes.Number, r.Unit, "metric", r.Description);
        }
        var agg = m.Agg!.Trim();
        var c = m.Column is null ? null : s.Column(m.Column.Trim());
        var type = agg is Aggs.Min or Aggs.Max && c?.Type == ColumnTypes.Date ? ColumnTypes.Date : ColumnTypes.Number;
        var unit = agg is Aggs.Count or Aggs.CountDistinct ? (c is null ? "rows" : "distinct values") : c?.Unit;
        var def = c is null ? "Number of rows." : agg switch
        {
            Aggs.Sum => $"Sum of {c.Name} (empty values skipped).",
            Aggs.Avg => $"Average of {c.Name} over rows where it has a value.",
            Aggs.Min => $"Smallest {c.Name}.",
            Aggs.Max => $"Largest {c.Name}.",
            Aggs.Count => $"Rows where {c.Name} has a value.",
            _ => $"Distinct values of {c.Name}.",
        };
        return new QueryColumn(NameOf(m), type, unit, "metric", def);
    }

    private static object? Compute(CatalogSource s, QueryMetric m, IReadOnlyList<object?[]> rows)
    {
        if (!string.IsNullOrWhiteSpace(m.Ratio))
        {
            var r = s.Ratio(m.Ratio.Trim())!;
            var basis = r.OnlyRowsWithNumerator && r.Numerator.Column is { } nc ? rows.Where(x => x[s.IndexOf(nc)] is not null).ToList() : rows;
            if (Agg(s, r.Numerator, basis) is not decimal num || Agg(s, r.Denominator, basis) is not decimal den || den == 0) return null;
            return Math.Round(num / den * (decimal)r.Scale, 2, MidpointRounding.AwayFromZero);
        }
        return Agg(s, new MetricSpec(m.Agg!.Trim(), m.Column?.Trim()), rows);
    }

    private static object? Agg(CatalogSource s, MetricSpec spec, IReadOnlyList<object?[]> rows)
    {
        if (spec.Column is null) return (decimal)rows.Count;
        var i = s.IndexOf(spec.Column);
        var values = rows.Select(r => r[i]).Where(v => v is not null).ToList();
        switch (spec.Agg)
        {
            case Aggs.Count: return (decimal)values.Count;
            case Aggs.CountDistinct: return (decimal)values.Select(v => KeyOf(new[] { v })).Distinct(StringComparer.Ordinal).Count();
            case Aggs.Min:
            case Aggs.Max:
                if (values.Count == 0) return null;
                var sorted = values.OrderBy(v => v, Comparer<object?>.Create(CompareValues)).ToList();
                return spec.Agg == Aggs.Min ? sorted[0] : sorted[^1];
        }
        var nums = values.Select(ToDecimal).Where(d => d is not null).Select(d => d!.Value).ToList();
        if (nums.Count == 0) return null;
        return spec.Agg == Aggs.Sum ? nums.Sum() : Math.Round(nums.Sum() / nums.Count, 4, MidpointRounding.AwayFromZero);
    }

    private static bool TooSmall(CatalogSource s, IReadOnlyList<object?[]> rows)
    {
        if (s.MinGroup is not { } rule) return false;
        var i = s.IndexOf(rule.Column);
        if (rule.Distinct) return rows.Select(r => r[i]).Where(v => v is not null).Select(v => KeyOf(new[] { v })).Distinct(StringComparer.Ordinal).Count() < rule.Min;
        return rows.Sum(r => ToDecimal(r[i]) ?? 0m) < rule.Min;
    }

    // ── Filters ────────────────────────────────────────────────────────────

    private static bool Matches(CatalogSource s, object?[] row, QueryFilter f)
    {
        var c = s.Column(f.Column)!;
        var v = row[s.IndexOf(c.Name)];
        var op = f.Op.Trim();
        switch (op)
        {
            case FilterOps.IsNull: return v is null;
            case FilterOps.NotNull: return v is not null;
            case FilterOps.Contains: return v is string str && f.Value is { } needle && str.Contains(needle, StringComparison.OrdinalIgnoreCase);
        }
        var raw = op is FilterOps.In or FilterOps.NotIn ? f.Values! : new[] { f.Value! };
        var targets = raw.Select(x => { TryParse(c.Type, x, out var p); return p; }).ToList();
        return op switch
        {
            FilterOps.Eq => v is not null && CompareValues(v, targets[0]) == 0,
            FilterOps.Neq => v is null || CompareValues(v, targets[0]) != 0,
            FilterOps.In => v is not null && targets.Any(t => CompareValues(v, t) == 0),
            FilterOps.NotIn => v is null || targets.All(t => CompareValues(v, t) != 0),
            FilterOps.Gt => v is not null && CompareValues(v, targets[0]) > 0,
            FilterOps.Gte => v is not null && CompareValues(v, targets[0]) >= 0,
            FilterOps.Lt => v is not null && CompareValues(v, targets[0]) < 0,
            FilterOps.Lte => v is not null && CompareValues(v, targets[0]) <= 0,
            _ => false,
        };
    }

    /// <summary>Reads filter text as a column type: invariant numbers, ISO dates (yyyy-MM-dd), true/false; text as is.</summary>
    public static bool TryParse(string type, string? raw, out object? value)
    {
        value = null;
        if (raw is null) return false;
        var t = raw.Trim();
        switch (type)
        {
            case ColumnTypes.Number:
                if (decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) { value = d; return true; }
                return false;
            case ColumnTypes.Date:
                if (DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) { value = day; return true; }
                return false;
            case ColumnTypes.Boolean:
                if (bool.TryParse(t, out var b)) { value = b; return true; }
                return false;
            default:
                value = raw; return true;
        }
    }

    // ── Ordering and keys ──────────────────────────────────────────────────

    private static List<object?[]> Sort(IReadOnlyList<object?[]> rows, IReadOnlyList<(int Index, bool Desc)> keys)
    {
        if (keys.Count == 0) return rows.ToList();
        var indexed = rows.Select((r, i) => (r, i)).ToList();
        indexed.Sort((a, b) =>
        {
            foreach (var (idx, desc) in keys)
            {
                var (x, y) = (a.r[idx], b.r[idx]);
                if (x is null || y is null)
                {
                    if (x is null && y is null) continue;
                    return x is null ? 1 : -1; // empty values last, either direction
                }
                var c = CompareValues(x, y);
                if (c != 0) return desc ? -c : c;
            }
            return a.i.CompareTo(b.i); // stable
        });
        return indexed.Select(x => x.r).ToList();
    }

    public static int CompareValues(object? a, object? b)
    {
        if (a is null || b is null) return a is null ? (b is null ? 0 : 1) : -1;
        if (ToDecimal(a) is { } x && ToDecimal(b) is { } y) return x.CompareTo(y);
        if (a is DateOnly da && b is DateOnly db) return da.CompareTo(db);
        if (a is bool ba && b is bool bb) return ba.CompareTo(bb);
        return string.Compare(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }

    private static decimal? ToDecimal(object? v) => v switch
    {
        decimal d => d,
        int i => i,
        long l => l,
        double db when !double.IsNaN(db) && !double.IsInfinity(db) => (decimal)db,
        float f when !float.IsNaN(f) && !float.IsInfinity(f) => (decimal)f,
        _ => null,
    };

    private static string KeyOf(IEnumerable<object?> values)
    {
        var sb = new StringBuilder();
        foreach (var v in values)
        {
            sb.Append(v switch
            {
                null => "n:",
                DateOnly d => "d:" + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                bool b => "b:" + b,
                // 1, 1.0 and 1.00 are one key: dividing by 1.000… drops trailing zeros.
                _ when ToDecimal(v) is { } n => "m:" + (n / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture),
                _ => "s:" + Convert.ToString(v, CultureInfo.InvariantCulture)!.ToUpperInvariant(),
            });
            sb.Append('\u001f');
        }
        return sb.ToString();
    }

    private static string Join(IEnumerable<string> xs) => string.Join(", ", xs);
}
