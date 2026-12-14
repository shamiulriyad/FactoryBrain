using System.Text.RegularExpressions;

namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>
/// A BunonBrain concept a sheet column can stand for. <see cref="Type"/> is the column type it needs
/// (a <c>string</c> concept also takes number columns: codes such as PO 45001). <see cref="Min"/> and
/// <see cref="Max"/> bound valid numbers; <see cref="Key"/> concepts make analyses stop when mostly empty.
/// </summary>
public sealed record DatasetConcept(string Id, string Type, IReadOnlyList<string> Names, decimal? Min = null, decimal? Max = null, bool Key = false);

/// <summary>The concepts and their usual column names (English, Bangla, factory shorthand).</summary>
public static class DatasetConcepts
{
    public static readonly IReadOnlyList<DatasetConcept> All = new DatasetConcept[]
    {
        new("po_number", DatasetTypes.String, new[] { "po", "po no", "po number", "po num", "purchase order", "purchase order no", "order no", "order number", "পিও", "পিও নং", "অর্ডার নং" }, Key: true),
        new("style", DatasetTypes.String, new[] { "style", "style no", "style number", "style code", "style name", "article", "article no", "model", "স্টাইল" }),
        new("buyer", DatasetTypes.String, new[] { "buyer", "customer", "brand", "client", "বায়ার", "ক্রেতা" }),
        new("color", DatasetTypes.String, new[] { "color", "colour", "colorway", "রং" }),
        new("size", DatasetTypes.String, new[] { "size", "সাইজ" }),
        new("quantity", DatasetTypes.Number, new[] { "qty", "quantity", "order qty", "order quantity", "po qty", "po quantity", "pcs", "pieces", "total qty", "পরিমাণ" }, Min: 0, Key: true),
        new("delivery_date", DatasetTypes.Date, new[] { "ex fty", "ex fty date", "ex factory", "ex factory date", "exfty", "delivery", "delivery date", "del date", "ship date", "shipment date", "etd", "handover date", "ডেলিভারি", "ডেলিভারি তারিখ" }, Key: true),
        new("order_date", DatasetTypes.Date, new[] { "order date", "po date", "order placed", "po issue date" }),
        new("date", DatasetTypes.Date, new[] { "date", "day", "production date", "work date", "তারিখ" }, Key: true),
        new("line", DatasetTypes.String, new[] { "line", "line no", "line number", "sewing line", "লাইন" }),
        new("smv", DatasetTypes.Number, new[] { "smv", "sam", "standard minute value", "standard minutes", "standard allowed minutes" }, Min: 0.01m, Max: 300),
        new("efficiency_pct", DatasetTypes.Number, new[] { "efficiency", "eff", "eff pct", "efficiency pct", "line efficiency", "দক্ষতা" }, Min: 0, Max: 200),
        new("operators", DatasetTypes.Number, new[] { "operators", "operator", "manpower", "mp", "machine operators", "no of operators" }, Min: 0),
        new("target_pcs", DatasetTypes.Number, new[] { "target", "daily target", "target qty", "target pcs", "টার্গেট", "লক্ষ্য" }, Min: 0),
        new("output_pcs", DatasetTypes.Number, new[] { "output", "produced", "production", "actual", "actual output", "achieved", "produced qty", "উৎপাদন" }, Min: 0),
        new("shipped_qty", DatasetTypes.Number, new[] { "shipped", "shipped qty", "ship qty", "shipped quantity", "shipment qty" }, Min: 0),
        new("defects", DatasetTypes.Number, new[] { "defects", "defect", "defect qty", "rejects", "rejected", "reject qty" }, Min: 0),
        new("inspected_qty", DatasetTypes.Number, new[] { "inspected", "inspected qty", "checked", "checked qty", "check qty" }, Min: 0),
        new("shift", DatasetTypes.String, new[] { "shift", "শিফট" }),
        new("department", DatasetTypes.String, new[] { "department", "dept", "section", "বিভাগ" }),
        new("supplier", DatasetTypes.String, new[] { "supplier", "vendor", "mill", "সরবরাহকারী" }),
        new("item", DatasetTypes.String, new[] { "item", "item code", "material", "material code", "item description", "description" }),
        new("unit", DatasetTypes.String, new[] { "unit", "uom", "unit of measure" }),
        new("unit_price", DatasetTypes.Number, new[] { "price", "unit price", "fob", "fob price", "rate", "cm", "cm price" }, Min: 0),
        new("amount", DatasetTypes.Number, new[] { "amount", "value", "total value", "total amount", "order value", "fob value" }, Min: 0),
        new("currency", DatasetTypes.String, new[] { "currency", "cur", "ccy" }),
        new("status", DatasetTypes.String, new[] { "status", "state", "অবস্থা" }),
        new("destination", DatasetTypes.String, new[] { "destination", "country", "port", "dest" }),
        new("ship_mode", DatasetTypes.String, new[] { "ship mode", "shipment mode", "mode" }),
        new("remarks", DatasetTypes.String, new[] { "remarks", "remark", "comments", "comment", "note", "notes", "মন্তব্য" }),
    };

