using System.Globalization;

namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>
/// Decides each column's type and turns the cells into typed values: a
/// column is <c>number</c> or <c>date</c> when at least 95% of its filled
/// cells are (text such as "1,200", "৳ 3,500/-", "85%" or "03/04/2026"
/// included), <c>boolean</c> when all are, else <c>string</c>. Cells that
/// don't fit the column's type become empty and are counted, with row numbers,
/// so nothing is dropped silently. Numeric text dates are read day-first
/// (Bangladesh) unless a value proves month-first; when nothing proves either,
/// the profile says it assumed day-first. Pure and deterministic.
/// </summary>
public static class DatasetProfiler
{
    public const decimal TypeShare = 0.95m;
    public const int MaxDistinct = 10_000;
    public const int SampleRows = 5;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static (ParsedSheet Sheet, SheetProfile Profile) Profile(ShapedTable t, string kind)
    {
        var n = t.Rows.Count;
        var parsedColumns = new List<ParsedColumn>();
        var profiles = new List<ColumnProfile>();
        var values = new object?[n][];
        for (var r = 0; r < n; r++) values[r] = new object?[t.Columns.Count];

        for (var c = 0; c < t.Columns.Count; c++)
        {
            var (col, prof) = ProfileColumn(t, c, kind, values);
            parsedColumns.Add(col);
            profiles.Add(prof);
        }

        // Exact duplicate rows (every value equal), after typing.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var dupRows = new List<int>();
        for (var r = 0; r < n; r++)
            if (!seen.Add(Key(values[r]))) dupRows.Add(t.Rows[r].SourceRow);

        var sourceRows = t.Rows.Select(x => x.SourceRow).ToList();
        var profile = new SheetProfile(t.Sheet, t.HeaderRow, t.HeaderRows, n, profiles,
            dupRows.Count == 0 ? null : new IssueCount("duplicate_rows", dupRows.Count, dupRows.Take(SampleRows).ToList()),
            t.TotalsRows, t.RepeatedHeaders, t.Notes, Array.Empty<MappingProposal>());
        return (new ParsedSheet(t.Sheet, parsedColumns, sourceRows, values), profile);
    }

    private enum Guess { Number, Date, Bool, Text }

