namespace BunonBrain.Application.Documents;

/// <summary>Sample types and buyer decisions of the sample tracker.</summary>
public static class SampleTracking
{
    public static readonly string[] Types = { "LAB_DIP", "STRIKE_OFF", "TRIMS", "PROTO", "FIT", "SIZE_SET", "PP", "TOP", "SHIPMENT" };
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string ApprovedWithComments = "APPROVED_WITH_COMMENTS";
    public const string Rejected = "REJECTED";
    public static readonly string[] Statuses = { Pending, Approved, ApprovedWithComments, Rejected };
    public static bool IsApproved(string? s) => s is Approved or ApprovedWithComments;
    /// <summary>Days before delivery from which an order without an approved PP sample is flagged.</summary>
    public const int PpWindowDays = 45;
}