    private static readonly Dictionary<string, DatasetConcept> ById = All.ToDictionary(c => c.Id, StringComparer.Ordinal);

    public static DatasetConcept? Find(string? id) => id is not null && ById.TryGetValue(id, out var c) ? c : null;

    /// <summary>Whether a column of <paramref name="columnType"/> can stand for <paramref name="concept"/>.</summary>
    public static bool Fits(DatasetConcept concept, string columnType) =>
        concept.Type == columnType || (concept.Type == DatasetTypes.String && columnType == DatasetTypes.Number);
}

/// <summary>
/// Proposes and checks column mappings, and builds the data-quality report
/// for a confirmed mapping. A header that is a known name is a <c>high</c>
/// confidence match; one that contains a known name is <c>medium</c>. Each
/// concept goes to at most one column and only to a column of a fitting type.
/// The person always confirms; nothing is used before that. Pure.
/// </summary>
public static class ColumnMapper
{
    public const decimal BlockingShare = 0.05m;
    public const decimal KeyEmptyBlockingShare = 0.5m;

    private static readonly Dictionary<string, (DatasetConcept Concept, string Name)[]> Names =
        DatasetConcepts.All.SelectMany(c => c.Names.Select(n => (Norm: Normalize(n), Concept: c, Name: n)))
            .GroupBy(x => x.Norm).ToDictionary(g => g.Key, g => g.Select(x => (x.Concept, x.Name)).ToArray(), StringComparer.Ordinal);

