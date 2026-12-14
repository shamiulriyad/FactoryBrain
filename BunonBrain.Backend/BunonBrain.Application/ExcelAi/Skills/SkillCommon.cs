using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.ExcelAi.Runtime;

namespace BunonBrain.Application.ExcelAi.Skills;

// Analysis skills of the assistant (build prompt section 9). Every skill is a pure,
// deterministic function: the same inputs give the same table, so a run can be
// replayed from its trace. Skills compute; the language model only chooses which
// skill to run and explains the result (XL-02). Parameters a factory may tune live
// in the ruleset, never in the code (section 9.1: "do not hardcode 90%").

/// <summary>
/// The factory's analysis rules: the active <c>excel_ai_rulesets</c> version (approved by a second person),
/// or <see cref="Default"/> when the factory has none. Every skill result states which one it used.
/// </summary>
/// <param name="MaxUtilizationPct">Highest planned utilisation of a line the allocator may fill to.</param>
/// <param name="OvertimeEfficiencyPct">Efficiency during overtime; null = the line's own efficiency.</param>
/// <param name="ChangeoverLossPct">Capacity lost when a line already runs another style in the window (0 = off).</param>
/// <param name="MinBatch">Smallest quantity worth putting on a line (0 = no minimum).</param>
/// <param name="AtRiskMarginPct">An order is at risk when its pace is less than this much above the pace it needs.</param>
/// <param name="DhuThresholdPct">DHU above which a line or defect is flagged.</param>
/// <param name="ReconcileTolerancePct">Default tolerance when comparing quantities in a reconciliation.</param>
public sealed record SkillRuleset(
    string Label, Guid? Id, int? Version,
    decimal MaxUtilizationPct, decimal? OvertimeEfficiencyPct, decimal ChangeoverLossPct, int MinBatch,
    decimal AtRiskMarginPct, decimal DhuThresholdPct, decimal ReconcileTolerancePct)
{
    public const string Name = "analysis";

    /// <summary>The rules when the factory has not approved its own (stated as "default rules" in every result).</summary>
    public static SkillRuleset Default { get; } = new("default rules", null, null, 90m, null, 0m, 0, 10m, 5m, 0.5m);

    /// <summary>An approved version's parameters over the defaults. Unknown keys and out-of-range values are refused.</summary>
    public static (SkillRuleset? Ruleset, string? Error) FromJson(string json, Guid id, int version)
    {
        JsonObject? o;
        try { o = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return (null, "The ruleset is not valid JSON."); }
        if (o is null) return (null, "The ruleset must be a JSON object.");
        var r = Default with { Label = $"ruleset v{version}", Id = id, Version = version };
        foreach (var (key, node) in o)
        {
            if (node is not JsonValue v || !v.TryGetValue<decimal>(out var d))
            {
                if (key == "overtimeEfficiencyPct" && node is null) continue;
                return (null, $"Ruleset parameter {key} must be a number.");
            }
            switch (key)
            {
                case "maxUtilizationPct" when d is > 0 and <= 150: r = r with { MaxUtilizationPct = d }; break;
                case "overtimeEfficiencyPct" when d is > 0 and <= 150: r = r with { OvertimeEfficiencyPct = d }; break;
                case "changeoverLossPct" when d is >= 0 and < 100: r = r with { ChangeoverLossPct = d }; break;
                case "minBatch" when d is >= 0 and <= 1_000_000 && d == Math.Floor(d): r = r with { MinBatch = (int)d }; break;
                case "atRiskMarginPct" when d is >= 0 and <= 100: r = r with { AtRiskMarginPct = d }; break;
                case "dhuThresholdPct" when d is > 0 and <= 100: r = r with { DhuThresholdPct = d }; break;
                case "reconcileTolerancePct" when d is >= 0 and <= 100: r = r with { ReconcileTolerancePct = d }; break;
                default: return (null, $"Ruleset parameter {key} is unknown or out of range.");
            }
        }
        return (r, null);
    }

    public JsonObject ToJson() => new()
    {
        ["label"] = Label, ["version"] = Version, ["maxUtilizationPct"] = MaxUtilizationPct, ["overtimeEfficiencyPct"] = OvertimeEfficiencyPct,
        ["changeoverLossPct"] = ChangeoverLossPct, ["minBatch"] = MinBatch, ["atRiskMarginPct"] = AtRiskMarginPct,
        ["dhuThresholdPct"] = DhuThresholdPct, ["reconcileTolerancePct"] = ReconcileTolerancePct,
    };
}

