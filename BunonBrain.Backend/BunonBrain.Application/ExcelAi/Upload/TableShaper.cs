using System.Text.RegularExpressions;

namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>A column of a shaped sheet: its header text and spreadsheet letter.</summary>
public sealed record ShapedColumn(string Name, string Letter, int Index);

/// <summary>One data row: the sheet's row number and one cell per column.</summary>
public sealed record ShapedRow(int SourceRow, RawCell[] Cells);

/// <summary>A sheet as a table: header found, merged cells filled, title, totals and repeated header rows set aside.</summary>
public sealed record ShapedTable(
    string Sheet,
    int? HeaderRow,
    int HeaderRows,
    IReadOnlyList<ShapedColumn> Columns,
    IReadOnlyList<ShapedRow> Rows,
    IReadOnlyList<int> TotalsRows,
    int RepeatedHeaders,
    IReadOnlyList<DatasetNote> Notes);

/// <summary>
/// Finds the table in a sheet. Merged cells take the value of their top-left
/// cell. The header is the first of the top 30 rows that is mostly text,
/// spans at least half the width of the rows below it, and has two or more
/// cells (so a title row above it is skipped). A second header row is joined
/// to the first ("Quantity / Ordered") when the first has merged cells or gaps
/// above it and the row after it holds data. Rows whose first cell says
/// "Total", "Grand total", "মোট" and so on are set aside (they would double
/// count), as are repeats of the header. Pure.
/// </summary>
public static class TableShaper
{
    public const int HeaderSearchRows = 30;
    public const long MaxMergeFill = 2_000_000;

    private static readonly Regex TotalsRx = new(@"^(grand\s*|sub\s*-?\s*)?totals?(\s+(qty|quantity|pcs|amount|value))?\s*[:\-]?$|^(মোট|সর্বমোট|সর্ব\s*মোট|সাবটোটাল)\s*[:\-]?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static ShapedTable Shape(RawSheet sheet)
    {
        var notes = new List<DatasetNote>();
        var rows = sheet.Rows.Select(r => new RawRow(r.Number, (RawCell[])r.Cells.Clone())).ToList();
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Cells.Length);
        var mergedHeaderRows = FillMerges(rows, sheet.Merges, width, notes);

        if (rows.Count == 0)
            return new ShapedTable(sheet.Name, null, 0, Array.Empty<ShapedColumn>(), Array.Empty<ShapedRow>(), Array.Empty<int>(), 0, notes);

        var headerIdx = FindHeader(rows);
        string[] names;
        int dataStart, headerRows = 0;
        int? headerRow = null;
        if (headerIdx < 0)
        {
            names = Enumerable.Range(0, width).Select(i => $"Column {Letter(i)}").ToArray();
            dataStart = 0;
            notes.Add(DatasetNote.Of("no_header_row"));
        }
        else
        {
            var head = rows[headerIdx];
            headerRow = head.Number;
            headerRows = 1;
            names = Enumerable.Range(0, width).Select(i => HeaderText(head.Cells, i)).ToArray();
            dataStart = headerIdx + 1;
            if (headerIdx > 0) notes.Add(DatasetNote.Of("rows_above_header_skipped", ("count", headerIdx), ("headerRow", head.Number)));

            if (IsSecondHeader(rows, headerIdx, mergedHeaderRows.Contains(head.Number)))
            {
                var second = rows[headerIdx + 1];
                for (var i = 0; i < width; i++)
                {
                    var top = names[i];
                    var bottom = HeaderText(second.Cells, i);
                    names[i] = top.Length > 0 && bottom.Length > 0 && !string.Equals(top, bottom, StringComparison.OrdinalIgnoreCase) ? $"{top} / {bottom}"
                        : top.Length > 0 ? top : bottom;
                }
                headerRows = 2;
                dataStart = headerIdx + 2;
                notes.Add(DatasetNote.Of("two_row_header", ("rows", $"{head.Number}-{second.Number}")));
            }
        }

        // Columns: drop those with neither a header nor any data; name the rest.
        var used = new bool[width];
        for (var i = 0; i < width; i++) used[i] = names[i].Length > 0;
        foreach (var r in rows.Skip(dataStart))
            for (var i = 0; i < r.Cells.Length; i++) if (!r.Cells[i].IsEmpty) used[i] = true;
        var columns = new List<ShapedColumn>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < width; i++)
        {
            if (!used[i]) continue;
            var name = names[i].Length > 0 ? names[i] : $"Column {Letter(i)}";
            if (seen.TryGetValue(name, out var n)) { seen[name] = n + 1; name = $"{name} ({n + 1})"; }
            else seen[name] = 1;
            columns.Add(new ShapedColumn(name, Letter(i), i));
        }

