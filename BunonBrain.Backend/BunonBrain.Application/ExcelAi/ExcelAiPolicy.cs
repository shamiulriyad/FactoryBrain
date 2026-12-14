using BunonBrain.Application.Access;

namespace BunonBrain.Application.ExcelAi;

/// <summary>
/// Who may use which part of Excel AI. The permissions come from the access
/// catalog (section 13 of the build prompt); a factory's settings can only
/// switch the feature <b>off</b> for some roles, never give it to a role that
/// lacks the permission. A person keeps a permission while at least one of
/// their roles that grants it is still switched on.
/// </summary>
public static class ExcelAiPolicy
{
    /// <summary>Every Excel AI permission, in display order.</summary>
    public static readonly IReadOnlyList<string> AllPermissions = new[]
    {
        Permissions.ExcelAiView, Permissions.ExcelAiQueryInternal, Permissions.ExcelAiUploadExternal, Permissions.ExcelAiRunAnalysis,
        Permissions.ExcelAiSimulate, Permissions.ExcelAiExport, Permissions.ExcelAiApplyDraft, Permissions.ExcelAiScheduleReport,
        Permissions.ExcelAiViewAllSessions, Permissions.ExcelAiManageSettings,
    };

    /// <summary>Administrators can't be switched off: they run the settings.</summary>
    public static readonly IReadOnlySet<string> AlwaysOnRoles = new HashSet<string>(StringComparer.Ordinal) { SystemRoles.SuperAdmin, SystemRoles.FactoryAdmin };

    /// <summary>Roles that may be switched off in a factory's settings: those that open the feature, except administrators.</summary>
    public static IReadOnlyList<string> SwitchableRoles() =>
        AccessCatalog.AllRoles.Where(r => r.Permissions.Contains(Permissions.ExcelAiView) && !AlwaysOnRoles.Contains(r.Id))
            .OrderByDescending(r => r.Rank).Select(r => r.Id).ToArray();

    /// <summary>
    /// The Excel AI permissions in effect for someone with <paramref name="roles"/>
    /// and <paramref name="permissions"/> (from their token) in a factory that
    /// switched off <paramref name="disabledRoles"/>.
    /// </summary>
    public static IReadOnlySet<string> Effective(IEnumerable<string> roles, IReadOnlySet<string> permissions, IReadOnlyCollection<string> disabledRoles)
    {
        var on = new HashSet<string>(StringComparer.Ordinal);
        foreach (var roleId in roles)
        {
            if (disabledRoles.Contains(roleId) && !AlwaysOnRoles.Contains(roleId)) continue;
            var role = AccessCatalog.Role(roleId);
            if (role is null) continue;
            foreach (var p in role.Permissions)
                if (p.StartsWith("excel_ai.", StringComparison.Ordinal) && permissions.Contains(p)) on.Add(p);
        }
        return on;
    }

    /// <summary>The caller's effective Excel AI permissions in a factory.</summary>
    public static IReadOnlySet<string> Effective(AccessContext caller, IReadOnlyCollection<string> disabledRoles) =>
        caller.IsService ? new HashSet<string>() : Effective(caller.Roles, caller.Permissions, disabledRoles);

    /// <summary>
    /// The Management Viewer is read-only by design: it never uploads, applies or
    /// schedules here, whatever its other roles (the guide's rule; build prompt section 13).
    /// True when every role that opens the feature for the caller is the Management Viewer.
    /// </summary>
    public static bool IsReadOnlyViewer(IEnumerable<string> roles)
    {
        var openers = roles.Where(r => AccessCatalog.Role(r)?.Permissions.Contains(Permissions.ExcelAiView) == true).ToList();
        return openers.Count > 0 && openers.All(r => r == SystemRoles.ManagementViewer);
    }
}

/// <summary>A factory's Excel AI settings in effect (its saved row, or the server defaults).</summary>
public sealed record ExcelAiSettings(
    ExcelAiLimits Limits,
    IReadOnlyList<string> DisabledRoles,
    bool ViewerEphemeralUpload,
    bool IsDefault)
{
    public static ExcelAiSettings Default { get; } = new(ExcelAiLimits.Defaults, Array.Empty<string>(), false, true);
}

