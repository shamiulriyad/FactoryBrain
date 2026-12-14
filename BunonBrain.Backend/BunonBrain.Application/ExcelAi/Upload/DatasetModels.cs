namespace BunonBrain.Application.ExcelAi.Upload;

// What is stored for an uploaded dataset (as JSON in excel_ai_datasets) and
// returned by the API. Messages are i18n codes with parameters. Row numbers
// are the sheet's own, so a person can find the cell in Excel.

/// <summary>A count of cells or rows with a problem, with the first few sheet row numbers.</summary>
public sealed record IssueCount(string Code, int Count, IReadOnlyList<int> Rows);

/// <summary>A sheet of the workbook: parsed, or set aside and why (hidden, chart, empty).</summary>
public sealed record SheetInfo(string Name, bool Hidden, bool Parsed, string? SkipReason, int? HeaderRow, int HeaderRows, int Rows, int Columns);

/// <summary>
/// One column after type detection. <see cref="Type"/> is <c>string</c>, <c>number</c>, <c>date</c> or <c>boolean</c>;
/// <see cref="EmptyRate"/> is a fraction 0–1 rounded to 4 places. Min and max are invariant text (numbers, yyyy-MM-dd dates).
/// Samples are up to three different values, for the person (the assistant gets masked samples).
/// </summary>
public sealed record ColumnProfile(
    string Name, string Letter, string Type, string? Unit,
    int Filled, int Empty, decimal EmptyRate, int Distinct, bool DistinctCapped,
    string? Min, string? Max, IReadOnlyList<string> Samples, IReadOnlyList<IssueCount> Issues);

/// <summary>A proposed column → concept mapping: <see cref="Confidence"/> is <c>high</c> (the header is a known name) or <c>medium</c> (it contains one).</summary>
public sealed record MappingProposal(string Column, string Concept, string Confidence, string MatchedName);

/// <summary>A parsed sheet's profile and the proposed mapping.</summary>
public sealed record SheetProfile(
    string Sheet, int? HeaderRow, int HeaderRows, int Rows,
    IReadOnlyList<ColumnProfile> Columns,
    IssueCount? DuplicateRows,
    IReadOnlyList<int> TotalsRowsExcluded,
    int RepeatedHeadersSkipped,
    IReadOnlyList<DatasetNote> Notes,
    IReadOnlyList<MappingProposal> Proposed);

/// <summary>
/// The whole file's profile. <see cref="Scan"/> is <c>clean</c> or <c>not_configured</c> (no malware scanner on
/// this server: the file was checked for type, macros and structure only).
/// </summary>
public sealed record DatasetProfile(
    string Kind, string FileHash, string Scan, string? ScanEngine,
    IReadOnlyList<SheetProfile> Sheets, IReadOnlyList<DatasetNote> Notes, DateTimeOffset ProfiledAt);

/// <summary>
/// A mapped column's quality. <see cref="Status"/>: <c>ok</c>; <c>warning</c> (analyses go ahead and say so);
/// <c>blocking</c> (analyses that need this column stop and ask the person first).
/// </summary>
public sealed record QualityColumn(string Column, string Concept, string Status, int Empty, int Invalid, int OutOfRange, IReadOnlyList<IssueCount> Issues);

/// <summary>The data-quality report for a sheet under its confirmed mapping.</summary>
public sealed record QualityReport(
    string Sheet, int Rows, string Status,
    IReadOnlyList<QualityColumn> Columns,
    IssueCount? DuplicateRows,
    IReadOnlyList<string> KeyColumns,
    IssueCount? DuplicateKeys,
    IReadOnlyList<DatasetNote> Notes);

/// <summary>A sheet's confirmed mapping: column name → concept id.</summary>
public sealed record SheetMapping(string Sheet, IReadOnlyDictionary<string, string> Columns, DateTimeOffset ConfirmedAt, string ConfirmedBy, QualityReport Quality);

public sealed record DatasetMapping(IReadOnlyList<SheetMapping> Sheets)
{
    public static readonly DatasetMapping Empty = new(Array.Empty<SheetMapping>());
}

/// <summary>A parsed sheet's column (name, type, unit).</summary>
public sealed record ParsedColumn(string Name, string Type, string? Unit);

/// <summary>
/// A parsed sheet, ready for the query engine: one value per column per row, typed as the column
/// (decimal, DateOnly, string, bool or null). <see cref="SourceRows"/> are the sheet's row numbers.
/// </summary>
public sealed record ParsedSheet(string Name, IReadOnlyList<ParsedColumn> Columns, IReadOnlyList<int> SourceRows, IReadOnlyList<object?[]> Rows);

/// <summary>Quality status values.</summary>
public static class QualityStatus
{
    public const string Ok = "ok";
    public const string Warning = "warning";
    public const string Blocking = "blocking";

    public static string Worst(IEnumerable<string> statuses)
    {
        var all = statuses.ToList();
        return all.Contains(Blocking) ? Blocking : all.Contains(Warning) ? Warning : Ok;
    }
}