    /// <summary>Header text for matching: lower case, Bangla digits as ASCII, "#"/"no." as "no", "%" as "pct", punctuation as spaces.</summary>
    public static string Normalize(string header)
    {
        var s = ValueNormalizer.AsciiDigits(header).ToLowerInvariant();
        s = s.Replace("#", " no ").Replace("%", " pct ");
        s = Regex.Replace(s, @"[^\p{L}\p{Mn}\p{Mc}\p{Nd}]+", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    public static IReadOnlyList<MappingProposal> Propose(IReadOnlyList<ParsedColumn> columns)
    {
        var candidates = new List<(int Col, DatasetConcept Concept, int Score, string Confidence, string Name)>();
        for (var i = 0; i < columns.Count; i++)
        {
            var header = Normalize(columns[i].Name);
            if (header.Length == 0) continue;
            var padded = $" {header} ";
            foreach (var (norm, list) in Names)
            {
                var exact = norm == header;
                if (!exact && !padded.Contains($" {norm} ", StringComparison.Ordinal)) continue;
                foreach (var (concept, name) in list)
                {
                    if (!DatasetConcepts.Fits(concept, columns[i].Type)) continue;
                    var score = (exact ? 1000 : 100) + norm.Length * 2 + (concept.Type == columns[i].Type ? 5 : 0);
                    candidates.Add((i, concept, score, exact ? "high" : "medium", name));
                }
            }
        }
        var takenCols = new HashSet<int>();
        var takenConcepts = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(int Col, MappingProposal P)>();
        foreach (var c in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Col).ThenBy(c => c.Concept.Id, StringComparer.Ordinal))
        {
            if (takenCols.Contains(c.Col) || takenConcepts.Contains(c.Concept.Id)) continue;
            takenCols.Add(c.Col);
            takenConcepts.Add(c.Concept.Id);
            result.Add((c.Col, new MappingProposal(columns[c.Col].Name, c.Concept.Id, c.Confidence, c.Name)));
        }
        return result.OrderBy(x => x.Col).Select(x => x.P).ToList();
    }

    /// <summary>
    /// A requested mapping, checked: every column exists, every concept is known, fits the column's
    /// type and is used once. Columns mapped to null or "" are left unmapped. Errors are (code, column).
    /// </summary>
    public static (IReadOnlyDictionary<string, string> Mapping, IReadOnlyList<(string Code, string Column)> Errors) Validate(
        IReadOnlyList<ParsedColumn> columns, IReadOnlyDictionary<string, string?> requested)
    {
        var errors = new List<(string, string)>();
        var mapping = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var used = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (column, conceptId) in requested.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var col = columns.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.Ordinal));
            if (col is null) { errors.Add(("column_not_found", column)); continue; }
            if (string.IsNullOrWhiteSpace(conceptId)) continue;
            var concept = DatasetConcepts.Find(conceptId.Trim());
            if (concept is null) { errors.Add(("unknown_concept", column)); continue; }
            if (!DatasetConcepts.Fits(concept, col.Type)) { errors.Add(("concept_type_mismatch", column)); continue; }
            if (used.ContainsKey(concept.Id)) { errors.Add(("concept_used_twice", column)); continue; }
            used[concept.Id] = column;
            mapping[column] = concept.Id;
        }
        if (errors.Count == 0 && mapping.Count == 0) errors.Add(("nothing_mapped", ""));
        return (mapping, errors);
    }

    /// <summary>The data-quality report of <paramref name="sheet"/> under <paramref name="mapping"/> (column → concept).</summary>
    public static QualityReport Quality(ParsedSheet sheet, SheetProfile profile, IReadOnlyDictionary<string, string> mapping)
    {
        var rows = sheet.Rows.Count;
        var columns = new List<QualityColumn>();
        foreach (var (column, conceptId) in mapping.OrderBy(m => sheet.Columns.ToList().FindIndex(c => c.Name == m.Key)))
        {
            var concept = DatasetConcepts.Find(conceptId)!;
            var idx = sheet.Columns.ToList().FindIndex(c => c.Name == column);
            var col = sheet.Columns[idx];
            var prof = profile.Columns.First(c => c.Name == column);
            var issues = new List<IssueCount>();
            var invalidIssues = prof.Issues.Where(i => i.Code is "not_matching_type" or "error_value" or "uncalculated_formula").ToList();
            issues.AddRange(invalidIssues);
            var invalid = invalidIssues.Sum(i => i.Count);
            var empty = sheet.Rows.Count(r => r[idx] is null) - invalid;

            var outRows = new List<int>();
            for (var r = 0; r < rows; r++)
            {
                var v = sheet.Rows[r][idx];
                var bad = v switch
                {
                    decimal d => (concept.Min is { } lo && d < lo) || (concept.Max is { } hi && d > hi),
                    DateOnly d => d.Year < 2000 || d.Year > 2100,
                    _ => false,
                };
                if (bad) outRows.Add(sheet.SourceRows[r]);
            }
            if (outRows.Count > 0) issues.Add(new IssueCount("out_of_range", outRows.Count, outRows.Take(DatasetProfiler.SampleRows).ToList()));

            var blocking = rows > 0 && (decimal)(invalid + outRows.Count) / rows > BlockingShare;
            if (concept.Key && rows > 0 && (decimal)Math.Max(0, empty) / rows > KeyEmptyBlockingShare) { blocking = true; issues.Add(new IssueCount("mostly_empty", Math.Max(0, empty), Array.Empty<int>())); }

            // Unit ambiguity: the analysis would be off by a factor; ask first.
            var header = Normalize(column);
            if (concept.Id == "efficiency_pct" && col.Unit != "%")
            {
                var nums = sheet.Rows.Select(r => r[idx]).OfType<decimal>().ToList();
                if (nums.Count > 0 && nums.Max() <= 1.5m) { blocking = true; issues.Add(new IssueCount("efficiency_looks_like_fraction", nums.Count, Array.Empty<int>())); }
            }
            if (concept.Type == DatasetTypes.Number && Regex.IsMatch(header, @"\b(dz|doz|dozen|dzn)\b"))
            { blocking = true; issues.Add(new IssueCount("unit_dozen", 0, Array.Empty<int>())); }
            if (concept.Id is "amount" or "unit_price" && prof.Issues.Any(i => i.Code == "mixed_units"))
            { blocking = true; issues.Add(prof.Issues.First(i => i.Code == "mixed_units")); }

            var status = blocking ? QualityStatus.Blocking
                : issues.Count > 0 || (concept.Key && empty > 0) ? QualityStatus.Warning : QualityStatus.Ok;
            columns.Add(new QualityColumn(column, concept.Id, status, Math.Max(0, empty), invalid, outRows.Count,
                issues.OrderBy(i => i.Code, StringComparer.Ordinal).ToList()));
        }

        // Duplicate keys: the order line (PO + style + colour + size) or the day's line record (date + line + shift).
        var byConcept = mapping.ToDictionary(m => m.Value, m => sheet.Columns.ToList().FindIndex(c => c.Name == m.Key), StringComparer.Ordinal);
        string[] keyConcepts = byConcept.ContainsKey("po_number") ? new[] { "po_number", "style", "color", "size", "delivery_date" }
            : byConcept.ContainsKey("line") && byConcept.ContainsKey("date") ? new[] { "date", "line", "shift" }
            : Array.Empty<string>();
        var keyIdx = keyConcepts.Where(byConcept.ContainsKey).Select(k => byConcept[k]).ToList();
        var keyColumns = keyConcepts.Where(byConcept.ContainsKey).Select(k => sheet.Columns[byConcept[k]].Name).ToList();
        IssueCount? dupKeys = null;
        if (keyIdx.Count > 0)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var dup = new List<int>();
            for (var r = 0; r < rows; r++)
            {
                var vals = keyIdx.Select(i => sheet.Rows[r][i]).ToArray();
                if (vals.Any(v => v is null)) continue;
                if (!seen.Add(DatasetProfiler.Key(vals))) dup.Add(sheet.SourceRows[r]);
            }
            if (dup.Count > 0) dupKeys = new IssueCount("duplicate_keys", dup.Count, dup.Take(DatasetProfiler.SampleRows).ToList());
        }

        var notes = new List<DatasetNote>();
        if (rows == 0) notes.Add(DatasetNote.Of("no_rows"));
        var overall = QualityStatus.Worst(columns.Select(c => c.Status)
            .Append(profile.DuplicateRows is not null || dupKeys is not null ? QualityStatus.Warning : QualityStatus.Ok));
        return new QualityReport(sheet.Name, rows, overall, columns, profile.DuplicateRows, keyColumns, dupKeys, notes);
    }
}