    private static (ParsedColumn, ColumnProfile) ProfileColumn(ShapedTable t, int c, string kind, object?[][] values)
    {
        var column = t.Columns[c];
        var issues = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        void Issue(string code, int row) { if (!issues.TryGetValue(code, out var l)) issues[code] = l = new List<int>(); l.Add(row); }

        // Day/month order of numeric text dates in this column.
        bool firstOver12 = false, secondOver12 = false;
        var numericTextDates = 0;
        foreach (var row in t.Rows)
        {
            var cell = row.Cells[c];
            if (cell.Kind == CellKind.Text && !ValueNormalizer.TryNumber(cell.Text, out _, out _) && ValueNormalizer.NumericDateParts(cell.Text, out var a, out var b))
            {
                numericTextDates++;
                if (a > 12) firstOver12 = true;
                if (b > 12) secondOver12 = true;
            }
        }
        var order = secondOver12 && !firstOver12 ? DateOrder.Mdy : DateOrder.Dmy;

        // First pass: what each cell could be.
        var guesses = new Guess?[t.Rows.Count];
        int nums = 0, dates = 0, bools = 0, texts = 0;
        for (var r = 0; r < t.Rows.Count; r++)
        {
            var cell = t.Rows[r].Cells[c];
            switch (cell.Kind)
            {
                case CellKind.Empty: continue;
                case CellKind.Error: Issue("error_value", t.Rows[r].SourceRow); continue;
                case CellKind.Uncalculated: Issue("uncalculated_formula", t.Rows[r].SourceRow); continue;
                case CellKind.Number: guesses[r] = Guess.Number; nums++; break;
                case CellKind.Date: guesses[r] = Guess.Date; dates++; break;
                case CellKind.Boolean: guesses[r] = Guess.Bool; bools++; break;
                default:
                    if (ValueNormalizer.TryNumber(cell.Text, out _, out _)) { guesses[r] = Guess.Number; nums++; }
                    else if (ValueNormalizer.TryDate(cell.Text, order, out _, out _)) { guesses[r] = Guess.Date; dates++; }
                    else if (ValueNormalizer.TryBool(cell.Text, out _)) { guesses[r] = Guess.Bool; bools++; }
                    else { guesses[r] = Guess.Text; texts++; }
                    break;
            }
        }
        var total = nums + dates + bools + texts;
        var type = total == 0 ? DatasetTypes.String
            : nums >= TypeShare * total ? DatasetTypes.Number
            : dates >= TypeShare * total ? DatasetTypes.Date
            : bools == total ? DatasetTypes.Boolean
            : DatasetTypes.String;
        if (type == DatasetTypes.Date && numericTextDates > 0)
        {
            if (firstOver12 && secondOver12) Issue("date_order_mixed", 0);
            else if (!firstOver12 && !secondOver12) Issue("date_order_assumed", 0);
        }

        // Second pass: typed values.
        var units = new Dictionary<string, int>(StringComparer.Ordinal);
        var fromText = 0;
        for (var r = 0; r < t.Rows.Count; r++)
        {
            var cell = t.Rows[r].Cells[c];
            var src = t.Rows[r].SourceRow;
            if (guesses[r] is null) { values[r][c] = null; continue; }
            object? v = null;
            switch (type)
            {
                case DatasetTypes.Number:
                    if (cell.Kind == CellKind.Number) { v = cell.Number; if (cell.Unit is { } u) units[u] = units.GetValueOrDefault(u) + 1; }
                    else if (cell.Kind == CellKind.Text && ValueNormalizer.TryNumber(cell.Text, out var d, out var unit))
                    {
                        v = d; fromText++;
                        if (unit is not null) units[unit] = units.GetValueOrDefault(unit) + 1;
                    }
                    break;
                case DatasetTypes.Date:
                    if (cell.Kind == CellKind.Date) { v = DateOnly.FromDateTime(cell.Date); if (cell.HasTime) Issue("time_dropped", src); }
                    else if (cell.Kind == CellKind.Text && !ValueNormalizer.TryNumber(cell.Text, out _, out _) && ValueNormalizer.TryDate(cell.Text, order, out var dt, out var hasTime))
                    {
                        v = DateOnly.FromDateTime(dt);
                        if (hasTime) Issue("time_dropped", src);
                    }
                    break;
                case DatasetTypes.Boolean:
                    v = cell.Kind == CellKind.Boolean ? cell.Bool : ValueNormalizer.TryBool(cell.Text, out var b) ? b : null;
                    break;
                default:
                    v = AsText(cell);
                    break;
            }
            if (v is null) Issue("not_matching_type", src);
            values[r][c] = v;
        }
        string? colUnit = null;
        if (type == DatasetTypes.Number && units.Count > 0)
        {
            if (units.Count == 1) colUnit = units.Keys.First();
            else Issue("mixed_units", 0);
        }
        if (type == DatasetTypes.Number && kind == FileGuard.Xlsx && fromText > 0)
            Issue("numbers_stored_as_text", 0);

        // Statistics.
        var filled = 0;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        var capped = false;
        var samples = new List<string>();
        object? min = null, max = null;
        foreach (var row in values)
        {
            var v = row[c];
            if (v is null) continue;
            filled++;
            var key = Key(v);
            if (distinct.Count < MaxDistinct) { if (distinct.Add(key) && samples.Count < 3) samples.Add(Display(v)); }
            else if (!distinct.Contains(key)) capped = true;
            if (v is decimal or DateOnly)
            {
                if (min is null || Compare(v, min) < 0) min = v;
                if (max is null || Compare(v, max) > 0) max = v;
            }
        }
        var rows = t.Rows.Count;
        var empty = rows - filled;
        var issueList = issues
            .Select(kv => new IssueCount(kv.Key,
                kv.Key == "numbers_stored_as_text" ? fromText : kv.Key is "date_order_assumed" or "date_order_mixed" ? numericTextDates : kv.Key == "mixed_units" ? units.Values.Sum() : kv.Value.Count,
                kv.Value.Where(x => x > 0).Take(SampleRows).ToList()))
            .OrderBy(i => i.Code, StringComparer.Ordinal).ToList();
        var profile = new ColumnProfile(column.Name, column.Letter, type, colUnit, filled, empty,
            rows == 0 ? 0 : Math.Round((decimal)empty / rows, 4, MidpointRounding.AwayFromZero),
            distinct.Count, capped, min is null ? null : Display(min), max is null ? null : Display(max), samples, issueList);
        return (new ParsedColumn(column.Name, type, colUnit), profile);
    }

    private static string? AsText(RawCell c) => c.Kind switch
    {
        CellKind.Text => c.Text,
        CellKind.Number => Norm(c.Number).ToString(Inv) + (c.Unit == "%" ? "%" : ""),
        CellKind.Date => c.HasTime ? c.Date.ToString("yyyy-MM-dd HH:mm", Inv) : c.Date.ToString("yyyy-MM-dd", Inv),
        CellKind.Boolean => c.Bool ? "TRUE" : "FALSE",
        _ => null,
    };

    /// <summary>Removes trailing zeros so 60, 60.0 and 60.00 are the same value.</summary>
    public static decimal Norm(decimal d) => d / 1.0000000000000000000000000000m;

    public static string Display(object v) => v switch
    {
        decimal d => Norm(d).ToString(Inv),
        DateOnly d => d.ToString("yyyy-MM-dd", Inv),
        bool b => b ? "TRUE" : "FALSE",
        _ => v.ToString() ?? "",
    };

    /// <summary>A value's identity text (type-tagged), for distinct counts and duplicates.</summary>
    public static string Key(object? v) => v switch
    {
        null => "∅",
        decimal d => "n:" + Norm(d).ToString(Inv),
        DateOnly d => "d:" + d.ToString("yyyy-MM-dd", Inv),
        bool b => b ? "b:1" : "b:0",
        string s => "s:" + s.Trim().ToLowerInvariant(),
        _ => "o:" + v,
    };

    public static string Key(object?[] row) => string.Join("\u001F", row.Select(Key));

    private static int Compare(object a, object b) => (a, b) switch
    {
        (decimal x, decimal y) => x.CompareTo(y),
        (DateOnly x, DateOnly y) => x.CompareTo(y),
        _ => 0,
    };
}
