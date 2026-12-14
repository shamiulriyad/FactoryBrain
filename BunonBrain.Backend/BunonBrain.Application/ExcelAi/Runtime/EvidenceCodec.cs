using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.ExcelAi.Catalog;

namespace BunonBrain.Application.ExcelAi.Runtime;

/// <summary>
/// How a tool result is stored in the run trace (<c>excel_ai_run_steps.OutputJson</c>), and how evidence and the
/// model's view are read back from it. The live run reads its own results through this same path, so a run
/// rebuilt from its trace gives exactly the same blocks (XL-07: reproducible from the stored trace).
/// <code>
/// {"kind":"table","table":{columns,rows,totals,totalRows,truncated,hiddenGroups,notes,period,sourceLabel},
///  "personal":[...],"internal":{...}|null,"external":{...}|null,"qualityNotes":[...],"extra":{...}}
/// {"kind":"info","info":{...}}            (lists and descriptions: already safe for the model)
/// </code>
/// </summary>
public static class EvidenceCodec
{
    /// <summary>Rows a table result keeps in the trace (what a table block can show).</summary>
    public const int MaxStoredRows = AnswerBuilder.MaxTableRows;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static JsonObject Info(JsonNode info) => new() { ["kind"] = "info", ["info"] = info };

    public static JsonObject Table(ToolTable t, IEnumerable<string> personal, InternalSourceRef? internalRef, ExternalSourceRef? externalRef,
        IEnumerable<string> qualityNotes, JsonObject? extra, IReadOnlyList<InternalSourceRef>? moreInternal = null, IReadOnlyList<ExternalSourceRef>? moreExternal = null)
    {
        var rows = new JsonArray();
        foreach (var r in t.Rows.Take(MaxStoredRows)) rows.Add(AgentProtocol.Row(r));
        var table = new JsonObject
        {
            ["columns"] = JsonSerializer.SerializeToNode(t.Columns, Json),
            ["rows"] = rows,
            ["totals"] = t.Totals is null ? null : AgentProtocol.Row(t.Totals),
            ["totalRows"] = t.TotalRows,
            ["truncated"] = t.Truncated || t.Rows.Count > MaxStoredRows,
            ["hiddenGroups"] = t.HiddenGroups,
            ["notes"] = JsonSerializer.SerializeToNode(t.Notes, Json),
            ["period"] = t.Period is null ? null : JsonSerializer.SerializeToNode(t.Period, Json),
            ["sourceLabel"] = t.SourceLabel,
        };
        return new JsonObject
        {
            ["kind"] = "table",
            ["table"] = table,
            ["personal"] = JsonSerializer.SerializeToNode(personal.ToList(), Json),
            ["internal"] = internalRef is null ? null : JsonSerializer.SerializeToNode(internalRef, Json),
            ["external"] = externalRef is null ? null : JsonSerializer.SerializeToNode(externalRef, Json),
            ["qualityNotes"] = JsonSerializer.SerializeToNode(qualityNotes.ToList(), Json),
            ["extra"] = extra,
            ["moreInternal"] = moreInternal is { Count: > 0 } mi ? JsonSerializer.SerializeToNode(mi, Json) : null,
            ["moreExternal"] = moreExternal is { Count: > 0 } me ? JsonSerializer.SerializeToNode(me, Json) : null,
        };
    }

