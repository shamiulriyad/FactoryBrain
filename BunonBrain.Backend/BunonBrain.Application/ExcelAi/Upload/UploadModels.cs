namespace BunonBrain.Application.ExcelAi.Upload;

// The pipeline for uploaded sheets: FileGuard (type, signature, macros, zip
// bomb, XML entities) → malware scan hook → parse (xlsx reader / CsvParser)
// → TableShaper (header, merged cells, totals rows) → DatasetProfiler (types,
// quality) → ColumnMapper (proposed mapping). Formulas are never evaluated:
// only cached values are read. Uploaded content is untrusted data (XL-05).

/// <summary>What one cell holds after reading, before the column's type is decided.</summary>
public enum CellKind : byte { Empty, Text, Number, Boolean, Date, Error, Uncalculated }

/// <summary>
/// One cell. <see cref="Unit"/> is <c>%</c> for a percent-formatted number (already ×100) or a
/// currency code for a currency-formatted one. <see cref="Date"/> is the factory's local date and time
/// (Excel stores no time zone; Asia/Dhaka is assumed).
/// </summary>
public readonly record struct RawCell(CellKind Kind, string? Text = null, decimal Number = 0, DateTime Date = default, bool Bool = false,
    string? Unit = null, bool HasTime = false)
{
    public static readonly RawCell Empty = new(CellKind.Empty);
    public bool IsEmpty => Kind == CellKind.Empty;
    public static RawCell OfText(string? s) => string.IsNullOrWhiteSpace(s) ? Empty : new RawCell(CellKind.Text, s);
}

/// <summary>A row that has at least one cell; <see cref="Number"/> is the sheet's 1-based row number.</summary>
public sealed record RawRow(int Number, RawCell[] Cells);

/// <summary>A merged range (rows 1-based, columns 0-based, inclusive).</summary>
public readonly record struct CellRange(int Row1, int Col1, int Row2, int Col2);

public sealed record RawSheet(string Name, bool Hidden, List<RawRow> Rows, List<CellRange> Merges, string? SkipReason = null);

/// <summary>A read workbook (<c>xlsx</c>) or CSV file (one sheet).</summary>
public sealed record RawWorkbook(string Kind, IReadOnlyList<RawSheet> Sheets, IReadOnlyList<DatasetNote> Notes);

/// <summary>Limits while reading (the factory's settings, plus a server cap on cells).</summary>
public sealed record ParseLimits(int MaxSheets, int MaxRows, int MaxColumns, long MaxCells)
{
    /// <summary>Server protection: cells held in memory for one file, whatever the settings.</summary>
    public const long HardMaxCells = 4_000_000;

    public static ParseLimits From(ExcelAiLimits l) => new(l.MaxSheets, l.MaxRows, l.MaxColumns, HardMaxCells);
}

/// <summary>A message for the person, as an i18n code with parameters (never free text: XL-08).</summary>
public sealed record DatasetNote(string Code, IReadOnlyDictionary<string, string>? Params = null)
{
    public static DatasetNote Of(string code, params (string Key, object Value)[] p) =>
        new(code, p.Length == 0 ? null : p.ToDictionary(x => x.Key, x => Convert.ToString(x.Value, System.Globalization.CultureInfo.InvariantCulture) ?? ""));
}

/// <summary>The file was refused; <see cref="Code"/> is the error code (and i18n key).</summary>
public sealed class UploadRejectedException(string code, string message, IReadOnlyDictionary<string, string>? parameters = null) : Exception(message)
{
    public string Code { get; } = code;
    public IReadOnlyDictionary<string, string>? Parameters { get; } = parameters;
}

/// <summary>Reject codes (stable API values; the UI translates <c>excelAi.reject.&lt;code&gt;</c>).</summary>
public static class RejectCodes
{
    public const string UnsupportedType = "unsupported_type";
    public const string MacroEnabled = "macro_enabled";
    public const string LegacyXls = "legacy_xls";
    public const string PasswordProtected = "password_protected";
    public const string TypeMismatch = "type_mismatch";
    public const string Executable = "executable";
    public const string FileTooLarge = "file_too_large";
    public const string EmptyFile = "empty_file";
    public const string ZipBomb = "zip_bomb";
    public const string XmlEntities = "xml_entities";
    public const string CorruptFile = "corrupt_file";
    public const string CsvNotUtf8 = "csv_not_utf8";
    public const string TooManySheets = "too_many_sheets";
    public const string TooManyRows = "too_many_rows";
    public const string TooManyColumns = "too_many_columns";
    public const string TooManyCells = "too_many_cells";
    public const string NoData = "no_data";
    public const string MalwareDetected = "malware_detected";
    public const string ScanFailed = "scan_failed";
}

/// <summary>Column types of a parsed sheet (the same as the catalog's, so the query engine can read uploads).</summary>
public static class DatasetTypes
{
    public const string String = Catalog.ColumnTypes.String;
    public const string Number = Catalog.ColumnTypes.Number;
    public const string Date = Catalog.ColumnTypes.Date;
    public const string Boolean = Catalog.ColumnTypes.Boolean;
}
