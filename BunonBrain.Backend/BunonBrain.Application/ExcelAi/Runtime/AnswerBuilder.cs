using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Access;
using BunonBrain.Application.ExcelAi.Catalog;

namespace BunonBrain.Application.ExcelAi.Runtime;

/// <summary>
/// Turns the model's answer into checked blocks (the validation step of section 8). Pure: the same
/// answer and the same tool results always give the same blocks, so a run can be rebuilt from its trace.
/// <list type="bullet">
/// <item>Tables and charts are copied from the cited tool result (<c>"from": "t2"</c>); the model only picks columns and words.</item>
/// <item>Every number in the model's words must be in the run's ledger (<see cref="NumberLedger"/>).</item>
/// <item>Decisions must cite tool results; approvers must be real roles; sizes are capped.</item>
/// </list>
/// </summary>
public static class AnswerBuilder
{
    public const int MaxBlocks = 12;
    public const int MaxText = 2000;
    public const int MaxTitle = 200;
    public const int MaxItem = 500;
    public const int MaxItems = 10;
    public const int MaxOptions = 6;
    public const int MaxLabel = 80;
    /// <summary>Rows a table block carries; more stay in the trace (export brings them all, phase E7).</summary>
    public const int MaxTableRows = 1000;
    public const int MaxChartPoints = 5000;
    public const int MaxChartSeries = 6;

    public static readonly IReadOnlyList<string> ChartKinds = new[] { "bar", "line", "stacked", "pie" };
    public static readonly IReadOnlyList<string> Confidences = new[] { "high", "medium", "low" };
    public static readonly IReadOnlyList<string> Languages = new[] { "en", "bn" };

    public sealed record Result(string Language, IReadOnlyList<AnswerBlock> Blocks, IReadOnlyList<BlockError> Errors)
    {
        public bool Ok => Errors.Count == 0;
    }

