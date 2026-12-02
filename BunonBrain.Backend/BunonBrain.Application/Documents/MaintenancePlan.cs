namespace BunonBrain.Application.Documents;

/// <summary>
/// Preventive maintenance arithmetic shared by the plan form, the downtime
/// register and the due-date reminders: how often a task repeats and when it
/// is next due.
/// </summary>
public static class MaintenancePlan
{
    public const string Weekly = "WEEKLY";
    public const string Monthly = "MONTHLY";
    public const string Quarterly = "QUARTERLY";
    public const string HalfYearly = "HALF_YEARLY";
    public const string Yearly = "YEARLY";
    public static readonly string[] Frequencies = { Weekly, Monthly, Quarterly, HalfYearly, Yearly };

    /// <summary>Days before the due date when a task counts as "due soon" and the first reminder goes out.</summary>
    public const int DueSoonDays = 7;

    /// <summary>The causes of a machine stoppage recorded on a breakdown.</summary>
    public static readonly string[] Causes =
    {
        "MECHANICAL", "ELECTRICAL", "NEEDLE_HOOK_BOBBIN", "MOTOR_DRIVE", "PNEUMATIC_HYDRAULIC", "OPERATOR_HANDLING", "POWER_FAILURE", "WAITING_FOR_PARTS", "OTHER",
    };

    /// <summary>The day a task done on <paramref name="done"/> is due again; null for an unknown frequency.</summary>
    public static DateOnly? NextDue(DateOnly done, string? frequency) => frequency switch
    {
        Weekly => done.AddDays(7),
        Monthly => done.AddMonths(1),
        Quarterly => done.AddMonths(3),
        HalfYearly => done.AddMonths(6),
        Yearly => done.AddYears(1),
        _ => null,
    };

    public static string StatusOf(int daysLeft) => daysLeft < 0 ? "OVERDUE" : daysLeft <= DueSoonDays ? "DUE SOON" : "OK";

    /// <summary>The key of a plan task: machine plus task, case-insensitive.</summary>
    public static string TaskKey(string machineCode, string task) => $"{machineCode.Trim().ToUpperInvariant()}|{task.Trim().ToUpperInvariant()}";
}
