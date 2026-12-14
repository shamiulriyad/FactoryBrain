using BunonBrain.Api.Controllers;
using BunonBrain.Application.Access;
using BunonBrain.Application.ExcelAi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using P = BunonBrain.Application.Access.Permissions;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI, phase E1, without a database: the role matrix of the build
/// prompt's section 13 (every allowed and every denied cell), the factory role
/// switches, settings validation and the feature switch.
/// </summary>
public sealed class ExcelAiUnitTests
{
    private const string V = P.ExcelAiView, Q = P.ExcelAiQueryInternal, U = P.ExcelAiUploadExternal, Run = P.ExcelAiRunAnalysis,
        S = P.ExcelAiSimulate, E = P.ExcelAiExport, A = P.ExcelAiApplyDraft, Sch = P.ExcelAiScheduleReport,
        All = P.ExcelAiViewAllSessions, Set = P.ExcelAiManageSettings;

    private static readonly string[] Analyst = { V, Q, U, Run, S, E };

    /// <summary>Section 13, one row per role. Anything not listed for a role must be absent.</summary>
    public static readonly Dictionary<string, string[]> Matrix = new()
    {
        [R.SuperAdmin]           = new[] { V, Q, U, Run, S, E, A, Sch, All, Set },
        [R.FactoryAdmin]         = new[] { V, Q, U, Run, S, E, A, Sch, All, Set },
        [R.FactoryManager]       = Analyst.Append(A).ToArray(),
        // The primary user: prepares allocation and daily-plan drafts.
        [R.PlanningOfficer]      = Analyst.Append(A).Append(Sch).ToArray(),
        [R.Merchandiser]         = Analyst.Append(A).Append(Sch).ToArray(),
        [R.ProcurementOfficer]   = Analyst.Append(A).Append(Sch).ToArray(),
        [R.StoreOfficer]         = Analyst.Append(A).Append(Sch).ToArray(),
        // Analyse and export, nothing applied in v1.
        [R.AccountsOfficer]      = Analyst.Append(Sch).ToArray(),
        [R.CommercialOfficer]    = Analyst.Append(Sch).ToArray(),
        [R.HrOfficer]            = Analyst.Append(Sch).ToArray(),
        [R.QcOfficer]            = Analyst.Append(Sch).ToArray(),
        [R.MaintenanceOfficer]   = Analyst.Append(Sch).ToArray(),
        // Own lines only (scope enforced by the services), no apply.
        [R.ProductionSupervisor] = Analyst,
        // Read-only mode: no upload, apply or schedule.
        [R.ManagementViewer]     = new[] { V, Q, Run, S, E },
        // Hidden by default.
        [R.MonitoringOperator]   = Array.Empty<string>(),
        [R.DeviceAdmin]          = Array.Empty<string>(),
        [R.DocumentController]   = Array.Empty<string>(),
        [R.ComplianceOfficer]    = Array.Empty<string>(),
        [R.SecurityOfficer]      = Array.Empty<string>(),
        // Locked out.
        [R.Worker]               = Array.Empty<string>(),
    };