    /// <summary>The evidence a stored result gives (null table for info results).</summary>
    public static ToolEvidence Evidence(string id, string tool, JsonElement stored)
    {
        ToolTable? table = null;
        InternalSourceRef? internalRef = null;
        ExternalSourceRef? externalRef = null;
        var quality = new List<string>();
        List<InternalSourceRef>? moreInternal = null;
        List<ExternalSourceRef>? moreExternal = null;
        if (Kind(stored) == "table")
        {
            var t = stored.GetProperty("table");
            var columns = t.GetProperty("columns").Deserialize<List<QueryColumn>>(Json) ?? new List<QueryColumn>();
            var rows = t.GetProperty("rows").EnumerateArray().Select(r => r.EnumerateArray().Select(Value).ToArray()).ToList();
            object?[]? totals = t.TryGetProperty("totals", out var tot) && tot.ValueKind == JsonValueKind.Array ? tot.EnumerateArray().Select(Value).ToArray() : null;
            BlockPeriod? period = t.TryGetProperty("period", out var p) && p.ValueKind == JsonValueKind.Object ? p.Deserialize<BlockPeriod>(Json) : null;
            table = new ToolTable(columns, rows, totals, t.GetProperty("totalRows").GetInt32(), t.GetProperty("truncated").GetBoolean(),
                t.GetProperty("hiddenGroups").GetInt32(), t.GetProperty("notes").Deserialize<List<string>>(Json) ?? new List<string>(), period,
                t.GetProperty("sourceLabel").GetString() ?? tool);
            if (stored.TryGetProperty("internal", out var i) && i.ValueKind == JsonValueKind.Object) internalRef = i.Deserialize<InternalSourceRef>(Json);
            if (stored.TryGetProperty("external", out var e) && e.ValueKind == JsonValueKind.Object) externalRef = e.Deserialize<ExternalSourceRef>(Json);
            if (stored.TryGetProperty("qualityNotes", out var q) && q.ValueKind == JsonValueKind.Array) quality.AddRange(q.EnumerateArray().Select(x => x.GetString() ?? ""));
            if (stored.TryGetProperty("moreInternal", out var mi) && mi.ValueKind == JsonValueKind.Array) moreInternal = mi.Deserialize<List<InternalSourceRef>>(Json);
            if (stored.TryGetProperty("moreExternal", out var me) && me.ValueKind == JsonValueKind.Array) moreExternal = me.Deserialize<List<ExternalSourceRef>>(Json);
        }
        return new ToolEvidence(id, tool, table, internalRef, externalRef, quality, moreInternal, moreExternal);
    }

    /// <summary>What the model is shown of a stored result: tables trimmed and masked (D-4), info as stored.</summary>
    public static JsonNode ModelView(JsonElement stored)
    {
        if (Kind(stored) != "table") return stored.TryGetProperty("info", out var info) ? JsonNode.Parse(info.GetRawText())! : new JsonObject();
        var ev = Evidence("_", "_", stored);
        var personal = stored.TryGetProperty("personal", out var pe) && pe.ValueKind == JsonValueKind.Array
            ? pe.EnumerateArray().Select(x => x.GetString() ?? "").ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        var view = AgentProtocol.ModelView(ev.Table!, personal);
        if (personal.Count > 0) view["hiddenColumns"] = new JsonArray(personal.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        if (ev.QualityNotes.Count > 0) view["qualityNotes"] = new JsonArray(ev.QualityNotes.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        if (stored.TryGetProperty("extra", out var extra) && extra.ValueKind == JsonValueKind.Object)
            foreach (var prop in extra.EnumerateObject()) view[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
        return view;
    }

    /// <summary>The stored result with tables cut to <paramref name="rows"/> rows (for the trace view).</summary>
    public static JsonNode Preview(JsonElement stored, int rows)
    {
        var node = JsonNode.Parse(stored.GetRawText())!;
        if (node is JsonObject o && o["table"] is JsonObject t && t["rows"] is JsonArray r && r.Count > rows)
        {
            var kept = new JsonArray();
            foreach (var x in r.Take(rows)) kept.Add(x?.DeepClone());
            t["rows"] = kept;
            t["previewRows"] = rows;
        }
        return node;
    }

    private static string? Kind(JsonElement stored) =>
        stored.ValueKind == JsonValueKind.Object && stored.TryGetProperty("kind", out var k) ? k.GetString() : null;

    /// <summary>A cell as read back: numbers as decimal, text as string (dates stay yyyy-MM-dd text), booleans, null.</summary>
    private static object? Value(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.TryGetDecimal(out var d) ? d : (object?)e.GetDouble().ToString(CultureInfo.InvariantCulture),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };
}
