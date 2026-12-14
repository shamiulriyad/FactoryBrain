using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace BunonBrain.Infrastructure.ExcelAi.Actions;

/// <summary>A column of an exported table. <c>Type</c>: number, string, date or boolean.</summary>
public sealed record ExportColumn(string Key, string Label, string Type, string? Unit);

/// <summary>An answer's table as exported. Cells are decimal, string, bool or null. <c>Complete</c>: every row of the result is here (totals may then be formulas).</summary>
public sealed record ExportTable(string Title, IReadOnlyList<ExportColumn> Columns, IReadOnlyList<object?[]> Rows, object?[]? Totals, bool Complete,
    IReadOnlyList<string> Notes, string SourceLabel);

public sealed record ExportSource(string Kind, string Name, string Detail);

/// <summary>Everything a workbook holds (section 11.1): results, assumptions and rules, sources and freshness, run info.</summary>
public sealed record ExportModel(
    IReadOnlyList<ExportTable> Tables, IReadOnlyList<string> Assumptions, IReadOnlyList<(string Name, string Value)> Rules,
    IReadOnlyList<ExportSource> Sources, IReadOnlyList<(string Name, string Value)> RunInfo);

/// <summary>
/// Writes an analysis as an .xlsx workbook (OpenXml, D-2). Sheets: <c>Result</c> (one per table: header frozen, units in the
/// header, numbers as numbers, live formulas where they are exact — a total that is the sum of the rows, a utilisation that
/// is new total ÷ capacity), <c>Assumptions &amp; Rules</c>, <c>Sources &amp; Freshness</c>, <c>Run Info</c>.
/// <para>Formula injection: every text cell is an inline string, which Excel never evaluates; text that starts like a
/// formula (<c>= + - @</c>, tab, carriage return) also carries the quote-prefix style, so re-typing or re-saving it as CSV
/// keeps it text. The font is Nirmala UI, which has Bangla glyphs.</para>
/// </summary>
public static class ExcelAiWorkbook
{
    // Cell formats (see Styles): 0 text, 1 header, 2 text that looks like a formula, 3 whole number, 4 decimal, 5 bold whole, 6 bold decimal, 7 bold text.
    private const uint Text = 0, Header = 1, Quoted = 2, Whole = 3, Decimal = 4, BoldWhole = 5, BoldDecimal = 6, BoldText = 7;
    public const string Font = "Nirmala UI";
    private static readonly char[] FormulaStarts = { '=', '+', '-', '@', '\t', '\r' };

    public static bool LooksLikeFormula(string s) => s.Length > 0 && FormulaStarts.Contains(s[0]);

    public static byte[] Build(ExportModel m)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            wb.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();
            var sheets = wb.Workbook.AppendChild(new Sheets());
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint id = 1;