    public static Result Build(JsonObject answer, IReadOnlyDictionary<string, ToolEvidence> evidence, NumberLedger ledger)
    {
        var errors = new List<BlockError>();
        void Err(string code, string message) => errors.Add(new BlockError(code, message));
        var language = Str(answer, "language") is { } l && Languages.Contains(l) ? l : "en";
        var blocks = new List<AnswerBlock>();
        var words = new List<string>();

        if (answer["blocks"] is not JsonArray raw || raw.Count == 0)
        {
            Err("empty_answer", "The answer has no blocks.");
            return new Result(language, blocks, errors);
        }
        if (raw.Count > MaxBlocks) Err("too_many_blocks", $"At most {MaxBlocks} blocks.");

        var quality = evidence.Values.Any(e => e.QualityNotes.Count > 0 || e.Table is { Truncated: true } || e.Table is { HiddenGroups: > 0 });
        var index = 0;
        foreach (var node in raw.Take(MaxBlocks))
        {
            index++;
            if (node is not JsonObject b) { Err("invalid_block", $"Block {index} is not an object."); continue; }
            var type = Str(b, "type");
            var at = $"Block {index} ({type ?? "no type"})";
            switch (type)
            {
                case BlockTypes.Summary:
                {
                    var text = Text(b, "text", MaxText, at, Err, required: true);
                    if (text is null) break;
                    words.Add(text);
                    var confidence = Str(b, "confidence") is { } c && Confidences.Contains(c) ? c : "medium";
                    // Thin or flagged data lowers what may be claimed (section 17).
                    if (quality && confidence == "high") confidence = "medium";
                    blocks.Add(new SummaryBlock(text, confidence, quality ? "warnings" : "ok"));
                    break;
                }
                case BlockTypes.Table:
                {
                    var ev = Cited(b, evidence, at, Err);
                    if (ev?.Table is not { } t) break;
                    var keys = Keys(b, "columns", t, at, Err) ?? t.Columns.Select(c => c.Name).ToList();
                    var labels = Labels(b, keys, at, Err);
                    var title = Text(b, "title", MaxTitle, at, Err) ?? t.SourceLabel;
                    words.Add(title);
                    words.AddRange(labels.Values);
                    var idx = keys.Select(k => IndexOf(t, k)).ToList();
                    var rows = t.Rows.Take(MaxTableRows).Select(r => idx.Select(i => r[i]).ToArray()).ToList();
                    var totals = t.Totals is null ? null : idx.Select(i => t.Totals[i]).ToArray();
                    var columns = idx.Select(i => t.Columns[i]).Select(c => new TableColumn(c.Name, labels.GetValueOrDefault(c.Name) ?? c.Name, c.Type, c.Unit, c.Role)).ToList();
                    blocks.Add(new TableBlock(title, columns, rows, totals, t.TotalRows, t.Truncated || t.Rows.Count > MaxTableRows, t.HiddenGroups,
                        t.Notes, t.Period, t.SourceLabel, new[] { ev.Id }));
                    break;
                }
                case BlockTypes.Chart:
                {
                    var kind = Str(b, "kind");
                    if (kind is null || !ChartKinds.Contains(kind)) { Err("invalid_chart_kind", $"{at}: kind must be one of {string.Join(", ", ChartKinds)}."); break; }
                    var ev = Cited(b, evidence, at, Err);
                    if (ev?.Table is not { } t) break;
                    var x = Str(b, "x");
                    if (x is null || IndexOf(t, x) < 0) { Err("unknown_column", $"{at}: x must be a column of {ev.Id} ({Join(t.Columns.Select(c => c.Name))})."); break; }
                    var ys = Keys(b, "y", t, at, Err);
                    if (ys is null || ys.Count == 0) { Err("missing_field", $"{at}: y must list one or more number columns of {ev.Id}."); break; }
                    if (ys.Count > MaxChartSeries) { Err("too_many_series", $"{at}: at most {MaxChartSeries} series."); break; }
                    if (kind == "pie" && ys.Count != 1) { Err("invalid_chart", $"{at}: a pie chart shows exactly one number column."); break; }
                    var notNumber = ys.Where(y => t.Columns[IndexOf(t, y)].Type != ColumnTypes.Number).ToList();
                    if (notNumber.Count > 0) { Err("not_a_number_column", $"{at}: y columns must be numbers; {Join(notNumber)} are not."); break; }
                    if ((long)t.Rows.Count * ys.Count > MaxChartPoints) { Err("too_many_points", $"{at}: more than {MaxChartPoints} points; group the data further first."); break; }
                    var labels = Labels(b, ys.Append(x).ToList(), at, Err);
                    var title = Text(b, "title", MaxTitle, at, Err) ?? t.SourceLabel;
                    words.Add(title);
                    words.AddRange(labels.Values);
                    var xi = IndexOf(t, x);
                    var categories = t.Rows.Select(r => Display(r[xi])).ToList();
                    var series = ys.Select(y =>
                    {
                        var yi = IndexOf(t, y);
                        var c = t.Columns[yi];
                        return new ChartSeries(y, labels.GetValueOrDefault(y) ?? y, c.Unit, t.Rows.Select(r => AsDecimal(r[yi])).ToList());
                    }).ToList();
                    blocks.Add(new ChartBlock(kind, title, x, labels.GetValueOrDefault(x) ?? x, categories, series, new[] { ev.Id }));
                    break;
                }
                case BlockTypes.Decision:
                {
                    var rec = Text(b, "recommendation", MaxText, at, Err, required: true);
                    var rationale = List(b, "rationale", at, Err);
                    var alternatives = List(b, "alternatives", at, Err);
                    var risks = List(b, "risks", at, Err);
                    var assumptions = List(b, "assumptions", at, Err);
                    var approvers = List(b, "needsApprovalFrom", at, Err);
                    var unknownRoles = approvers.Where(r => AccessCatalog.Role(r) is null).ToList();
                    if (unknownRoles.Count > 0) Err("unknown_role", $"{at}: needsApprovalFrom must be role ids; {Join(unknownRoles)} are not.");
                    var provenance = List(b, "provenance", at, Err);
                    if (provenance.Count == 0) Err("provenance_required", $"{at}: cite the tool results it rests on in provenance.");
                    var missing = provenance.Where(p => !evidence.ContainsKey(p)).ToList();
                    if (missing.Count > 0) Err("unknown_result", $"{at}: no tool result {Join(missing)}.");
                    if (rec is null) break;
                    words.Add(rec);
                    words.AddRange(rationale); words.AddRange(alternatives); words.AddRange(risks); words.AddRange(assumptions);
                    blocks.Add(new DecisionBlock(rec, rationale, alternatives, risks, assumptions, approvers, provenance));
                    break;
                }
                case BlockTypes.Warnings:
                {
                    var items = List(b, "items", at, Err);
                    if (items.Count == 0) { Err("missing_field", $"{at}: items is empty."); break; }
                    words.AddRange(items);
                    blocks.Add(new WarningsBlock(items.Select(i => new WarningItem(i)).ToList()));
                    break;
                }
                case BlockTypes.Clarification:
                {
                    var q = Text(b, "question", MaxItem, at, Err, required: true);
                    var options = List(b, "options", at, Err, MaxOptions);
                    if (q is null) break;
                    words.Add(q);
                    words.AddRange(options);
                    blocks.Add(new ClarificationBlock(q, options));
                    break;
                }
                case BlockTypes.Sources or BlockTypes.Actions:
                    break; // filled in by the server
                default:
                    Err("unknown_block_type", $"{at}: type must be one of {string.Join(", ", BlockTypes.FromModel)}.");
                    break;
            }
        }

        if (!blocks.Any(x => x is SummaryBlock or ClarificationBlock))
            Err("summary_required", "Start the answer with a summary block (or ask a clarification).");

        var unverified = words.SelectMany(ledger.Unverified).Distinct(StringComparer.Ordinal).ToList();
        if (unverified.Count > 0)
            Err("number_not_verified", $"These numbers are not in any tool result or in the user's messages: {Join(unverified.Take(20))}. " +
                "Get each one from a tool, quote it exactly as the tool gave it, or leave it out.");

        return new Result(language, blocks, errors);
    }

