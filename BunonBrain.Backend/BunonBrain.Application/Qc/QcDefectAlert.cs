using BunonBrain.Application.Access;
using BunonBrain.Domain.Entities;

namespace BunonBrain.Application.Qc;

/// <summary>
/// The alert sent when the AI finds a major or critical defect: who gets it is decided in
/// the infrastructure (the factory's QC / QA Officers and the Production Supervisors of the
/// inspection's line); what it says is decided here so it can be tested without a database.
/// Minor defects never alert: they wait for the normal review.
/// </summary>
public static class QcDefectAlert
{
    public const string Kind = "qc.defect_found";
    public const string EntityType = "qc_inspection";
    /// <summary>Most defect names listed in the body; the rest are counted.</summary>
    public const int MaxNamed = 3;

    /// <summary>One alert per inspection and person, even if the analysis is retried.</summary>
    public static string DedupKey(Guid inspectionId) => $"qc-defect:{inspectionId:N}";
    public static string Link(Guid inspectionId) => $"/app/qc/{inspectionId}";

    public static bool ShouldAlert(IEnumerable<QcDefectSeverity> severities) => severities.Any(s => s >= QcDefectSeverity.Major);

    /// <summary>Title and body, or null when nothing major or critical was found.</summary>
    public static (string Title, string Body)? Compose(string reference, string? productType, QcInspectionStage stage, string? lineName,
        IReadOnlyList<(QcDefectSeverity Severity, string Label)> defects)
    {
        if (!ShouldAlert(defects.Select(d => d.Severity))) return null;
        var worst = defects.Max(d => d.Severity);
        var critical = defects.Count(d => d.Severity == QcDefectSeverity.Critical);
        var major = defects.Count(d => d.Severity == QcDefectSeverity.Major);
        var minor = defects.Count(d => d.Severity == QcDefectSeverity.Minor);

        var garment = string.IsNullOrWhiteSpace(productType) || QcGarment.IsAuto(productType) ? "garment" : productType.Trim();
        var title = $"{(worst == QcDefectSeverity.Critical ? "Critical" : "Major")} defect found on {garment}";

        var counts = new List<string>();
        if (critical > 0) counts.Add($"{critical} critical");
        if (major > 0) counts.Add($"{major} major");
        if (minor > 0) counts.Add($"{minor} minor");

        var names = defects.Where(d => d.Severity >= QcDefectSeverity.Major)
            .OrderByDescending(d => d.Severity)
            .Select(d => d.Label.Trim()).Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var named = string.Join(", ", names.Take(MaxNamed)) + (names.Count > MaxNamed ? $" and {names.Count - MaxNamed} more" : "");

        var where = string.IsNullOrWhiteSpace(lineName) ? StageLabel(stage) : $"{lineName.Trim()}, {StageLabel(stage)}";
        var body = $"{reference} ({where}): {string.Join(", ", counts)}" + (named.Length > 0 ? $" — {named}" : "") +
                   ". Open the inspection to check it and decide pass, rework or reject.";
        return (title, body);
    }

    /// <summary>
    /// From the factory's active users and their roles: every QC / QA Officer, and the Production
    /// Supervisors assigned to the inspection's line (<paramref name="onLine"/>). With no line on the
    /// inspection, supervisors are not told: their duty is limited to their own lines.
    /// </summary>
    public static IReadOnlyList<Guid> PickRecipients(IEnumerable<(Guid UserId, string RoleId)> factoryUserRoles, IReadOnlySet<Guid> onLine) =>
        factoryUserRoles
            .Where(r => r.RoleId == SystemRoles.QcOfficer
                     || (r.RoleId == SystemRoles.ProductionSupervisor && onLine.Contains(r.UserId)))
            .Select(r => r.UserId).Distinct().ToList();

    public static string StageLabel(QcInspectionStage stage) => stage switch
    {
        QcInspectionStage.Fabric    => "fabric stage",
        QcInspectionStage.Cutting   => "cutting stage",
        QcInspectionStage.Inline    => "inline stage",
        QcInspectionStage.EndOfLine => "end-of-line stage",
        QcInspectionStage.Final     => "final stage",
        _ => stage.ToString().ToLowerInvariant(),
    };
}
