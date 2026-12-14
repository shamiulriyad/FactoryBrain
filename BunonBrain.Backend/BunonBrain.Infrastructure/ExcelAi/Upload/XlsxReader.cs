using System.Globalization;
using System.Text.RegularExpressions;
using BunonBrain.Application.ExcelAi.Upload;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace BunonBrain.Infrastructure.ExcelAi.Upload;

/// <summary>
/// Reads an .xlsx workbook that already passed <see cref="FileGuard"/>, with
/// the Open XML SDK's streaming reader. Only cached cell values are read: a
/// formula is never evaluated, and one without a cached value is marked
/// "uncalculated". Number formats decide dates (Excel serials, 1900 or 1904
/// system), percents (×100) and currencies. Hidden and chart sheets are
/// listed but not read. Row, column, sheet and cell limits stop the read
/// early. Never opens external links, OLE objects or macros.
/// </summary>
internal static class XlsxReader
{
    internal enum Fmt : byte { General, Date, Percent, Currency }

    public static RawWorkbook Read(byte[] content, ParseLimits limits)
    {
        SpreadsheetDocument doc;
        var settings = new OpenSettings { AutoSave = false, MaxCharactersInPart = FileGuard.MaxUncompressedBytes };
        // Any failure to open the package (bad zip, missing parts, bad relationships) means a damaged file.
        try { doc = SpreadsheetDocument.Open(new MemoryStream(content, writable: false), false, settings); }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            throw Corrupt();
        }

