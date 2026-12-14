using System.Globalization;
using System.Text.Json.Nodes;
using BunonBrain.Application.Planning;

namespace BunonBrain.Application.ExcelAi.Skills;

/// <summary>
/// An allocator input as stored with its result ("state.input"), so a simulation — by the assistant or from the
/// page's scenario panel — starts from exactly what the proposal used, without reading factory data again.
/// </summary>
public static class PlanInputJson
{
    public static JsonObject Write(PlanInput i) => new()
    {
        ["smv"] = i.Smv, ["smvSource"] = i.SmvSource, ["from"] = Iso(i.From), ["to"] = Iso(i.To),
        ["overtime"] = i.Overtime is { } o ? new JsonObject { ["hoursPerDay"] = o.HoursPerDay, ["days"] = o.Days, ["lines"] = o.Lines is null ? null : Arr(o.Lines) } : null,
        ["requests"] = new JsonArray(i.Requests.Select(q => (JsonNode)new JsonObject { ["label"] = q.Label, ["quantity"] = q.Quantity, ["dueDate"] = q.DueDate is { } d ? Iso(d) : null }).ToArray()),
        ["lines"] = new JsonArray(i.Lines.Select(l => (JsonNode)new JsonObject
        {
            ["id"] = l.Id, ["name"] = l.Name, ["operators"] = l.Operators, ["efficiencyPct"] = l.EfficiencyPct, ["committed"] = l.Committed,
            ["unavailable"] = l.Unavailable, ["runsOtherStyle"] = l.RunsOtherStyle, ["operatorsSource"] = l.OperatorsSource, ["efficiencySource"] = l.EfficiencySource,
            ["minutes"] = new JsonArray(l.Days.Select(d => (JsonNode)JsonValue.Create(d.ProductiveMinutes)!).ToArray()),
        }).ToArray()),
    };

    public static PlanInput Read(JsonObject o)
    {
        var from = Date(o["from"]!.GetValue<string>());
        var to = Date(o["to"]!.GetValue<string>());
        var lines = o["lines"]!.AsArray().Select(n =>
        {
            var l = n!.AsObject();
            var minutes = l["minutes"]!.AsArray().Select(x => x!.GetValue<double>()).ToList();
            return new PlanLine(l["id"]!.GetValue<string>(), l["name"]!.GetValue<string>(), l["operators"]?.GetValue<int>(), l["efficiencyPct"]?.GetValue<decimal>(),
                minutes.Select((m, i) => new CapacityDay(from.AddDays(i), m)).ToList(), l["committed"]!.GetValue<decimal>(), l["unavailable"]?.GetValue<string>(),
                l["runsOtherStyle"]?.GetValue<bool>() ?? false, l["operatorsSource"]?.GetValue<string>(), l["efficiencySource"]?.GetValue<string>());
        }).ToList();
        var requests = o["requests"]!.AsArray().Select(n => new PlanRequest(n!["label"]!.GetValue<string>(), n["quantity"]!.GetValue<int>(),
            n["dueDate"]?.GetValue<string>() is { } dd ? Date(dd) : null)).ToList();
        OvertimeSpec? ot = o["overtime"] is JsonObject x
            ? new OvertimeSpec(x["hoursPerDay"]!.GetValue<decimal>(), x["days"]!.GetValue<int>(), x["lines"] is JsonArray la ? la.Select(v => v!.GetValue<string>()).ToList() : null)
            : null;
        return new PlanInput(o["smv"]!.GetValue<decimal>(), o["smvSource"]!.GetValue<string>(), from, to, lines, requests, ot);
    }

    private static DateOnly Date(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static JsonArray Arr(IEnumerable<string> xs) => new(xs.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
}
