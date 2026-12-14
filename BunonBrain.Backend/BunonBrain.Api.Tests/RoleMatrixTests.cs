using System.IdentityModel.Tokens.Jwt;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using Microsoft.Extensions.DependencyInjection;
using P = BunonBrain.Application.Access.Permissions;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// The role → permission matrix and the grant rules, checked against the
/// requirements for each predefined role. Pure catalog logic
/// plus token round-trips; no database.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RoleMatrixTests
{
    private readonly ApiFactory _factory;
    public RoleMatrixTests(ApiFactory factory) { _factory = factory; factory.Activate(); }

    private static IReadOnlyList<string> PermsOf(string role) => AccessCatalog.Role(role)!.Permissions;

    [Fact]
    public void There_are_exactly_the_predefined_roles()
    {
        Assert.Equal(
            new[] { R.SuperAdmin, R.FactoryAdmin, R.FactoryManager, R.ProductionSupervisor, R.MonitoringOperator, R.HrOfficer, R.DeviceAdmin, R.Worker,
                    R.DocumentController, R.Merchandiser, R.StoreOfficer, R.QcOfficer, R.ComplianceOfficer, R.CommercialOfficer,
                    R.ManagementViewer, R.PlanningOfficer, R.ProcurementOfficer, R.AccountsOfficer, R.MaintenanceOfficer, R.SecurityOfficer,
                    R.MedicalAdmin, R.Doctor, R.Nurse }.OrderBy(x => x),
            AccessCatalog.AllRoles.Select(r => r.Id).OrderBy(x => x));
        Assert.All(AccessCatalog.AllRoles, r => Assert.All(r.Permissions, p => Assert.NotNull(AccessCatalog.Permission(p))));
    }

    [Fact]
    public void Super_admin_holds_every_permission_and_platform_permissions_reach_no_one_else()
    {
        // Every permission except the health-private (clinical) ones: administration is not clinical access.
        Assert.Equal(AccessCatalog.AllPermissions.Where(p => !p.HealthPrivate).Select(p => p.Code).OrderBy(x => x), PermsOf(R.SuperAdmin).OrderBy(x => x));
        var platformOnly = AccessCatalog.AllPermissions.Where(p => p.PlatformOnly).Select(p => p.Code).ToList();
        Assert.Contains(P.FactoriesManage, platformOnly);
        Assert.Contains(P.PlatformSettingsManage, platformOnly);
        foreach (var role in AccessCatalog.AllRoles.Where(r => r.Id != R.SuperAdmin))
            Assert.Empty(role.Permissions.Intersect(platformOnly));
    }

    [Fact]
    public void Factory_admin_holds_every_factory_level_permission()
    {
        var factoryLevel = AccessCatalog.AllPermissions.Where(p => !p.PlatformOnly && !p.HealthPrivate).Select(p => p.Code).OrderBy(x => x);
        Assert.Equal(factoryLevel, PermsOf(R.FactoryAdmin).OrderBy(x => x));
        Assert.Equal(RoleScope.Factory, AccessCatalog.Role(R.FactoryAdmin)!.Scope);
    }

    [Fact]
    public void Factory_manager_oversees_operations_and_approvals_but_not_people_or_configuration()
    {
        var p = PermsOf(R.FactoryManager);
        Assert.Contains(P.ProductionView, p);
        Assert.Contains(P.WorkersView, p);
        Assert.Contains(P.AttendanceView, p);
        Assert.Contains(P.OvertimeView, p);
        Assert.Contains(P.ReportsView, p);
        Assert.Contains(P.ApprovalsDecide, p);
        Assert.DoesNotContain(P.ApprovalsDecideHigh, p);
        Assert.DoesNotContain(P.UsersView, p);
        Assert.DoesNotContain(P.RolesAssign, p);
        Assert.DoesNotContain(P.WorkersManage, p);
        Assert.DoesNotContain(P.SettingsManage, p);
    }

    [Fact]
    public void Production_supervisor_is_line_scoped_and_assigns_workstations()
    {
        var role = AccessCatalog.Role(R.ProductionSupervisor)!;
        Assert.Equal(RoleScope.Line, role.Scope);
        Assert.Contains(P.WorkersAssign, role.Permissions);
        Assert.Contains(P.WorkersView, role.Permissions);
        Assert.Contains(P.ProductionView, role.Permissions);
        Assert.Contains(P.ProductionAlertsReview, role.Permissions);
        Assert.DoesNotContain(P.WorkersManage, role.Permissions);
        Assert.DoesNotContain(P.AttendanceManage, role.Permissions);
        Assert.DoesNotContain(P.UsersView, role.Permissions);
    }

    [Fact]
    public void Monitoring_operator_watches_and_acknowledges_but_cannot_change_attendance_or_worker_records()
    {
        var p = PermsOf(R.MonitoringOperator);
        Assert.Contains(P.MonitoringView, p);
        Assert.Contains(P.MonitoringAlertsReview, p);
        Assert.Contains(P.MonitoringAlertsEscalate, p);
        Assert.Contains(P.CamerasView, p);
        Assert.Contains(P.WorkersView, p);
        foreach (var forbidden in new[] { P.AttendanceManage, P.WorkersManage, P.WorkersAssign, P.OvertimeManage, P.LeaveManage, P.UsersUpdate })
            Assert.DoesNotContain(forbidden, p);
    }

    [Fact]
    public void Hr_officer_manages_workers_attendance_shifts_leave_and_overtime()
    {
        var p = PermsOf(R.HrOfficer);
        foreach (var required in new[] { P.WorkersManage, P.AttendanceManage, P.ShiftsManage, P.LeaveManage, P.OvertimeManage, P.AttendanceView })
            Assert.Contains(required, p);
        Assert.DoesNotContain(P.DevicesManage, p);
        Assert.DoesNotContain(P.UsersCreate, p);
    }

    [Fact]
    public void Device_administrator_manages_devices_but_not_hr_or_salary()
    {
        var p = PermsOf(R.DeviceAdmin);
        foreach (var required in new[] { P.DevicesView, P.DevicesManage, P.DevicesLogsView, P.CamerasView })
            Assert.Contains(required, p);
        foreach (var forbidden in new[] { P.WorkersManage, P.AttendanceManage, P.OvertimeManage, P.LeaveManage, P.ShiftsManage, P.WorkersView })
            Assert.DoesNotContain(forbidden, p);
    }

    [Fact]
    public void Worker_sees_only_their_own_records()
    {
        Assert.Equal(new[] { P.NotificationsView, P.SelfView }.OrderBy(x => x), PermsOf(R.Worker).OrderBy(x => x));
        Assert.Equal(RoleScope.Self, AccessCatalog.Role(R.Worker)!.Scope);
    }

    [Fact]
    public void Documentation_roles_hold_only_their_own_document_categories()
    {
        static string[] Cats(string role) => PermsOf(role).Where(p => p.StartsWith("documents.cat.", StringComparison.Ordinal)).OrderBy(x => x).ToArray();
        Assert.Equal(AccessCatalog.DocumentCategoryPermissions.OrderBy(x => x), Cats(R.DocumentController));
        Assert.Equal(AccessCatalog.DocumentCategoryPermissions.OrderBy(x => x), Cats(R.FactoryManager));
        Assert.Equal(new[] { P.DocCatMerchandising }, Cats(R.Merchandiser));
        Assert.Equal(new[] { P.DocCatStore }, Cats(R.StoreOfficer));
        Assert.Equal(new[] { P.DocCatQuality }, Cats(R.QcOfficer));
        Assert.Equal(new[] { P.DocCatCompliance }, Cats(R.ComplianceOfficer));
        Assert.Equal(new[] { P.DocCatCommercial }, Cats(R.CommercialOfficer));
        Assert.Equal(new[] { P.DocCatProduction }, Cats(R.ProductionSupervisor));
        Assert.Equal(new[] { P.DocCatHr }, Cats(R.HrOfficer));
        Assert.Equal(new[] { P.DocCatDevices }, Cats(R.DeviceAdmin));
        Assert.Empty(Cats(R.MonitoringOperator));
        Assert.Contains(P.DocumentsMonitor, PermsOf(R.MonitoringOperator));
        Assert.Empty(Cats(R.Worker));
        Assert.Equal(AccessCatalog.DocumentCategoryPermissions.OrderBy(x => x), Cats(R.ManagementViewer));
        Assert.Equal(new[] { P.DocCatProduction }, Cats(R.PlanningOfficer));
        Assert.Equal(new[] { P.DocCatProcurement }, Cats(R.ProcurementOfficer));
        Assert.Equal(new[] { P.DocCatAccounts }, Cats(R.AccountsOfficer));
        Assert.Equal(new[] { P.DocCatMaintenance }, Cats(R.MaintenanceOfficer));
        Assert.Equal(new[] { P.DocCatSecurity }, Cats(R.SecurityOfficer));

        // Approval stays with management: preparers and the document controller can't approve.
        foreach (var role in new[] { R.DocumentController, R.Merchandiser, R.StoreOfficer, R.QcOfficer, R.ComplianceOfficer, R.CommercialOfficer,
                                     R.ProductionSupervisor, R.HrOfficer, R.DeviceAdmin, R.MonitoringOperator, R.Worker,
                                     R.ManagementViewer, R.PlanningOfficer, R.ProcurementOfficer, R.AccountsOfficer, R.MaintenanceOfficer, R.SecurityOfficer })
        {
            Assert.DoesNotContain(P.DocumentsApprove, PermsOf(role));
            Assert.DoesNotContain(P.DocumentsApproveHigh, PermsOf(role));
        }
        Assert.Contains(P.DocumentsApproveHigh, PermsOf(R.FactoryManager));
        Assert.Contains(P.DocumentsControl, PermsOf(R.DocumentController));
        Assert.All(new[] { R.DocumentController, R.Merchandiser, R.StoreOfficer, R.QcOfficer, R.ComplianceOfficer, R.CommercialOfficer },
            r => Assert.Equal(RoleScope.Factory, AccessCatalog.Role(r)!.Scope));
    }

    /// <summary>Excel AI permissions that change no factory data: the session is the viewer's own workspace, exports are downloads, simulations write nothing.</summary>
    private static readonly string[] ExcelAiReadOnly = { P.ExcelAiView, P.ExcelAiQueryInternal, P.ExcelAiRunAnalysis, P.ExcelAiSimulate, P.ExcelAiExport };

    [Fact]
    public void The_management_viewer_reads_every_module_and_changes_nothing()
    {
        var perms = PermsOf(R.ManagementViewer);
        Assert.Equal(RoleScope.Factory, AccessCatalog.Role(R.ManagementViewer)!.Scope);
        foreach (var read in new[] { P.ProductionView, P.PlanningView, P.QcView, P.MerchandisingView, P.InventoryView, P.WorkersView,
                                     P.AttendanceView, P.OvertimeView, P.MonitoringView, P.ApprovalsView, P.ReportsView, P.DocumentsView, P.DocumentsMonitor })
            Assert.Contains(read, perms);
        // Only reads: every permission is a view, the status board, a document category (read with documents.view) or notifications.
        Assert.All(perms, p => Assert.True(
            p.EndsWith(".view", StringComparison.Ordinal) || p.StartsWith("documents.cat.", StringComparison.Ordinal)
            || p == P.DocumentsMonitor || p == P.WorkersDetailsView || ExcelAiReadOnly.Contains(p), $"{p} is not a read permission"));
        // Excel AI in read-only mode: it reads, analyses, simulates and exports, but never uploads, applies or schedules.
        foreach (var write in new[] { P.ExcelAiUploadExternal, P.ExcelAiApplyDraft, P.ExcelAiScheduleReport, P.ExcelAiManageSettings, P.ExcelAiViewAllSessions })
            Assert.DoesNotContain(write, perms);
        Assert.DoesNotContain(P.ApprovalsDecide, perms);
        Assert.DoesNotContain(P.DocumentsCreate, perms);
        // Personal worker details stay with HR.
        Assert.DoesNotContain(P.WorkersManage, perms);
    }

    [Fact]
    public void The_planning_officer_prepares_plans_but_the_manager_approves_and_publishes()
    {
        var perms = PermsOf(R.PlanningOfficer);
        Assert.Equal(RoleScope.Factory, AccessCatalog.Role(R.PlanningOfficer)!.Scope);
        foreach (var work in new[] { P.PlanningStylesManage, P.PlanningAllocationsManage, P.PlanningTargetsManage, P.PlanningPlansManage,
                                     P.PlanningSetup, P.ProductionView, P.ProductionManage })
            Assert.Contains(work, perms);
        Assert.Contains(P.PlanningOrdersManage, perms);
        foreach (var decision in new[] { P.PlanningPlansApprove, P.PlanningPlansPublish, P.ApprovalsDecide,
                                         P.ApprovalsDecideHigh, P.ProductionSetup, P.LinesManage, P.WorkersManage })
            Assert.DoesNotContain(decision, perms);
        Assert.Contains(P.PlanningPlansApprove, PermsOf(R.FactoryManager));
        Assert.Contains(P.PlanningPlansPublish, PermsOf(R.FactoryManager));
    }

    [Fact]
    public void The_maintenance_officer_keeps_machine_maintenance_and_the_device_administrator_no_longer_does()
    {
        var perms = PermsOf(R.MaintenanceOfficer);
        Assert.Equal(RoleScope.Factory, AccessCatalog.Role(R.MaintenanceOfficer)!.Scope);
        foreach (var work in new[] { P.DocumentsView, P.DocumentsCreate, P.DocCatMaintenance, P.DevicesView, P.ProductionView, P.InventoryView })
            Assert.Contains(work, perms);
        // Reads machine health but doesn't configure devices, move stock or decide anything.
        foreach (var other in new[] { P.DevicesManage, P.DevicesSimulate, P.InventoryManage, P.ProductionManage, P.DocumentsReview, P.ApprovalsDecide, P.WorkersView })
            Assert.DoesNotContain(other, perms);
        Assert.DoesNotContain(P.DocCatMaintenance, PermsOf(R.DeviceAdmin));
    }

    [Fact]
    public void The_security_officer_keeps_the_gate_log_and_visitors_and_sees_no_store_documents()
    {
        var perms = PermsOf(R.SecurityOfficer);
        Assert.Equal(RoleScope.Factory, AccessCatalog.Role(R.SecurityOfficer)!.Scope);
        // Gate staff often see an accident first, so they may raise a medical emergency (and nothing else medical).
        Assert.Equal(new[] { P.DocCatSecurity, P.DocumentsCreate, P.DocumentsView, P.NotificationsView, P.MedicalEmergencyReport }.OrderBy(x => x), perms.OrderBy(x => x));
        Assert.DoesNotContain(P.DocCatStore, perms);
        Assert.Contains(P.DocCatSecurity, PermsOf(R.FactoryManager));
    }

    [Fact]
    public void Super_admin_grants_every_role_factory_admin_grants_only_lower_roles_and_nobody_else_grants_anything()
    {
        string[] Grantable(string role) => AccessCatalog.GrantableBy(new[] { role }, PermsOf(role).ToArray()).OrderBy(x => x).ToArray();

        Assert.Equal(AccessCatalog.AllRoles.Select(r => r.Id).OrderBy(x => x), Grantable(R.SuperAdmin));
        var lower = new[] { R.FactoryManager, R.ProductionSupervisor, R.MonitoringOperator, R.HrOfficer, R.DeviceAdmin, R.Worker,
            R.DocumentController, R.Merchandiser, R.StoreOfficer, R.QcOfficer, R.ComplianceOfficer, R.CommercialOfficer,
            R.ManagementViewer, R.PlanningOfficer, R.ProcurementOfficer, R.AccountsOfficer, R.MaintenanceOfficer, R.SecurityOfficer,
            R.MedicalAdmin, R.Doctor, R.Nurse };
        Assert.Equal(lower.OrderBy(x => x), Grantable(R.FactoryAdmin));
        foreach (var role in lower)
            Assert.Empty(Grantable(role));
    }

    [Fact]
    public void Clinical_permissions_reach_only_the_medical_roles()
    {
        var medical = new[] { R.MedicalAdmin, R.Doctor, R.Nurse };
        var privatePerms = AccessCatalog.AllPermissions.Where(p => p.HealthPrivate).Select(p => p.Code).ToList();
        Assert.Contains(P.MedicalRecordsView, privatePerms);
        Assert.Contains(P.MedicalPrescribe, privatePerms);
        Assert.DoesNotContain(P.MedicalView, privatePerms);
        Assert.DoesNotContain(P.MedicalReportsAggregate, privatePerms);
        foreach (var role in AccessCatalog.AllRoles.Where(r => !medical.Contains(r.Id)))
            Assert.True(!role.Permissions.Intersect(privatePerms).Any(), $"{role.Id} holds a clinical permission");
        Assert.All(medical, r => Assert.Equal(RoleScope.Factory, AccessCatalog.Role(r)!.Scope));
        // HR, supervisors and managers: no records; managers and compliance read anonymised aggregates only.
        foreach (var r in new[] { R.HrOfficer, R.ProductionSupervisor, R.FactoryManager, R.ComplianceOfficer, R.ManagementViewer, R.FactoryAdmin, R.SuperAdmin })
        {
            Assert.DoesNotContain(P.MedicalRecordsView, PermsOf(r));
            Assert.DoesNotContain(P.MedicalAuditView, PermsOf(r));
        }
        Assert.Contains(P.MedicalReportsAggregate, PermsOf(R.FactoryManager));
        Assert.Contains(P.MedicalEmergencyReport, PermsOf(R.ProductionSupervisor));
        Assert.True(AccessCatalog.IsHealthPrivate(P.MedicalRecordsView));
        Assert.False(AccessCatalog.IsHealthPrivate(P.ProductionView));
    }

    [Fact]
    public void Only_prescribers_prescribe_and_the_medical_admin_reads_records_but_makes_no_clinical_decision()
    {
        Assert.Equal(new[] { R.Doctor },
            AccessCatalog.AllRoles.Where(r => r.Permissions.Contains(P.MedicalPrescribe)).Select(r => r.Id));
        Assert.Equal(new[] { R.Doctor },
            AccessCatalog.AllRoles.Where(r => r.Permissions.Contains(P.MedicalClinicalDecide)).Select(r => r.Id));
        var admin = PermsOf(R.MedicalAdmin);
        Assert.Contains(P.MedicalRecordsView, admin);
        Assert.Contains(P.MedicalAuditView, admin);
        Assert.DoesNotContain(P.MedicalRecordsManage, admin);
        Assert.DoesNotContain(P.MedicalPrescribe, admin);
        // The merged duties: the admin handles welfare, safety and referrals; the nurse keeps the medicine store; the doctor refers.
        Assert.Contains(P.MedicalComplaintsManage, admin);
        Assert.Contains(P.MedicalOccupationalManage, admin);
        Assert.Contains(P.MedicalReferralsManage, admin);
        Assert.Contains(P.MedicalPharmacyManage, PermsOf(R.Nurse));
        Assert.Contains(P.MedicalPharmacyDispense, PermsOf(R.Nurse));
        Assert.DoesNotContain(P.MedicalPrescribe, PermsOf(R.Nurse));
        Assert.Contains(P.MedicalReferralsManage, PermsOf(R.Doctor));
    }

    [Fact]
    public void Every_retired_medical_role_hands_over_to_a_role_with_all_its_duties()
    {
        Assert.Equal(new[] { R.MedicalAdmin, R.Doctor, R.Nurse }, R.Medical);
        Assert.Equal(5, R.Retired.Count);
        Assert.All(R.Retired, kv =>
        {
            Assert.False(AccessCatalog.IsRole(kv.Key), $"{kv.Key} is still a role");
            Assert.Contains(kv.Value, R.Medical);
        });
        Assert.Equal(R.Doctor, R.Retired["MedicalOfficer"]);
        Assert.Equal(R.Nurse, R.Retired["MedicalStoreOfficer"]);
        Assert.Equal(R.MedicalAdmin, R.Retired["WelfareOfficer"]);
        Assert.Equal(R.MedicalAdmin, R.Retired["HealthSafetyOfficer"]);
        Assert.Equal(R.MedicalAdmin, R.Retired["ExternalReferralCoordinator"]);
    }

    [Fact]
    public void An_administrator_can_appoint_medical_staff_without_holding_clinical_permissions()
    {
        var adminPerms = PermsOf(R.FactoryAdmin).ToArray();
        Assert.True(AccessCatalog.CanGrant(new[] { R.FactoryAdmin }, adminPerms, R.Doctor));
        Assert.True(AccessCatalog.CanGrant(new[] { R.FactoryAdmin }, adminPerms, R.MedicalAdmin));
        // ... but still not a role with an ordinary permission they lack.
        Assert.False(AccessCatalog.CanGrant(new[] { R.FactoryAdmin }, adminPerms.Where(p => p != P.MedicalView).ToArray(), R.Doctor));
        Assert.False(AccessCatalog.CanGrant(new[] { R.Doctor }, PermsOf(R.Doctor).ToArray(), R.Nurse));
    }

    [Fact]
    public void Nobody_can_grant_a_role_whose_permissions_they_lack()
    {
        // A Factory Admin token missing one permission of Factory Manager can't grant it.
        var perms = PermsOf(R.FactoryAdmin).Where(p => p != P.AgentsRun).ToArray();
        Assert.False(AccessCatalog.CanGrant(new[] { R.FactoryAdmin }, perms, R.FactoryManager));
        Assert.True(AccessCatalog.CanGrant(new[] { R.FactoryAdmin }, perms, R.Worker));
        Assert.False(AccessCatalog.CanGrant(new[] { R.FactoryAdmin }, PermsOf(R.FactoryAdmin).ToArray(), "Root"));
    }

    [Fact]
    public void Scope_is_the_widest_of_the_roles()
    {
        Assert.Equal(RoleScope.Self, AccessCatalog.ScopeFor(Array.Empty<string>()));
        Assert.Equal(RoleScope.Line, AccessCatalog.ScopeFor(new[] { R.Worker, R.ProductionSupervisor }));
        Assert.Equal(RoleScope.Factory, AccessCatalog.ScopeFor(new[] { R.ProductionSupervisor, R.HrOfficer }));
        Assert.Equal(RoleScope.Platform, AccessCatalog.ScopeFor(new[] { R.Worker, R.SuperAdmin }));
        Assert.Equal(R.FactoryManager, AccessCatalog.PrimaryRole(new[] { R.Worker, R.FactoryManager, R.ProductionSupervisor }));
    }

    [Fact]
    public void Access_context_scopes_factories_and_lines()
    {
        var f1 = Guid.NewGuid();
        var f2 = Guid.NewGuid();
        var supervisor = new AccessContext(Guid.NewGuid(), "s@x", new[] { R.ProductionSupervisor }, PermsOf(R.ProductionSupervisor), new[] { f1 }, new[] { "line-1" });
        Assert.True(supervisor.IsLineScoped);
        Assert.True(supervisor.CanAccessLine("line-1", f1));
        Assert.False(supervisor.CanAccessLine("line-2", f1));
        Assert.False(supervisor.CanAccessLine("line-1", f2));
        Assert.False(supervisor.CanAccessFactory(f2));

        var hr = new AccessContext(Guid.NewGuid(), "h@x", new[] { R.HrOfficer }, PermsOf(R.HrOfficer), new[] { f1 }, Array.Empty<string>());
        Assert.True(hr.CanAccessLine("line-9", f1));
        Assert.False(hr.CanAccessLine("line-9", f2));
        Assert.False(hr.CanAccessLine("line-9", null));

        var super = new AccessContext(Guid.NewGuid(), "a@x", new[] { R.SuperAdmin }, PermsOf(R.SuperAdmin), Array.Empty<Guid>(), Array.Empty<string>());
        Assert.True(super.CanAccessFactory(f2));
        Assert.True(super.IsPlatform);
    }

    [Fact]
    public void Issued_tokens_carry_roles_permissions_scope_and_stamp_and_round_trip_into_the_access_context()
    {
        var factory = new FactoryRef(Guid.NewGuid(), "DHK-1", "Dhaka 1");
        var snapshot = TestAccess.Snapshot(Guid.NewGuid(), "sup@tests.local", new[] { R.ProductionSupervisor },
            PermsOf(R.ProductionSupervisor), "stamp-123", new[] { factory }, new[] { "line-4" });
        var token = _factory.Services.GetRequiredService<ITokenService>().IssueAccessToken(snapshot, out var ttl);
        Assert.InRange(ttl, 60, 3600);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.Equal("stamp-123", jwt.Claims.Single(c => c.Type == AccessClaims.SecurityStamp).Value);
        Assert.Equal(PermsOf(R.ProductionSupervisor).OrderBy(x => x),
            jwt.Claims.Where(c => c.Type == AccessClaims.Permission).Select(c => c.Value).OrderBy(x => x));
        Assert.Equal(factory.Id.ToString(), jwt.Claims.Single(c => c.Type == AccessClaims.Factory).Value);
        Assert.Equal("line-4", jwt.Claims.Single(c => c.Type == AccessClaims.Line).Value);
        Assert.DoesNotContain(jwt.Claims, c => c.Type == AccessClaims.MustChangePassword);
    }
}
