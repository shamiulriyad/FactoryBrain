namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>
/// A CSV file as one sheet of text cells (RFC 4180: quoted fields, doubled
/// quotes, line breaks inside quotes). The delimiter (comma, semicolon, tab or
/// pipe) is the one that splits the first lines most consistently. Text is
/// kept exactly as written (Bangla included); numbers and dates are worked out
/// later per column. Nothing in a cell is ever executed or evaluated. Pure.
/// </summary>
public static class CsvParser
{
    public const string SheetName = "CSV";
    public const int MaxCellChars = 32_767;
    private static readonly char[] Delimiters = { ',', ';', '\t', '|' };

    public static RawWorkbook Parse(byte[] content, ParseLimits limits) => Parse(FileGuard.DecodeCsv(content), limits);

    public static RawWorkbook Parse(string text, ParseLimits limits)
    {
        var delimiter = DetectDelimiter(text);
        var rows = new List<RawRow>();
        var notes = new List<DatasetNote>();
        long cells = 0;
        var line = 1;
        var current = new List<RawCell>();
        var field = new System.Text.StringBuilder();
        var quoted = false;
        var rowStart = 1;
        var truncated = false;

        void EndField()
        {
            if (current.Count >= limits.MaxColumns && field.ToString().Trim().Length > 0)
                throw new UploadRejectedException(RejectCodes.TooManyColumns, "The file has more columns than allowed.", P("max", limits.MaxColumns));
            if (current.Count < limits.MaxColumns || field.Length == 0)
            {
                var v = field.ToString();
                if (v.Length > MaxCellChars) { v = v[..MaxCellChars]; truncated = true; }
                current.Add(RawCell.OfText(v.Trim().Length == 0 ? null : v.Trim()));
            }
            field.Clear();
        }

        void EndRow()
        {
            EndField();
            var last = current.FindLastIndex(c => !c.IsEmpty);
            if (last >= 0)
            {
                if (rows.Count >= limits.MaxRows)
                    throw new UploadRejectedException(RejectCodes.TooManyRows, "The file has more rows than allowed.", P("max", limits.MaxRows));
                cells += last + 1;
                if (cells > limits.MaxCells)
                    throw new UploadRejectedException(RejectCodes.TooManyCells, "The file has more cells than can be analysed at once.", P("max", limits.MaxCells));
                rows.Add(new RawRow(rowStart, current.Take(last + 1).ToArray()));
            }
            current = new List<RawCell>();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else
                {
                    if (c == '\n') line++;
                    if (field.Length <= MaxCellChars) field.Append(c);
                }
                continue;
            }
            if (c == '"' && field.ToString().Trim().Length == 0) { field.Clear(); quoted = true; }
            else if (c == delimiter) EndField();
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                EndRow();
                line++;
                rowStart = line;
            }
            else if (field.Length <= MaxCellChars) field.Append(c);
        }
        if (field.Length > 0 || current.Count > 0) EndRow();

        if (truncated) notes.Add(DatasetNote.Of("long_text_cut", ("max", MaxCellChars)));
        if (delimiter != ',') notes.Add(DatasetNote.Of("csv_delimiter", ("delimiter", delimiter == '\t' ? "tab" : delimiter.ToString())));
        return new RawWorkbook(FileGuard.Csv, new[] { new RawSheet(SheetName, false, rows, new List<CellRange>()) }, notes);
    }

    /// <summary>The delimiter that splits the first 20 lines (outside quotes) into the same, largest number of fields.</summary>
    public static char DetectDelimiter(string text)
    {
        var lines = new List<string>();
        var sb = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            if (!quoted && (c == '\n' || c == '\r'))
            {
                if (sb.ToString().Trim().Length > 0) lines.Add(sb.ToString());
                sb.Clear();
                if (lines.Count >= 20) break;
                continue;
            }
            sb.Append(c);
        }
        if (sb.ToString().Trim().Length > 0 && lines.Count < 20) lines.Add(sb.ToString());
        if (lines.Count == 0) return ',';

        var best = ',';
        var bestScore = -1.0;
        foreach (var d in Delimiters)
        {
            var counts = lines.Select(l => CountOutsideQuotes(l, d)).ToList();
            if (counts.Max() == 0) continue;
            var mode = counts.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First();
            // Share of lines with the most common count, weighted by how many fields it gives.
            var score = (double)mode.Count() / counts.Count * 1000 + mode.Key;
            if (score > bestScore) { bestScore = score; best = d; }
        }
        return best;
    }

    private static int CountOutsideQuotes(string line, char d)
    {
        var n = 0; var q = false;
        foreach (var c in line)
        {
            if (c == '"') q = !q;
            else if (c == d && !q) n++;
        }
        return n;
    }

    private static Dictionary<string, string> P(string k, long v) => new() { [k] = v.ToString(System.Globalization.CultureInfo.InvariantCulture) };
}
