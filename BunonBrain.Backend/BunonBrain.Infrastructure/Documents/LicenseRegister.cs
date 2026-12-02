using System.Text.Json.Nodes;
using BunonBrain.Application.Documents;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Documents;

/// <summary>
/// The factory's licenses and certificates, from approved <c>compliance.license</c>
/// documents. A license is identified by its type and name; when it is renewed
/// (a new document with a later expiry), only the latest one is current, so the
/// old one stops raising reminders. Nothing is assumed: a document without an
/// expiry date is listed as such.
/// </summary>
public static class LicenseRegister
{
    public const string TypeCode = "compliance.license";

    /// <summary>Reminder points before expiry, in days, and the default lead time.</summary>
    public static readonly int[] ReminderDays = { 30, 15, 7 };

    public sealed record Entry(Guid DocumentId, string Reference, string LicenseType, string Name, string? LicenseNo, string? Authority,
        string? Responsible, DateOnly? IssuedOn, DateOnly? ExpiresOn, int? DaysLeft, string Status);

    public static string StatusOf(int? daysLeft) =>
        daysLeft is null ? "NO EXPIRY DATE" : daysLeft < 0 ? "EXPIRED" : daysLeft <= ReminderDays[0] ? "DUE SOON" : "VALID";

    /// <summary>The current license of each type and name, as of a day.</summary>
    public static async Task<List<Entry>> CurrentAsync(BunonBrainDbContext db, Guid factoryId, DateOnly asOf, CancellationToken ct)
    {
        var docs = await (from x in db.FactoryDocuments.AsNoTracking()
                          join v in db.FactoryDocumentVersions.AsNoTracking() on new { Id = x.Id, N = x.CurrentVersion } equals new { Id = v.DocumentId, N = v.Number }
                          where x.FactoryId == factoryId && x.TypeCode == TypeCode
                                && (x.Status == DocumentStatuses.Approved || (x.Status == DocumentStatuses.Archived && x.DecidedAt != null))
                          select new { x.Id, x.Reference, v.DataJson }).ToListAsync(ct);
        return docs
            .Select(x => (x.Id, x.Reference, Data: DocJson.Parse(x.DataJson)))
            .Select(x =>
            {
                var type = DocJson.Str(x.Data["licenseType"]) ?? "OTHER";
                var name = DocJson.Str(x.Data["name"]) ?? type;
                var issued = DocJson.Date(x.Data["issuedOn"]);
                if (issued is { } i && i > asOf) return null; // not issued yet on that day
                var expires = DocJson.Date(x.Data["expiresOn"]);
                int? left = expires is { } e ? e.DayNumber - asOf.DayNumber : null;
                return new Entry(x.Id, x.Reference, type, name, DocJson.Str(x.Data["licenseNo"]), DocJson.Str(x.Data["issuingAuthority"]),
                    DocJson.Str(x.Data["responsible"]), issued, expires, left, StatusOf(left));
            })
            .Where(e => e is not null).Select(e => e!)
            // A renewal supersedes the earlier license of the same type and name.
            .GroupBy(e => (e.LicenseType, Name: e.Name.Trim().ToUpperInvariant()))
            .Select(g => g.OrderByDescending(e => e.ExpiresOn ?? DateOnly.MaxValue).ThenByDescending(e => e.IssuedOn ?? DateOnly.MinValue).First())
            .OrderBy(e => e.ExpiresOn ?? DateOnly.MaxValue).ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The reminder a license is due for (30 / 15 / 7 days, or expired), or null.</summary>
    public static string? ReminderStep(int? daysLeft)
    {
        if (daysLeft is not { } d) return null;
        if (d < 0) return "expired";
        foreach (var step in ReminderDays.OrderBy(x => x))
            if (d <= step) return step.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return null;
    }

    public static JsonObject Row(Entry e) => new()
    {
        ["licenseType"] = e.LicenseType, ["name"] = e.Name, ["licenseNo"] = e.LicenseNo, ["issuingAuthority"] = e.Authority, ["responsible"] = e.Responsible,
        ["expiresOn"] = e.ExpiresOn?.ToString("yyyy-MM-dd"), ["daysLeft"] = e.DaysLeft, ["status"] = e.Status, ["document"] = e.Reference,
    };
}