        var data = new List<ShapedRow>();
        var totals = new List<int>();
        var repeated = 0;
        var headerSet = names.Where(n => n.Length > 0).Select(n => n.ToLowerInvariant()).ToHashSet();
        foreach (var r in rows.Skip(dataStart))
        {
            if (IsTotals(r)) { totals.Add(r.Number); continue; }
            if (headerSet.Count >= 2 && IsRepeatedHeader(r, headerSet)) { repeated++; continue; }
            var cells = columns.Select(c => c.Index < r.Cells.Length ? r.Cells[c.Index] : RawCell.Empty).ToArray();
            if (cells.All(c => c.IsEmpty)) continue;
            data.Add(new ShapedRow(r.Number, cells));
        }
        if (totals.Count > 0) notes.Add(DatasetNote.Of("totals_rows_excluded", ("count", totals.Count), ("rows", string.Join(", ", totals.Take(5)))));
        if (repeated > 0) notes.Add(DatasetNote.Of("repeated_headers_skipped", ("count", repeated)));
        return new ShapedTable(sheet.Name, headerRow, headerRows, columns, data, totals, repeated, notes);
    }

    /// <summary>Spreadsheet column letters: 0 → A, 25 → Z, 26 → AA.</summary>
    public static string Letter(int index)
    {
        var s = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    /// <summary>Copies each merged range's top-left value into the range. Returns the rows that are part of a merge.</summary>
    private static HashSet<int> FillMerges(List<RawRow> rows, List<CellRange> merges, int width, List<DatasetNote> notes)
    {
        var across = new HashSet<int>();
        if (merges.Count == 0 || rows.Count == 0) return across;
        var byNumber = new Dictionary<int, int>();
        for (var i = 0; i < rows.Count; i++) byNumber[rows[i].Number] = i;
        long filled = 0;
        foreach (var m in merges)
        {
            if (!byNumber.TryGetValue(m.Row1, out var topIdx)) continue;
            var top = rows[topIdx];
            if (m.Col1 >= top.Cells.Length) continue;
            var v = top.Cells[m.Col1];
            if (v.IsEmpty) continue;
            var c2 = Math.Min(m.Col2, Math.Max(width - 1, m.Col1));
            if (c2 > m.Col1 || m.Row2 > m.Row1) for (var rn = m.Row1; rn <= m.Row2; rn++) across.Add(rn);
            for (var rn = m.Row1; rn <= m.Row2; rn++)
            {
                if (!byNumber.TryGetValue(rn, out var idx)) continue;
                var row = rows[idx];
                if (row.Cells.Length <= c2)
                {
                    var grown = new RawCell[c2 + 1];
                    Array.Copy(row.Cells, grown, row.Cells.Length);
                    row = rows[idx] = row with { Cells = grown };
                }
                for (var c = m.Col1; c <= c2; c++)
                {
                    if (rn == m.Row1 && c == m.Col1) continue;
                    row.Cells[c] = v;
                    if (++filled > MaxMergeFill)
                    {
                        notes.Add(DatasetNote.Of("merged_cells_partly_filled"));
                        return across;
                    }
                }
            }
        }
        if (filled > 0) notes.Add(DatasetNote.Of("merged_cells_filled", ("count", merges.Count)));
        return across;
    }

    private static bool IsTextish(RawCell c) =>
        c.Kind == CellKind.Text && !ValueNormalizer.TryNumber(c.Text, out _, out _) && !ValueNormalizer.TryDate(c.Text, DateOrder.Dmy, out _, out _);

    private static bool IsDataish(RawCell c) =>
        c.Kind is CellKind.Number or CellKind.Date or CellKind.Boolean || (c.Kind == CellKind.Text && !IsTextish(c));

    private static int NonEmpty(RawRow r) => r.Cells.Count(c => !c.IsEmpty);

    private static int FindHeader(List<RawRow> rows)
    {
        var limit = Math.Min(rows.Count, HeaderSearchRows);
        for (var i = 0; i < limit; i++)
        {
            var r = rows[i];
            var filled = NonEmpty(r);
            if (filled < 2) continue;
            var text = r.Cells.Count(IsTextish);
            if (text < 0.8 * filled) continue;
            var below = rows.Skip(i + 1).Take(10).Select(NonEmpty).ToList();
            if (below.Count > 0 && filled < 0.5 * below.Max()) continue;
            return i;
        }
        return -1;
    }

    private static bool IsSecondHeader(List<RawRow> rows, int headerIdx, bool headerHasMerge)
    {
        if (headerIdx + 2 >= rows.Count) return false;
        var head = rows[headerIdx];
        var next = rows[headerIdx + 1];
        var after = rows[headerIdx + 2];
        if (next.Number != head.Number + 1) return false;
        var filled = NonEmpty(next);
        if (filled == 0 || next.Cells.Count(IsTextish) < 0.8 * filled) return false;
        if (!after.Cells.Any(IsDataish)) return false;
        if (headerHasMerge) return true;
        // Gaps in the first header row with labels under them: a grouped header without merges.
        for (var i = 0; i < next.Cells.Length; i++)
            if (!next.Cells[i].IsEmpty && (i >= head.Cells.Length || head.Cells[i].IsEmpty)) return true;
        return false;
    }

    private static string HeaderText(RawCell[] cells, int i)
    {
        if (i >= cells.Length) return "";
        var c = cells[i];
        var s = c.Kind switch
        {
            CellKind.Text => c.Text ?? "",
            CellKind.Number => c.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            CellKind.Date => c.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            CellKind.Boolean => c.Bool ? "TRUE" : "FALSE",
            _ => "",
        };
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 120 ? s[..120] : s;
    }

    private static bool IsTotals(RawRow r)
    {
        var first = r.Cells.FirstOrDefault(c => !c.IsEmpty);
        return first.Kind == CellKind.Text && TotalsRx.IsMatch(first.Text!.Trim());
    }

    private static bool IsRepeatedHeader(RawRow r, HashSet<string> header)
    {
        var texts = r.Cells.Where(c => c.Kind == CellKind.Text).Select(c => Regex.Replace(c.Text!, @"\s+", " ").Trim().ToLowerInvariant()).ToList();
        var filled = NonEmpty(r);
        return filled >= 2 && texts.Count == filled && texts.Count(header.Contains) >= 0.8 * filled;
    }
}