    /// <summary>The data the run read: internal sources (with period and freshness) and uploaded sheets.</summary>
    public static SourcesBlock Sources(IEnumerable<ToolEvidence> evidence)
    {
        var list = evidence.ToList();
        return new SourcesBlock(
            list.SelectMany(e => e.AllInternal).DistinctBy(s => s.QueryHash).ToList(),
            list.SelectMany(e => e.AllExternal).DistinctBy(s => (s.DatasetId, s.Sheet)).ToList());
    }

    /// <summary>
    /// The answer when the model's words could not be verified (or the run stopped early): a notice with the reason, the
    /// tables the run read (server-filled, so they are exact) and the sources. Nothing the model wrote is shown.
    /// </summary>
    public static IReadOnlyList<AnswerBlock> Fallback(string code, IReadOnlyDictionary<string, string>? parameters, IReadOnlyList<ToolEvidence> evidence, int maxTables = 3)
    {
        var blocks = new List<AnswerBlock> { new WarningsBlock(new[] { new WarningItem(null, code, parameters) }) };
        foreach (var ev in evidence.Where(e => e.Table is not null).TakeLast(maxTables)) blocks.Add(Plain(ev.Table!, ev.Id));
        var sources = Sources(evidence);
        if (sources.Internal.Count + sources.External.Count > 0) blocks.Add(sources);
        return blocks;
    }

    /// <summary>A tool result as a table block with the server's own column names (no model labels).</summary>
    public static TableBlock Plain(ToolTable t, string id) =>
        new(t.SourceLabel, t.Columns.Select(c => new TableColumn(c.Name, c.Name, c.Type, c.Unit, c.Role)).ToList(),
            t.Rows.Take(MaxTableRows).ToList(), t.Totals, t.TotalRows, t.Truncated || t.Rows.Count > MaxTableRows, t.HiddenGroups, t.Notes, t.Period,
            t.SourceLabel, new[] { id });