            void Add(string name, SheetData data, double[] widths, bool freeze)
            {
                var part = wb.AddNewPart<WorksheetPart>();
                var ws = new Worksheet();
                if (freeze)
                    ws.Append(new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen })
                        { WorkbookViewId = 0 }));
                if (widths.Length > 0)
                    ws.Append(new Columns(widths.Select((w, i) => new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = w, CustomWidth = true })));
                ws.Append(data);
                part.Worksheet = ws;
                sheets.Append(new Sheet { Id = wb.GetIdOfPart(part), SheetId = id++, Name = Unique(names, name) });
            }

            var n = 0;
            foreach (var t in m.Tables)
            {
                n++;
                Add(n == 1 ? "Result" : $"Result {n}", ResultSheet(t), Widths(t), freeze: true);
            }
            if (m.Tables.Count == 0) Add("Result", Pairs(new[] { ("Result", "This answer has no table.") }), new[] { 24d, 60d }, freeze: false);

            var assumptions = new SheetData();
            assumptions.Append(Row(1, Cell("A", 1, "Assumptions", BoldText)));
            uint r = 2;
            foreach (var a in m.Assumptions) assumptions.Append(Row(r, Cell("A", r++, a, null)));
            r++;
            assumptions.Append(Row(r, Cell("A", r, "Rule", BoldText), Cell("B", r, "Value", BoldText)));
            r++;
            foreach (var (k, v) in m.Rules) { assumptions.Append(Row(r, Cell("A", r, k, null), Cell("B", r, v, null))); r++; }
            Add("Assumptions & Rules", assumptions, new[] { 70d, 30d }, freeze: false);

            var sources = new SheetData();
            sources.Append(Row(1, Cell("A", 1, "Kind", Header), Cell("B", 1, "Source", Header), Cell("C", 1, "Period, freshness, scope", Header)));
            r = 2;
            foreach (var s in m.Sources) { sources.Append(Row(r, Cell("A", r, s.Kind, null), Cell("B", r, s.Name, null), Cell("C", r, s.Detail, null))); r++; }
            Add("Sources & Freshness", sources, new[] { 14d, 48d, 70d }, freeze: true);

            Add("Run Info", Pairs(m.RunInfo), new[] { 24d, 70d }, freeze: false);
            wb.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static SheetData Pairs(IEnumerable<(string Name, string Value)> pairs)
    {
        var data = new SheetData();
        uint r = 1;
        foreach (var (k, v) in pairs) { data.Append(Row(r, Cell("A", r, k, BoldText), Cell("B", r, v, null))); r++; }
        return data;
    }

    private static SheetData ResultSheet(ExportTable t)
    {
        var data = new SheetData();
        var cols = t.Columns;
        data.Append(Row(1, cols.Select((c, i) => Cell(Col(i), 1, c.Unit is null ? c.Label : $"{c.Label} ({c.Unit})", Header)).ToArray()));

        // Utilisation = new total ÷ window capacity × 100, as a live formula when the table has all three.
        int Idx(string key) { for (var i = 0; i < cols.Count; i++) if (cols[i].Key == key) return i; return -1; }
        var (uCol, nCol, cCol) = (Idx("utilization_pct"), Idx("new_total"), Idx("window_capacity"));
        var utilisation = uCol >= 0 && nCol >= 0 && cCol >= 0;

        uint r = 2;
        foreach (var row in t.Rows)
        {
            var cells = new List<Cell>();
            for (var i = 0; i < cols.Count && i < row.Length; i++)
            {
                if (utilisation && i == uCol && Num(row[i]) is { } u && Num(row[nCol]) is not null && Num(row[cCol]) is { } cap && cap != 0)
                {
                    cells.Add(Formula(Col(i), r, $"ROUND({Col(nCol)}{r}/{Col(cCol)}{r}*100,1)", u, bold: false));
                    continue;
                }
                cells.Add(Cell(Col(i), r, row[i], null));
            }
            data.Append(Row(r, cells.ToArray()));
            r++;
        }
        var last = r - 1;
        if (t.Totals is { } totals)
        {
            var cells = new List<Cell>();
            for (var i = 0; i < cols.Count && i < totals.Length; i++)
            {
                var v = totals[i];
                if (i == 0 && v is null) { cells.Add(Cell(Col(i), r, "Total", BoldText)); continue; }
                // A total is a SUM formula only when it is exactly the sum of the rows shown.
                if (Num(v) is { } total && t.Complete && t.Rows.Count > 0 && cols[i].Type == "number"
                    && t.Rows.Sum(x => i < x.Length ? Num(x[i]) ?? 0 : 0) == total && t.Rows.All(x => i < x.Length && (x[i] is null || Num(x[i]) is not null)))
                {
                    cells.Add(Formula(Col(i), r, $"SUM({Col(i)}2:{Col(i)}{last})", total, bold: true));
                    continue;
                }
                cells.Add(Cell(Col(i), r, v, Num(v) is { } d ? (d == decimal.Truncate(d) ? BoldWhole : BoldDecimal) : BoldText));
            }
            data.Append(Row(r, cells.ToArray()));
            r++;
        }
        r++;
        data.Append(Row(r, Cell("A", r, $"{t.Title} · {t.SourceLabel}", null)));
        foreach (var note in t.Notes) { r++; data.Append(Row(r, Cell("A", r, note, null))); }
        return data;
    }

    private static double[] Widths(ExportTable t) => t.Columns.Select((c, i) =>
    {
        var longest = t.Rows.Take(200).Select(x => i < x.Length ? Display(x[i]).Length : 0).DefaultIfEmpty(0).Max();
        var header = c.Label.Length + (c.Unit is null ? 0 : c.Unit.Length + 3);
        return Math.Clamp(Math.Max(longest, header) + 2, 8, 60d);
    }).ToArray();

    private static string Display(object? v) => v switch
    {
        null => "",
        decimal d => d.ToString("#,##0.##", CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    private static decimal? Num(object? v) => v switch { decimal d => d, int i => i, long l => l, double x when double.IsFinite(x) => (decimal)x, _ => null };

    private static Row Row(uint index, params Cell[] cells)
    {
        var row = new Row { RowIndex = index };
        row.Append(cells);
        return row;
    }

    /// <summary>A value cell: numbers as numbers, text always as an inline string (never evaluated).</summary>
    private static Cell Cell(string col, uint row, object? value, uint? style)
    {
        var c = new Cell { CellReference = $"{col}{row}" };
        switch (value)
        {
            case null:
                if (style is { } s0) c.StyleIndex = s0;
                return c;
            case bool b:
                c.DataType = CellValues.Boolean;
                c.CellValue = new CellValue(b ? "1" : "0");
                if (style is { } s1) c.StyleIndex = s1;
                return c;
        }
        if (Num(value) is { } d)
        {
            c.CellValue = new CellValue(d.ToString(CultureInfo.InvariantCulture));
            c.StyleIndex = style ?? (d == decimal.Truncate(d) ? Whole : Decimal);
            return c;
        }
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        c.DataType = CellValues.InlineString;
        c.InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(text) { Space = SpaceProcessingModeValues.Preserve });
        c.StyleIndex = LooksLikeFormula(text) ? Quoted : style ?? Text;
        return c;
    }

    private static Cell Formula(string col, uint row, string formula, decimal cached, bool bold) => new()
    {
        CellReference = $"{col}{row}",
        CellFormula = new CellFormula(formula),
        CellValue = new CellValue(cached.ToString(CultureInfo.InvariantCulture)),
        StyleIndex = cached == decimal.Truncate(cached) ? (bold ? BoldWhole : Whole) : (bold ? BoldDecimal : Decimal),
    };

    private static string Col(int index)
    {
        var s = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    private static string Unique(HashSet<string> used, string name)
    {
        var clean = new string(name.Where(ch => ch is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\')).ToArray()).Trim();
        if (clean.Length == 0) clean = "Sheet";
        if (clean.Length > 31) clean = clean[..31];
        var candidate = clean;
        for (var i = 2; !used.Add(candidate); i++) candidate = $"{clean[..Math.Min(clean.Length, 27)]} ({i})";
        return candidate;
    }

    private static Stylesheet Styles()
    {
        DocumentFormat.OpenXml.Spreadsheet.Font F(bool bold)
        {
            var f = new DocumentFormat.OpenXml.Spreadsheet.Font();
            if (bold) f.Append(new Bold());
            f.Append(new FontSize { Val = 11 }, new FontName { Val = Font });
            return f;
        }
        var fonts = new Fonts(F(false), F(true)) { Count = 2 };
        var fills = new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FFE8EEF4" }) { PatternType = PatternValues.Solid })) { Count = 3 };
        var borders = new Borders(new Border()) { Count = 1 };
        var formats = new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "#,##0.##########" }) { Count = 1 };
        CellFormat Xf(uint font, uint numFmt, uint fill = 0, bool quote = false) => new()
        {
            FontId = font, FillId = fill, BorderId = 0, NumberFormatId = numFmt, ApplyFont = font > 0, ApplyFill = fill > 0, ApplyNumberFormat = numFmt > 0,
            QuotePrefix = quote ? true : null,
        };
        var xfs = new CellFormats(
            Xf(0, 0),            // 0 text
            Xf(1, 0, fill: 2),   // 1 header
            Xf(0, 49, quote: true), // 2 text that looks like a formula: text format + quote prefix
            Xf(0, 3),            // 3 #,##0
            Xf(0, 164),          // 4 decimal
            Xf(1, 3),            // 5 bold #,##0
            Xf(1, 164),          // 6 bold decimal
            Xf(1, 0)) { Count = 8 }; // 7 bold text
        return new Stylesheet(formats, fonts, fills, borders, new CellStyleFormats(new CellFormat()) { Count = 1 }, xfs);
    }
}
