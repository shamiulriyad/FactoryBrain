namespace BunonBrain.Application.Documents;

/// <summary>The approved supplier list: categories, statuses and the document types whose supplier is checked against it.</summary>
public static class SupplierList
{
    public const string RegistrationType = "procurement.supplier";
    public static readonly string[] Categories = { "FABRIC", "TRIMS", "ACCESSORIES", "PACKING", "CHEMICALS", "MACHINERY_SPARES", "SERVICE", "OTHER" };
    public const string Active = "ACTIVE";
    public const string OnHold = "ON_HOLD";
    public const string Blacklisted = "BLACKLISTED";
    public static readonly string[] Statuses = { Active, OnHold, Blacklisted };

    /// <summary>Types with a <c>supplier</c> field checked against the list.</summary>
    public static readonly HashSet<string> CheckedTypes = new(StringComparer.Ordinal)
    {
        "store.grn", "procurement.supplier_po", "procurement.booking", "procurement.pi", "accounts.supplier_bill", "qc.fabric_inspection",
    };

    /// <summary>Comparison key of a supplier name or code: trimmed, single-spaced, upper case.</summary>
    public static string Key(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