/// <summary>A requested change of the settings (null fields stay as they are).</summary>
public sealed record ExcelAiSettingsChange(
    int? MaxFileMb, int? SupervisorMaxFileMb, int? MaxSheets, int? MaxRows, int? MaxColumns, int? MaxFilesPerSession,
    int? DailyUploadsPerUser, int? RetentionDays, int? MaxSteps, int? MaxToolCalls, int? DailyTokenBudget,
    IReadOnlyList<string>? DisabledRoles, bool? ViewerEphemeralUpload);

/// <summary>Validation of settings changes. Pure.</summary>
public static class ExcelAiSettingsRules
{
    /// <summary>
    /// The settings after <paramref name="change"/>, or the field errors
    /// (field → error code). Every limit must be from 1 to its cap; the
    /// supervisor's file size can't exceed the general one; only switchable
    /// roles can be switched off; the viewer upload sandbox is refused until it
    /// exists (gate G-05: the owner decides, and it is not built yet).
    /// </summary>
    public static (ExcelAiSettings? Settings, IReadOnlyDictionary<string, string> Errors) Apply(ExcelAiSettings current, ExcelAiSettingsChange change)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var caps = ExcelAiLimits.Caps;
        var cur = current.Limits;

        int Pick(string field, int? requested, int now, int cap)
        {
            if (requested is not { } v) return now;
            if (v < 1 || v > cap) errors[field] = "out_of_range";
            return v;
        }

        var limits = new ExcelAiLimits(
            Pick("maxFileMb", change.MaxFileMb, cur.MaxFileMb, caps.MaxFileMb),
            Pick("supervisorMaxFileMb", change.SupervisorMaxFileMb, cur.SupervisorMaxFileMb, caps.SupervisorMaxFileMb),
            Pick("maxSheets", change.MaxSheets, cur.MaxSheets, caps.MaxSheets),
            Pick("maxRows", change.MaxRows, cur.MaxRows, caps.MaxRows),
            Pick("maxColumns", change.MaxColumns, cur.MaxColumns, caps.MaxColumns),
            Pick("maxFilesPerSession", change.MaxFilesPerSession, cur.MaxFilesPerSession, caps.MaxFilesPerSession),
            Pick("dailyUploadsPerUser", change.DailyUploadsPerUser, cur.DailyUploadsPerUser, caps.DailyUploadsPerUser),
            Pick("retentionDays", change.RetentionDays, cur.RetentionDays, caps.RetentionDays),
            Pick("maxSteps", change.MaxSteps, cur.MaxSteps, caps.MaxSteps),
            Pick("maxToolCalls", change.MaxToolCalls, cur.MaxToolCalls, caps.MaxToolCalls),
            Pick("dailyTokenBudget", change.DailyTokenBudget, cur.DailyTokenBudget, caps.DailyTokenBudget));
        if (!errors.ContainsKey("supervisorMaxFileMb") && !errors.ContainsKey("maxFileMb") && limits.SupervisorMaxFileMb > limits.MaxFileMb)
            errors["supervisorMaxFileMb"] = "above_max_file_mb";

        var disabled = current.DisabledRoles;
        if (change.DisabledRoles is { } roles)
        {
            var switchable = ExcelAiPolicy.SwitchableRoles();
            var clean = roles.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).Distinct(StringComparer.Ordinal).ToList();
            if (clean.Any(r => !switchable.Contains(r))) errors["disabledRoles"] = "role_not_switchable";
            disabled = clean.OrderBy(r => r, StringComparer.Ordinal).ToArray();
        }

        if (change.ViewerEphemeralUpload == true) errors["viewerEphemeralUpload"] = "not_available";
        var viewer = change.ViewerEphemeralUpload ?? current.ViewerEphemeralUpload;

        return errors.Count > 0 ? (null, errors) : (new ExcelAiSettings(limits, disabled, viewer, false), errors);
    }
}