/// <summary>A column of a table a skill reads. Person-identifying columns can't be used by skills (XL-09).</summary>
/// <param name="Problem">Why the column can't be used (it failed the file's data-quality check), else null.</param>
public sealed record SkillColumn(string Name, string Type, bool Personal = false, string? Problem = null);

/// <summary>
/// A table a skill reads: an uploaded sheet (columns named by their confirmed meaning) or an earlier tool result.
/// Cells are decimal, string (dates as yyyy-MM-dd), DateOnly, bool or null.
/// </summary>
public sealed record SkillTable(string Label, IReadOnlyList<SkillColumn> Columns, IReadOnlyList<object?[]> Rows)
{
    public int IndexOf(string name)
    {
        for (var i = 0; i < Columns.Count; i++) if (string.Equals(Columns[i].Name, name, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>The column's index, or an error naming the columns there are (personal ones refused).</summary>
    public (int Index, string? Error) Column(string? name, string what)
    {
        if (string.IsNullOrWhiteSpace(name)) return (-1, $"Name the {what} column.");
        var i = IndexOf(name.Trim());
        if (i < 0) return (-1, $"{Label} has no column '{name}'. Columns: {string.Join(", ", Columns.Where(c => !c.Personal).Select(c => c.Name))}.");
        if (Columns[i].Personal) return (-1, $"'{name}' identifies people; analyses don't use person-level columns.");
        if (Columns[i].Problem is { } p) return (-1, p);
        return (i, null);
    }
}

/// <summary>A skill's outcome: the table the answer may cite, plus what produced it (stored as the result's "extra").</summary>
public sealed record SkillOutput(ToolTable? Table, JsonObject Extra, string? Error = null)
{
    public static SkillOutput Fail(string error) => new(null, new JsonObject(), error);
}

public static class SkillValues
{
    public static decimal? Num(object? v) => v switch
    {
        decimal d => d,
        int i => i,
        long l => l,
        double x when !double.IsNaN(x) && !double.IsInfinity(x) => (decimal)x,
        string s when decimal.TryParse(s.Trim().Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) => p,
        _ => null,
    };

    /// <summary>A value as text: dates as yyyy-MM-dd, numbers without trailing zeros.</summary>
    public static string? Text(object? v) => v switch
    {
        null => null,
        string s => s,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal d => d.ToString("0.############", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    /// <summary>A matching key: trimmed, case-insensitive, inner spaces collapsed; numbers compared as numbers ("100" = "100.0").</summary>
    public static string Key(object? v)
    {
        if (Num(v) is { } n && v is not string) return n.ToString("0.############", CultureInfo.InvariantCulture);
        var s = Text(v)?.Trim() ?? "";
        if (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) && !s.StartsWith('0')) return p.ToString("0.############", CultureInfo.InvariantCulture);
        return string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }

    public static decimal Round(decimal v, int places = 1) => Math.Round(v, places, MidpointRounding.AwayFromZero);

    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static QueryColumn Group(string name, string type, string definition) => new(name, type, null, "group", definition);
    public static QueryColumn Metric(string name, string? unit, string definition) => new(name, "number", unit, "metric", definition);
    public static QueryColumn Field(string name, string type, string definition) => new(name, type, null, "column", definition);
}
