using System.Text.Json.Nodes;
using BunonBrain.Application.Documents;
using BunonBrain.Infrastructure.Persistence;

namespace BunonBrain.Infrastructure.Documents;

/// <summary>
/// The factory's approved supplier list, from approved <c>procurement.supplier</c> documents (one per supplier
/// code; a change is a revision of that document). Nothing is guessed: a supplier is matched by its exact code
/// or name, ignoring case and extra spaces.
/// </summary>
public static class SupplierRegister
{
    public sealed record Entry(Guid DocumentId, string Reference, string Code, string Name, string? Category, string Status,
        string? ContactPerson, string? Phone, string? Currency, string? PaymentTerms);

    public static async Task<List<Entry>> CurrentAsync(BunonBrainDbContext db, Guid factoryId, CancellationToken ct) =>
        (await MaintenanceRegister.ApprovedAsync(db, factoryId, SupplierList.RegistrationType, ct))
            .Where(x => DocJson.Str(x.Data["supplierCode"]) is not null && DocJson.Str(x.Data["name"]) is not null)
            .Select(x => new Entry(x.Id, x.Reference, DocJson.Str(x.Data["supplierCode"])!, DocJson.Str(x.Data["name"])!, DocJson.Str(x.Data["category"]),
                DocJson.Str(x.Data["status"]) ?? SupplierList.Active, DocJson.Str(x.Data["contactPerson"]), DocJson.Str(x.Data["phone"]),
                DocJson.Str(x.Data["currency"]), DocJson.Str(x.Data["paymentTerms"])))
            .OrderBy(e => e.Code, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The entry whose code or name is <paramref name="key"/>; null when none.</summary>
    public static Entry? Find(IEnumerable<Entry> list, string? key)
    {
        if (key is null) return null;
        var k = SupplierList.Key(key);
        var all = list.ToList();
        return all.FirstOrDefault(e => SupplierList.Key(e.Code) == k) ?? all.FirstOrDefault(e => SupplierList.Key(e.Name) == k);
    }

    public static JsonObject Values(Entry e)
    {
        var v = new JsonObject
        {
            ["supplier"] = e.Name, ["supplierCode"] = e.Code, ["name"] = e.Name, ["category"] = e.Category, ["status"] = e.Status,
            ["currency"] = e.Currency, ["paymentTerms"] = e.PaymentTerms,
        };
        foreach (var k in v.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) v.Remove(k);
        return v;
    }
}