    /// <summary>
    /// Totals must reconcile (section 8): for every <c>sum</c> or <c>count</c> metric of a complete grouped result,
    /// the rows add up to the total. The engine guarantees it; this guards against a regression or a damaged trace.
    /// </summary>
    public static IReadOnlyList<BlockError> Reconcile(IEnumerable<ToolEvidence> evidence)
    {
        var errors = new List<BlockError>();
        foreach (var ev in evidence)
        {
            if (ev.Table is not { Totals: { } totals } t || t.Truncated || t.HiddenGroups > 0 || t.Rows.Count != t.TotalRows) continue;
            for (var i = 0; i < t.Columns.Count; i++)
            {
                var c = t.Columns[i];
                // Additive metrics only (the engine's wording): sums and row counts.
                var additive = c.Definition.StartsWith("Sum of ", StringComparison.Ordinal) || c.Definition == "Number of rows."
                    || c.Definition.StartsWith("Rows where ", StringComparison.Ordinal);
                if (c.Role != "metric" || !additive) continue;
                if (AsDecimal(totals[i]) is not { } total) continue;
                var sum = t.Rows.Sum(r => AsDecimal(r[i]) ?? 0m);
                if (Math.Abs(sum - total) > 0.01m) errors.Add(new BlockError("totals_do_not_reconcile", $"{ev.Id}: the rows of '{c.Name}' add up to {sum}, the total says {total}."));
            }
        }
        return errors;
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static ToolEvidence? Cited(JsonObject b, IReadOnlyDictionary<string, ToolEvidence> evidence, string at, Action<string, string> err)
    {
        var id = Str(b, "from");
        if (id is null) { err("missing_field", $"{at}: name the tool result to show in \"from\" (e.g. \"t2\")."); return null; }
        if (!evidence.TryGetValue(id, out var ev)) { err("unknown_result", $"{at}: there is no tool result {id}."); return null; }
        if (ev.Table is null) { err("not_a_table", $"{at}: {id} ({ev.Tool}) has no table; cite a query result."); return null; }
        return ev;
    }

    private static List<string>? Keys(JsonObject b, string field, ToolTable t, string at, Action<string, string> err)
    {
        if (b[field] is null) return null;
        if (b[field] is not JsonArray arr) { err("invalid_value", $"{at}: {field} must be a list of column names."); return null; }
        var keys = arr.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).ToList();
        var bad = keys.Where(k => k is null || IndexOf(t, k) < 0).Select(k => k ?? "(not text)").ToList();
        if (bad.Count > 0) { err("unknown_column", $"{at}: {Join(bad)} not in the result (columns: {Join(t.Columns.Select(c => c.Name))})."); return null; }
        return keys.Distinct(StringComparer.Ordinal).ToList()!;
    }

    private static Dictionary<string, string> Labels(JsonObject b, IReadOnlyCollection<string> keys, string at, Action<string, string> err)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (b["labels"] is not JsonObject o) return labels;
        foreach (var (k, v) in o)
        {
            if (!keys.Contains(k)) continue;
            if (v is not JsonValue jv || !jv.TryGetValue<string>(out var s) || string.IsNullOrWhiteSpace(s)) continue;
            if (s.Length > MaxLabel) { err("too_long", $"{at}: label of {k} is longer than {MaxLabel} characters."); continue; }
            labels[k] = s.Trim();
        }
        return labels;
    }

    private static string? Text(JsonObject b, string field, int max, string at, Action<string, string> err, bool required = false)
    {
        var s = Str(b, field)?.Trim();
        if (string.IsNullOrEmpty(s))
        {
            if (required) err("missing_field", $"{at}: {field} is required.");
            return null;
        }
        if (s.Length > max) { err("too_long", $"{at}: {field} is longer than {max} characters; put detail in tables."); return s[..max]; }
        return s;
    }

    private static List<string> List(JsonObject b, string field, string at, Action<string, string> err, int max = MaxItems)
    {
        var list = new List<string>();
        if (b[field] is null) return list;
        if (b[field] is not JsonArray arr) { err("invalid_value", $"{at}: {field} must be a list."); return list; }
        foreach (var n in arr)
        {
            var s = n switch
            {
                JsonValue v when v.TryGetValue<string>(out var str) => str,
                JsonObject o when o["text"] is JsonValue tv && tv.TryGetValue<string>(out var t) => t,
                _ => null,
            };
            if (string.IsNullOrWhiteSpace(s)) continue;
            s = s.Trim();
            if (s.Length > MaxItem) { err("too_long", $"{at}: an item of {field} is longer than {MaxItem} characters."); s = s[..MaxItem]; }
            list.Add(s);
        }
        if (list.Count > max) { err("too_many_items", $"{at}: {field} has more than {max} items."); list = list.Take(max).ToList(); }
        return list;
    }

    private static string? Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int IndexOf(ToolTable t, string key)
    {
        for (var i = 0; i < t.Columns.Count; i++) if (string.Equals(t.Columns[i].Name, key, StringComparison.Ordinal)) return i;
        return -1;
    }

    public static decimal? AsDecimal(object? v) => v switch
    {
        decimal d => d,
        int i => i,
        long l => l,
        double d when double.IsFinite(d) => (decimal)d,
        JsonElement { ValueKind: JsonValueKind.Number } e when e.TryGetDecimal(out var d) => d,
        _ => null,
    };

    public static string Display(object? v) => v switch
    {
        null => "",
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() ?? "",
        JsonElement e => e.ToString(),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    private static string Join(IEnumerable<string> items) => string.Join(", ", items);
}