    private static IReadOnlyList<string> ExcelPerms(string role) =>
        AccessCatalog.Role(role)!.Permissions.Where(p => p.StartsWith("excel_ai.", StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).ToArray();

    [Fact]
    public void Every_cell_of_the_role_matrix_holds()
    {
        Assert.Equal(10, ExcelAiPolicy.AllPermissions.Count);
        Assert.All(ExcelAiPolicy.AllPermissions, p => Assert.NotNull(AccessCatalog.Permission(p)));
        foreach (var (role, expected) in Matrix)
            Assert.True(expected.OrderBy(p => p, StringComparer.Ordinal).SequenceEqual(ExcelPerms(role)),
                $"{role}: expected [{string.Join(", ", expected.OrderBy(p => p, StringComparer.Ordinal))}] but has [{string.Join(", ", ExcelPerms(role))}]");
        // Every role is covered: the matrix above plus the medical roles.
        Assert.Equal(AccessCatalog.AllRoles.Select(r => r.Id).OrderBy(x => x),
            Matrix.Keys.Concat(R.Medical).OrderBy(x => x));
    }

    [Fact]
    public void Medical_roles_and_workers_are_locked_out_and_cannot_be_switched_on()
    {
        foreach (var role in R.Medical.Append(R.Worker))
        {
            Assert.Empty(ExcelPerms(role));
            Assert.DoesNotContain(role, ExcelAiPolicy.SwitchableRoles());
        }
        // No Excel AI permission is health-private, and none is platform-only.
        Assert.All(ExcelAiPolicy.AllPermissions, p => Assert.False(AccessCatalog.Permission(p)!.HealthPrivate || AccessCatalog.Permission(p)!.PlatformOnly));
    }

    [Fact]
    public void Only_administrators_see_every_session_and_change_the_settings()
    {
        foreach (var role in AccessCatalog.AllRoles.Where(r => r.Id is not (R.SuperAdmin or R.FactoryAdmin)))
        {
            Assert.DoesNotContain(All, role.Permissions);
            Assert.DoesNotContain(Set, role.Permissions);
        }
    }

    [Fact]
    public void Whoever_may_propose_a_draft_also_holds_a_create_right_in_a_target_module()
    {
        var targets = new[] { P.PlanningAllocationsManage, P.PlanningPlansManage, P.MerchandisingManage, P.DocumentsCreate };
        foreach (var role in AccessCatalog.AllRoles.Where(r => r.Permissions.Contains(A)))
            Assert.True(role.Permissions.Intersect(targets).Any(), $"{role.Id} may propose drafts but creates nothing anywhere");
        // A scheduled report is a draft document: only people who prepare documents schedule.
        foreach (var role in AccessCatalog.AllRoles.Where(r => r.Permissions.Contains(Sch)))
            Assert.Contains(P.DocumentsCreate, role.Permissions);
    }

    [Fact]
    public void The_management_viewer_is_read_only_here_too()
    {
        Assert.True(ExcelAiPolicy.IsReadOnlyViewer(new[] { R.ManagementViewer }));
        Assert.False(ExcelAiPolicy.IsReadOnlyViewer(new[] { R.ManagementViewer, R.PlanningOfficer }));
        Assert.False(ExcelAiPolicy.IsReadOnlyViewer(new[] { R.PlanningOfficer }));
        Assert.False(ExcelAiPolicy.IsReadOnlyViewer(new[] { R.Worker }));
    }

    // ── Role switches ───────────────────────────────────────────────────────

    private static IReadOnlySet<string> Effective(string[] roles, params string[] disabled) =>
        ExcelAiPolicy.Effective(roles, AccessCatalog.PermissionsFor(roles).ToHashSet(StringComparer.Ordinal), disabled);

    [Fact]
    public void A_factory_can_switch_the_feature_off_for_a_role_but_never_on_for_one_that_lacks_it()
    {
        Assert.Equal(Matrix[R.PlanningOfficer].Length, Effective(new[] { R.PlanningOfficer }).Count);
        Assert.Empty(Effective(new[] { R.PlanningOfficer }, R.PlanningOfficer));
        // Another role that still grants it keeps the person in, with that role's rights only.
        Assert.Equal(Matrix[R.ManagementViewer].OrderBy(x => x), Effective(new[] { R.PlanningOfficer, R.ManagementViewer }, R.PlanningOfficer).OrderBy(x => x));
        // Administrators can't be switched off.
        Assert.Equal(10, Effective(new[] { R.FactoryAdmin }, R.FactoryAdmin).Count);
        // A role without the permission gets nothing, whatever the list says.
        Assert.Empty(Effective(new[] { R.SecurityOfficer }));
        Assert.Empty(Effective(new[] { R.Doctor }));
        // Permissions missing from the token are never added back from the catalog.
        Assert.Empty(ExcelAiPolicy.Effective(new[] { R.PlanningOfficer }, new HashSet<string>(), Array.Empty<string>()));
    }

    [Fact]
    public void Switchable_roles_are_the_feature_roles_except_administrators()
    {
        var switchable = ExcelAiPolicy.SwitchableRoles();
        var expected = Matrix.Where(m => m.Value.Contains(V) && m.Key is not (R.SuperAdmin or R.FactoryAdmin)).Select(m => m.Key).OrderBy(x => x);
        Assert.Equal(expected, switchable.OrderBy(x => x));
    }

    // ── Settings ────────────────────────────────────────────────────────────

    private static ExcelAiSettingsChange Change(int? maxFileMb = null, int? supervisorMaxFileMb = null, int? retentionDays = null,
        IReadOnlyList<string>? disabled = null, bool? viewerUpload = null, int? maxSteps = null) =>
        new(maxFileMb, supervisorMaxFileMb, null, null, null, null, null, retentionDays, maxSteps, null, null, disabled, viewerUpload);

    [Fact]
    public void Settings_start_from_the_documented_defaults()
    {
        var d = ExcelAiSettings.Default;
        Assert.True(d.IsDefault);
        Assert.Equal((10, 20, 200_000, 200, 5, 30, 12, 25), (d.Limits.MaxFileMb, d.Limits.MaxSheets, d.Limits.MaxRows, d.Limits.MaxColumns,
            d.Limits.MaxFilesPerSession, d.Limits.RetentionDays, d.Limits.MaxSteps, d.Limits.MaxToolCalls));
        Assert.True(d.Limits.SupervisorMaxFileMb < d.Limits.MaxFileMb);
        Assert.False(d.ViewerEphemeralUpload);
        Assert.Empty(d.DisabledRoles);
    }

    [Fact]
    public void Settings_changes_stay_inside_the_caps_and_the_rules()
    {
        var (ok, errors) = ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(maxFileMb: 20, retentionDays: 90, disabled: new[] { R.QcOfficer, R.QcOfficer, " " }));
        Assert.Empty(errors);
        Assert.Equal((20, 90), (ok!.Limits.MaxFileMb, ok.Limits.RetentionDays));
        Assert.Equal(new[] { R.QcOfficer }, ok.DisabledRoles);
        Assert.False(ok.IsDefault);
        // Untouched fields keep their values.
        Assert.Equal(ExcelAiLimits.Defaults.MaxSheets, ok.Limits.MaxSheets);

        Assert.Equal("out_of_range", ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(maxFileMb: ExcelAiLimits.Caps.MaxFileMb + 1)).Errors["maxFileMb"]);
        Assert.Equal("out_of_range", ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(retentionDays: 0)).Errors["retentionDays"]);
        Assert.Equal("out_of_range", ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(maxSteps: -3)).Errors["maxSteps"]);
        // A supervisor's file limit can't exceed everyone else's.
        Assert.Equal("above_max_file_mb", ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(supervisorMaxFileMb: 11)).Errors["supervisorMaxFileMb"]);
        Assert.Equal("above_max_file_mb", ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(maxFileMb: 4)).Errors["supervisorMaxFileMb"]);
        // Administrators, hidden roles and medical roles are not switchable.
        foreach (var role in new[] { R.FactoryAdmin, R.SuperAdmin, R.SecurityOfficer, R.Doctor, "NoSuchRole" })
            Assert.Equal("role_not_switchable", ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(disabled: new[] { role })).Errors["disabledRoles"]);
        // The Management Viewer upload sandbox stays off until the owner decides and it exists (gate G-05).
        Assert.Equal("not_available", ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(viewerUpload: true)).Errors["viewerEphemeralUpload"]);
        Assert.Empty(ExcelAiSettingsRules.Apply(ExcelAiSettings.Default, Change(viewerUpload: false)).Errors);
    }

    // ── Feature switch ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, "Production", false)]
    [InlineData(null, "Staging", false)]
    [InlineData(null, "Development", true)]
    [InlineData(null, "Testing", true)]
    [InlineData("true", "Production", true)]
    [InlineData("1", "Production", true)]
    [InlineData("false", "Development", false)]
    [InlineData("yes please", "Development", false)]
    public void The_feature_switch_is_off_in_production_unless_turned_on(string? value, string environment, bool enabled) =>
        Assert.Equal(enabled, ExcelAiOptions.FromEnvironment(n => n == "EXCEL_AI_ENABLED" ? value : null, environment).Enabled);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_route_answers_404_feature_disabled_while_the_switch_is_off(bool enabled)
    {
        var filter = new ExcelAiEnabledFilter(new ExcelAiOptions(enabled));
        var http = new DefaultHttpContext();
        var action = new ActionContext(http, new RouteData(), new Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor());
        var controller = new ExcelAiController(null!, null!, null!, null!) { ControllerContext = new ControllerContext(action) };
        var context = new ActionExecutingContext(action, new List<IFilterMetadata>(), new Dictionary<string, object?>(), controller);
        var ran = false;
        await filter.OnActionExecutionAsync(context, () => { ran = true; return Task.FromResult<ActionExecutedContext>(null!); });
        Assert.Equal(enabled, ran);
        if (!enabled)
        {
            var result = Assert.IsType<ObjectResult>(context.Result);
            Assert.Equal(404, result.StatusCode);
            Assert.Equal("feature_disabled", Assert.IsType<ProblemDetails>(result.Value).Extensions["code"]);
        }
    }
}
