using System.Text.Json.Nodes;

namespace BunonBrain.Application.Documents;

/// <summary>
/// The terms of an export LC after its amendments: only approved amendments the factory accepted change
/// them, in date order (then amendment number). A rejected or still pending amendment changes nothing.
/// </summary>
public static class LcAmendments
{
    public const string TypeCode = "commercial.lc_amendment";
    public const string Pending = "PENDING";
    public const string Accepted = "ACCEPTED";
    public const string Rejected = "REJECTED";

    /// <summary>Amendment field → LC field it replaces.</summary>
    public static readonly (string From, string To)[] Changes =
    {
        ("newLcValue", "lcValue"), ("newTolerancePct", "tolerancePct"), ("newLatestShipmentDate", "latestShipmentDate"),
        ("newExpiryDate", "expiryDate"), ("newPresentationDays", "presentationDays"), ("partialShipment", "partialShipment"), ("transhipment", "transhipment"),
    };

    /// <summary>A copy of the LC's content with the accepted amendments applied; the value with tolerance is recalculated.</summary>
    public static JsonObject Apply(JsonObject lc, IEnumerable<JsonObject> amendments)
    {
        var d = (JsonObject)lc.DeepClone();
        var applied = 0;
        foreach (var a in amendments.Where(a => DocJson.Str(a["acceptance"]) == Accepted)
                     .OrderBy(a => DocJson.Date(a["amendmentDate"]) ?? DateOnly.MinValue).ThenBy(a => DocJson.Str(a["amendmentNo"]), StringComparer.OrdinalIgnoreCase))
        {
            foreach (var (from, to) in Changes)
                if (a[from] is JsonNode v && !DocJson.Empty(v)) d[to] = v.DeepClone();
            applied++;
        }
        if (applied == 0) return d;
        d["amendmentsApplied"] = applied;
        if (DocJson.Dec(d["lcValue"]) is { } value) d["maxValue"] = DocJson.Num(value * (1 + (DocJson.Dec(d["tolerancePct"]) ?? 0) / 100m), 2);
        return d;
    }

    /// <summary>The amendment changes nothing it can apply and gives no other change.</summary>
    public static bool ChangesNothing(JsonObject a) => Changes.All(x => DocJson.Empty(a[x.From])) && DocJson.Empty(a["otherChanges"]);
}
