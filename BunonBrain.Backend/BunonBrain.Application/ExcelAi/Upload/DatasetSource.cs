using System.Text.RegularExpressions;
using BunonBrain.Application.ExcelAi.Catalog;

namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>
/// An uploaded sheet as a query source, so the same tested engine (<see cref="QueryEngine"/>)
/// filters, groups and totals it (XL-02). Mapped columns are named by their concept
/// (<c>quantity</c>, <c>line</c>); the others keep their header. Text columns whose header
/// names a person (name, phone, NID, card…) are marked personal: their values never go to
/// the language model (D-4) and nothing is ranked by them (XL-09).
/// </summary>
public static partial class DatasetSource
{
    public const string Masked = "[hidden]";

    /// <summary>Raw rows shown to the model per result (D-4: at most 20 masked sample rows).</summary>
    public const int ModelRawRows = 20;

    [GeneratedRegex(@"(^|[^\p{L}])(name|names|worker|employee|emp|operator name|card|card no|id card|nid|national id|phone|mobile|cell|email|e-mail|address|father|mother|husband|নাম|মোবাইল|ফোন|ঠিকানা)([^\p{L}]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PersonalHeader();

    // "Style name", "Supplier name" … name things, not people.
    [GeneratedRegex(@"(^|[^\p{L}])(style|buyer|item|product|colou?r|supplier|vendor|factory|line|company|brand|file|sheet|fabric|order|department|machine|defect|operation|process)([^\p{L}]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BusinessHeader();

    /// <summary>A text column that identifies people (by its header); mapped business concepts never are.</summary>
    public static bool LooksPersonal(string header, string type, string? concept) =>
        concept is null && type == DatasetTypes.String && PersonalHeader().IsMatch(header) && !BusinessHeader().IsMatch(header);

    /// <summary>One sheet as a source. Column order follows the sheet, so the parsed rows are used as they are.</summary>
    public static CatalogSource Build(Guid datasetId, string fileName, ParsedSheet sheet, SheetMapping? mapping)
    {
        var byColumn = mapping?.Columns ?? new Dictionary<string, string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        // Concept names first, so a header that happens to equal a concept id can't take it.
        foreach (var c in sheet.Columns) if (byColumn.TryGetValue(c.Name, out var concept)) used.Add(concept);

        var columns = new List<CatalogColumn>(sheet.Columns.Count);
        for (var i = 0; i < sheet.Columns.Count; i++)
        {
            var c = sheet.Columns[i];
            byColumn.TryGetValue(c.Name, out var concept);
            string name;
            if (concept is not null) name = concept;
            else
            {
                name = c.Name;
                if (used.Contains(name)) name = $"{c.Name} ({TableShaper.Letter(i)})";
                used.Add(name);
            }
            var description = concept is null ? $"Column \"{c.Name}\" of the sheet." : $"Column \"{c.Name}\" of the sheet, confirmed as {concept}.";
            columns.Add(new CatalogColumn(name, c.Type, description, Measure: c.Type == DatasetTypes.Number, Unit: c.Unit,
                Personal: LooksPersonal(c.Name, c.Type, concept)));
        }

        return new CatalogSource(
            Id: $"dataset:{datasetId:N}",
            Title: $"{fileName} · {sheet.Name}",
            Description: $"Uploaded file {fileName}, sheet {sheet.Name}.",
            Grain: "one row per data row of the sheet (title, header and total rows left out)",
            Sensitivity: Sensitivity.Operational,
            RequiredAnyOf: Array.Empty<IReadOnlyList<string>>(),
            Scope: "session",
            Columns: columns,
            Ratios: Array.Empty<CatalogRatio>(),
            DateColumn: null,
            PastDays: 0,
            FutureDays: 0,
            MaxPeriodDays: int.MaxValue,
            DefaultLimit: 200,
            PersonLevel: false,
            UsesDataSource: false,
            Definitions: new[] { $"Rows are the sheet's data rows as uploaded in {fileName}; totals rows were left out so nothing is counted twice." });
    }

    /// <summary>The name a query uses for a sheet column (its concept when mapped).</summary>
    public static IReadOnlyDictionary<string, string> QueryNames(CatalogSource source, ParsedSheet sheet)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < sheet.Columns.Count && i < source.Columns.Count; i++) map[sheet.Columns[i].Name] = source.Columns[i].Name;
        return map;
    }
}