        using (doc)
        {
            try { return ReadDocument(doc, limits); }
            catch (UploadRejectedException) { throw; }
            catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or IOException or System.Xml.XmlException or InvalidOperationException or FormatException or OverflowException)
            {
                throw Corrupt();
            }
        }
    }

    private static UploadRejectedException Corrupt() => new(RejectCodes.CorruptFile, "The workbook is damaged and can't be opened.");

    private static RawWorkbook ReadDocument(SpreadsheetDocument doc, ParseLimits limits)
    {
        if (doc.DocumentType == SpreadsheetDocumentType.MacroEnabledWorkbook || doc.DocumentType == SpreadsheetDocumentType.MacroEnabledTemplate)
            throw new UploadRejectedException(RejectCodes.MacroEnabled, "This workbook contains macros, which are not accepted.");
        var wb = doc.WorkbookPart ?? throw Corrupt();
        if (wb.VbaProjectPart is not null)
            throw new UploadRejectedException(RejectCodes.MacroEnabled, "This workbook contains macros, which are not accepted.");

        var date1904 = wb.Workbook?.WorkbookProperties?.Date1904?.Value == true;
        var shared = ReadSharedStrings(wb.SharedStringTablePart);
        var formats = ReadFormats(wb.WorkbookStylesPart);
        var sheetElements = wb.Workbook?.Sheets?.Elements<Sheet>().ToList() ?? new List<Sheet>();
        if (sheetElements.Count > limits.MaxSheets)
            throw new UploadRejectedException(RejectCodes.TooManySheets, "The workbook has more sheets than allowed.", P("max", limits.MaxSheets));

        var notes = new List<DatasetNote>();
        var sheets = new List<RawSheet>();
        var budget = new Budget(limits);
        var hidden = new List<string>();
        foreach (var s in sheetElements)
        {
            var name = s.Name?.Value ?? $"Sheet{s.SheetId?.Value}";
            var isHidden = s.State is not null && s.State.Value != SheetStateValues.Visible;
            var part = s.Id?.Value is { } rid ? wb.GetPartById(rid) : null;
            if (part is not WorksheetPart ws) { sheets.Add(new RawSheet(name, isHidden, new(), new(), "not_a_worksheet")); continue; }
            if (isHidden) { hidden.Add(name); sheets.Add(new RawSheet(name, true, new(), new(), "hidden")); continue; }
            sheets.Add(ReadSheet(name, ws, shared, formats, date1904, budget));
        }
        if (hidden.Count > 0) notes.Add(DatasetNote.Of("hidden_sheets_skipped", ("count", hidden.Count), ("sheets", string.Join(", ", hidden))));
        if (budget.Uncalculated > 0) notes.Add(DatasetNote.Of("uncalculated_formulas", ("count", budget.Uncalculated)));
        return new RawWorkbook(FileGuard.Xlsx, sheets, notes);
    }

    private sealed class Budget(ParseLimits limits)
    {
        public ParseLimits Limits { get; } = limits;
        public long Rows;
        public long Cells;
        public int Uncalculated;
    }

    private static RawSheet ReadSheet(string name, WorksheetPart part, IReadOnlyList<string> shared, IReadOnlyList<(Fmt Kind, string? Unit)> formats, bool date1904, Budget budget)
    {
        var rows = new List<RawRow>();
        var merges = new List<CellRange>();
        var cells = new List<RawCell>();
        var rowNumber = 0;
        var nextCol = 0;

        using var reader = OpenXmlReader.Create(part);
        var more = reader.Read();
        while (more)
        {
            if (reader.ElementType == typeof(Row))
            {
                if (reader.IsStartElement)
                {
                    var r = reader.Attributes.FirstOrDefault(a => a.LocalName == "r").Value;
                    rowNumber = int.TryParse(r, NumberStyles.None, CultureInfo.InvariantCulture, out var rn) && rn > 0 ? rn : rowNumber + 1;
                    cells.Clear();
                    nextCol = 0;
                }
                else if (reader.IsEndElement) EndRow();
            }
            else if (reader.ElementType == typeof(Cell) && reader.IsStartElement)
            {
                var cell = (Cell)reader.LoadCurrentElement()!;
                var col = cell.CellReference?.Value is { } refText && TryColumn(refText, out var c) ? c : nextCol;
                nextCol = col + 1;
                var value = ReadCell(cell, shared, formats, date1904, budget);
                if (!value.IsEmpty)
                {
                    if (col >= budget.Limits.MaxColumns)
                        throw new UploadRejectedException(RejectCodes.TooManyColumns, "A sheet has more columns than allowed.", P("max", budget.Limits.MaxColumns));
                    while (cells.Count < col) cells.Add(RawCell.Empty);
                    if (cells.Count == col) cells.Add(value); else cells[col] = value;
                    if (++budget.Cells > budget.Limits.MaxCells)
                        throw new UploadRejectedException(RejectCodes.TooManyCells, "The workbook has more cells than can be analysed at once.", P("max", budget.Limits.MaxCells));
                }
                more = !reader.EOF;
                continue;
            }
            else if (reader.ElementType == typeof(MergeCell) && reader.IsStartElement)
            {
                var mc = (MergeCell)reader.LoadCurrentElement()!;
                if (mc.Reference?.Value is { } refs && TryRange(refs, out var range)) merges.Add(range);
                more = !reader.EOF;
                continue;
            }
            more = reader.Read();
        }
        return new RawSheet(name, false, rows, merges);

        void EndRow()
        {
            var last = cells.FindLastIndex(x => !x.IsEmpty);
            if (last < 0) return;
            if (++budget.Rows > budget.Limits.MaxRows)
                throw new UploadRejectedException(RejectCodes.TooManyRows, "The workbook has more rows than allowed.", P("max", budget.Limits.MaxRows));
            rows.Add(new RawRow(rowNumber, cells.Take(last + 1).ToArray()));
        }
    }

    private static RawCell ReadCell(Cell cell, IReadOnlyList<string> shared, IReadOnlyList<(Fmt Kind, string? Unit)> formats, bool date1904, Budget budget)
    {
        var v = cell.CellValue?.Text;
        var type = cell.DataType?.Value;
        if (cell.CellFormula is not null && string.IsNullOrEmpty(v))
        {
            budget.Uncalculated++;
            return new RawCell(CellKind.Uncalculated);
        }
        if (type == CellValues.SharedString)
        {
            if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) || i < 0 || i >= shared.Count) return new RawCell(CellKind.Error, "#REF");
            return RawCell.OfText(Clip(shared[i]));
        }
        if (type == CellValues.InlineString) return RawCell.OfText(Clip(InlineText(cell.InlineString)));
        if (type == CellValues.String) return RawCell.OfText(Clip(v));
        if (type == CellValues.Boolean) return string.IsNullOrEmpty(v) ? RawCell.Empty : new RawCell(CellKind.Boolean, Bool: v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
        if (type == CellValues.Error) return new RawCell(CellKind.Error, v);
        if (type == CellValues.Date)
            return DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)
                ? new RawCell(CellKind.Date, Date: iso, HasTime: iso.TimeOfDay != TimeSpan.Zero) : RawCell.OfText(v);
        if (string.IsNullOrEmpty(v)) return RawCell.Empty;

        if (!decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? new RawCell(CellKind.Error, "#NUM") : RawCell.OfText(Clip(v));
        var style = (int)(cell.StyleIndex?.Value ?? 0);
        var (kind, unit) = style < formats.Count ? formats[style] : (Fmt.General, null);
        switch (kind)
        {
            case Fmt.Date:
                if (ValueNormalizer.TryFromSerial((double)number, date1904, out var dt))
                    return new RawCell(CellKind.Date, Date: dt, HasTime: dt.TimeOfDay != TimeSpan.Zero);
                if (number >= 0 && number < 1)
                    return RawCell.OfText(TimeSpan.FromDays((double)number).ToString(@"hh\:mm", CultureInfo.InvariantCulture));
                return new RawCell(CellKind.Number, Number: number);
            case Fmt.Percent:
                return new RawCell(CellKind.Number, Number: number * 100m, Unit: "%");
            case Fmt.Currency:
                return new RawCell(CellKind.Number, Number: number, Unit: unit);
            default:
                return new RawCell(CellKind.Number, Number: number);
        }
    }

    private static string? Clip(string? s) => s is null ? null : s.Length <= CsvParser.MaxCellChars ? s : s[..CsvParser.MaxCellChars];

    private static string? InlineText(InlineString? s)
    {
        if (s is null) return null;
        if (s.Text?.Text is { } t) return t;
        return string.Concat(s.Elements<Run>().Select(r => r.Text?.Text));
    }

    private static List<string> ReadSharedStrings(SharedStringTablePart? part)
    {
        var list = new List<string>();
        if (part is null) return list;
        using var reader = OpenXmlReader.Create(part);
        var more = reader.Read();
        while (more)
        {
            if (reader.ElementType == typeof(SharedStringItem) && reader.IsStartElement)
            {
                var item = (SharedStringItem)reader.LoadCurrentElement()!;
                // Plain text, or the runs of rich text; phonetic guides (rPh) are not cell text.
                list.Add(item.Text?.Text ?? string.Concat(item.Elements<Run>().Select(r => r.Text?.Text)));
                more = !reader.EOF;
                continue;
            }
            more = reader.Read();
        }
        return list;
    }

    // Built-in number formats (ECMA-376 18.8.30): dates/times and percents. Others are general for our purpose.
    private static readonly HashSet<uint> BuiltInDates = new() { 14, 15, 16, 17, 18, 19, 20, 21, 22, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 45, 46, 47, 50, 51, 52, 53, 54, 55, 56, 57, 58 };
    private static readonly HashSet<uint> BuiltInPercents = new() { 9, 10 };

    private static List<(Fmt, string?)> ReadFormats(WorkbookStylesPart? part)
    {
        var result = new List<(Fmt, string?)>();
        var sheet = part?.Stylesheet;
        if (sheet is null) return result;
        var custom = sheet.NumberingFormats?.Elements<NumberingFormat>()
            .Where(n => n.NumberFormatId?.Value is not null)
            .GroupBy(n => n.NumberFormatId!.Value)
            .ToDictionary(g => g.Key, g => g.First().FormatCode?.Value ?? "") ?? new Dictionary<uint, string>();
        foreach (var xf in sheet.CellFormats?.Elements<CellFormat>() ?? Enumerable.Empty<CellFormat>())
        {
            var id = xf.NumberFormatId?.Value ?? 0;
            result.Add(custom.TryGetValue(id, out var code) ? Classify(code) : BuiltInDates.Contains(id) ? (Fmt.Date, null) : BuiltInPercents.Contains(id) ? (Fmt.Percent, null) : (Fmt.General, null));
        }
        return result;
    }

    private static readonly Regex Quoted = new("\"[^\"]*\"", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Brackets = new(@"\[[^\]]*\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex CurrencyTag = new(@"\[\$(?<sym>[^\-\]]*)(?:-[^\]]*)?\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>What a custom number format shows: a date/time, a percent, a currency (with its code), or a plain number.</summary>
    internal static (Fmt, string?) Classify(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Equals("General", StringComparison.OrdinalIgnoreCase) || code == "@") return (Fmt.General, null);
        var section = code.Split(';')[0];
        string? currency = null;
        var tag = CurrencyTag.Match(section);
        if (tag.Success) currency = ValueNormalizer.Currency(tag.Groups["sym"].Value);
        foreach (Match q in Quoted.Matches(section))
            currency ??= ValueNormalizer.Currency(q.Value.Trim('"', ' '));
        var bare = Brackets.Replace(Quoted.Replace(section, ""), "");
        bare = Regex.Replace(bare, @"\\.|_.|\*.", "");
        if (bare.Contains('%')) return (Fmt.Percent, null);
        var lower = bare.ToLowerInvariant();
        if (lower.IndexOfAny(new[] { 'd', 'y', 'h', 's' }) >= 0 || (lower.Contains('m') && !lower.Contains('0') && !lower.Contains('#')))
            return (Fmt.Date, null);
        foreach (var sym in new[] { "৳", "$", "€", "£" })
            if (bare.Contains(sym)) currency ??= ValueNormalizer.Currency(sym);
        return currency is null ? (Fmt.General, null) : (Fmt.Currency, currency);
    }

    private static bool TryColumn(string reference, out int col)
    {
        col = 0;
        var i = 0;
        while (i < reference.Length && char.IsAsciiLetter(reference[i]))
        {
            col = col * 26 + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
            if (col > 16_384) return false;
            i++;
        }
        col -= 1;
        return i > 0 && col >= 0;
    }

    private static bool TryRow(string reference, out int row)
    {
        var digits = new string(reference.SkipWhile(char.IsAsciiLetter).ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out row) && row > 0;
    }

    private static bool TryRange(string text, out CellRange range)
    {
        range = default;
        var parts = text.Split(':');
        if (parts.Length != 2 || !TryColumn(parts[0], out var c1) || !TryRow(parts[0], out var r1) || !TryColumn(parts[1], out var c2) || !TryRow(parts[1], out var r2)) return false;
        range = new CellRange(Math.Min(r1, r2), Math.Min(c1, c2), Math.Max(r1, r2), Math.Max(c1, c2));
        return true;
    }

    private static Dictionary<string, string> P(string k, long v) => new() { [k] = v.ToString(CultureInfo.InvariantCulture) };
}
