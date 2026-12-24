using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BunonBrain.Api.Authorization;
using BunonBrain.Application.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using P = BunonBrain.Application.Access.Permissions;

namespace BunonBrain.Api.Tests;

/// <summary>How an endpoint is guarded: public, any signed-in user, or any one of some permissions.</summary>
public sealed record Gate(string Kind, IReadOnlyList<string> AnyOf)
{
    public static readonly Gate Anonymous = new("anonymous", Array.Empty<string>());
    public static readonly Gate Authenticated = new("authenticated", Array.Empty<string>());
    public static Gate Perm(params string[] anyOf) => new("permission", anyOf.OrderBy(p => p, StringComparer.Ordinal).ToArray());
    /// <summary>Only the named service principal (service key), never a person.</summary>
    public static Gate Service(string name) => new("service", new[] { name });
    public bool IsPermission => Kind == "permission";
    public bool IsService => Kind == "service";
    public override string ToString() => IsPermission ? $"perm({string.Join("|", AnyOf)})" : IsService ? $"service({AnyOf[0]})" : Kind;
    public bool Same(Gate other) => Kind == other.Kind && AnyOf.SequenceEqual(other.AnyOf);
}

/// <summary>
/// The declared guard of every endpoint the API maps. Adding an endpoint
/// without adding a row here fails
/// <see cref="EndpointAccessMatrixTests.Every_mapped_endpoint_has_a_declared_access_level"/>,
/// and a row that disagrees with the endpoint's attributes fails
/// <see cref="EndpointAccessMatrixTests.Endpoint_metadata_matches_the_declared_access_level"/>.
/// </summary>
public static class EndpointMatrix
{
    private static readonly Gate Anon = Gate.Anonymous, Auth = Gate.Authenticated;
    private static Gate G(params string[] p) => Gate.Perm(p);

    /// <summary>Anybody who may open at least one analytics module; the service checks the module itself.</summary>
    private static Gate AnyModule() => G(P.ProductionView, P.PlanningView, P.QcView, P.DocCatMaintenance, P.DevicesView, P.MerchandisingView, P.InventoryView, P.DocCatProcurement, P.DocCatAccounts,
        P.DocCatCommercial, P.WorkersView, P.AttendanceView, P.DocCatCompliance, P.MedicalReportsAggregate, P.DocumentsView, P.MonitoringView, P.ApprovalsView, P.ExcelAiView, P.DocumentsControl, P.AuditView);

    public static readonly IReadOnlyList<(string Method, string Route, Gate Gate)> Rows = new (string, string, Gate)[]
    {
        // Intentionally public.
        ("*",     "/health",                    Anon),
        ("POST",  "/api/auth/login",            Anon),
        ("POST",  "/api/auth/refresh",          Anon),
        ("POST",  "/api/auth/logout",           Anon),
        ("GET",   "/api/auth/options",          Anon),
        ("POST",  "/api/auth/register",         Anon),
        ("POST",  "/api/auth/forgot-password",  Anon),
        ("POST",  "/api/auth/reset-password",   Anon),
        // Interactive demo (404 unless DEMO_MODE=true): the shared credential and the
        // reviewer's refresh cookie are checked inside; the operator routes need X-Demo-Admin-Key.
        ("GET",   "/api/auth/demo",             Anon),
        ("POST",  "/api/auth/demo/login",       Anon),
        ("GET",   "/api/auth/demo/session",     Anon),
        ("POST",  "/api/auth/demo/switch",      Anon),
        ("GET",   "/api/auth/judge",            Anon),
        ("POST",  "/api/auth/judge",            Anon),
        ("GET",   "/api/demo/admin/sessions",   Anon),
        ("POST",  "/api/demo/admin/sessions/{id}/revoke", Anon),
        ("POST",  "/api/demo/admin/sessions/revoke-all", Anon),
        ("POST",  "/api/demo/admin/reset",      Anon),
        ("POST",  "/api/inquiries",             Anon),
        ("GET",   "/api/site-settings/hero",    Anon),
        ("GET",   "/api/site-settings/demo-video", Anon),
        // A device posting with its own key (X-Device-Id + X-Device-Key, checked by the endpoint; rate-limited).
        ("POST",  "/api/iot/device/{channel}",  Anon),

        // Any signed-in user: identity and own account only.
        ("GET",   "/",                          Auth),
        ("GET",   "/api/auth/me",               Auth),
        ("GET",   "/api/account/profile",       Auth),
        ("PUT",   "/api/account/profile",       Auth),
        ("POST",  "/api/account/password",      Auth),

        // Users, roles, factories, workers, audit.
        ("GET",   "/api/users",                       G(P.UsersView)),
        ("POST",  "/api/users",                       G(P.UsersCreate)),
        ("GET",   "/api/users/{id}",                  G(P.UsersView)),
        ("PUT",   "/api/users/{id}",                  G(P.UsersUpdate)),
        ("POST",  "/api/users/{id}/status",           G(P.UsersDeactivate)),
        ("PUT",   "/api/users/{id}/roles",            G(P.RolesAssign)),
        ("PUT",   "/api/users/{id}/scope",            G(P.UsersUpdate)),
        ("POST",  "/api/users/{id}/reset-password",   G(P.UsersResetPassword)),
        ("GET",   "/api/users/{id}/activity",         G(P.AuditView)),
        ("GET",   "/api/roles",                       G(P.RolesView)),
        ("GET",   "/api/roles/{id}",                  G(P.RolesView)),
        ("GET",   "/api/permissions",                 G(P.RolesView)),
        ("GET",   "/api/factories",                   G(P.FactoriesView, P.UsersView)),
        ("POST",  "/api/factories",                   G(P.FactoriesManage)),
        ("GET",   "/api/factories/{id}",              G(P.FactoriesView, P.UsersView)),
        ("PUT",   "/api/factories/{id}",              G(P.FactoriesManage)),
        ("POST",  "/api/factories/{id}/status",       G(P.FactoriesManage)),
        ("GET",   "/api/factories/{id}/lines",        G(P.LinesView, P.UsersUpdate)),
        ("GET",   "/api/factories/unassigned-lines",  G(P.LinesManage)),
        ("PUT",   "/api/factories/{id}/lines/{lineId}",    G(P.LinesManage)),
        ("DELETE","/api/factories/{id}/lines/{lineId}",    G(P.LinesManage)),
        ("GET",   "/api/factories/{factoryId}/departments",                G(P.WorkersView, P.DepartmentsManage, P.LinesView)),
        ("POST",  "/api/factories/{factoryId}/departments",                G(P.DepartmentsManage)),
        ("PUT",   "/api/factories/{factoryId}/departments/{departmentId}", G(P.DepartmentsManage)),
        ("GET",   "/api/factories/{factoryId}/floors",                     G(P.WorkersView, P.LinesView)),
        ("POST",  "/api/factories/{factoryId}/floors",                     G(P.LinesManage)),
        ("PUT",   "/api/factories/{factoryId}/floors/{floorId}",           G(P.LinesManage)),
        ("GET",   "/api/workers",                     G(P.WorkersView)),
        ("POST",  "/api/workers",                     G(P.WorkersManage)),
        ("GET",   "/api/workers/me",                  G(P.SelfView)),
        ("GET",   "/api/workers/statistics",          G(P.WorkersView)),
        ("GET",   "/api/workers/export",              G(P.WorkersDetailsView, P.WorkersManage)),
        ("GET",   "/api/workers/import/template",     G(P.WorkersManage)),
        ("POST",  "/api/workers/import",              G(P.WorkersManage)),
        ("GET",   "/api/workers/{id}",                G(P.WorkersView, P.SelfView)),
        ("PUT",   "/api/workers/{id}",                G(P.WorkersManage)),
        ("GET",   "/api/workers/{id}/profile",        G(P.WorkersView, P.SelfView)),
        ("PATCH", "/api/workers/{id}/status",         G(P.WorkersManage)),
        ("PUT",   "/api/workers/{id}/workstation",    G(P.WorkersAssign, P.WorkersManage)),
        ("PUT",   "/api/workers/{id}/account",        G(P.UsersUpdate)),
        ("POST",  "/api/workers/{id}/account",        G(P.UsersCreate)),
        ("GET",   "/api/workers/{id}/photo",          G(P.WorkersView, P.SelfView)),
        ("PUT",   "/api/workers/{id}/photo",          G(P.WorkersManage)),
        ("DELETE", "/api/workers/{id}/photo",         G(P.WorkersManage)),
        ("GET",   "/api/workers/{id}/cards",          G(P.WorkersManage)),
        ("POST",  "/api/workers/{id}/cards",          G(P.WorkersManage)),
        ("PATCH", "/api/workers/{id}/cards/{cardId}", G(P.WorkersManage)),
        ("GET",   "/api/workers/{id}/assignments",    G(P.WorkersView, P.SelfView)),

        // Workstations, machines and assignments.
        ("GET",   "/api/workstations",                G(P.WorkersView, P.LinesView, P.WorkersAssign)),
        ("GET",   "/api/workstations/{id}",           G(P.WorkersView, P.LinesView, P.WorkersAssign)),
        ("POST",  "/api/workstations",                G(P.LinesManage)),
        ("POST",  "/api/workstations/bulk",           G(P.LinesManage)),
        ("PUT",   "/api/workstations/{id}",           G(P.LinesManage)),
        ("GET",   "/api/workstations/{id}/assignments", G(P.WorkersView)),
        ("GET",   "/api/machines",                    G(P.LinesView, P.DevicesView, P.WorkersAssign)),
        ("POST",  "/api/machines",                    G(P.LinesManage, P.DevicesManage)),
        ("PUT",   "/api/machines/{id}",               G(P.LinesManage, P.DevicesManage)),
        ("GET",   "/api/assignments",                 G(P.WorkersView)),
        ("GET",   "/api/assignments/active",          G(P.WorkersView)),
        ("GET",   "/api/assignments/statistics",      G(P.WorkersView)),
        ("GET",   "/api/assignments/{id}",            G(P.WorkersView, P.SelfView)),
        ("POST",  "/api/assignments",                 G(P.WorkersAssign)),
        ("POST",  "/api/assignments/{id}/transfer",   G(P.WorkersAssign)),
        ("POST",  "/api/assignments/{id}/end",        G(P.WorkersAssign)),
        // Shifts, attendance, breaks, overtime and the RFID simulator.
        ("GET",   "/api/shifts",                      G(P.AttendanceView, P.ShiftsManage, P.ShiftsAssign)),
        ("GET",   "/api/shifts/{id}",                 G(P.AttendanceView, P.ShiftsManage, P.ShiftsAssign)),
        ("POST",  "/api/shifts",                      G(P.ShiftsManage)),
        ("PUT",   "/api/shifts/{id}",                 G(P.ShiftsManage)),
        ("GET",   "/api/shift-assignments",           G(P.AttendanceView, P.ShiftsAssign)),
        ("POST",  "/api/shift-assignments",           G(P.ShiftsAssign)),
        ("POST",  "/api/shift-assignments/{id}/end",  G(P.ShiftsAssign)),
        ("GET",   "/api/workers/{id}/shift-assignments", G(P.AttendanceView, P.SelfView)),
        ("POST",  "/api/attendance/check-in",         G(P.AttendanceRecord)),
        ("POST",  "/api/attendance/check-out",        G(P.AttendanceRecord)),
        ("POST",  "/api/attendance/events",           G(P.DevicesManage)),
        ("GET",   "/api/attendance",                  G(P.AttendanceView)),
        ("GET",   "/api/attendance/statistics",       G(P.AttendanceView)),
        ("GET",   "/api/attendance/holidays",         G(P.AttendanceView)),
        ("POST",  "/api/attendance/holidays",         G(P.AttendanceManage)),
        ("DELETE", "/api/attendance/holidays/{id}",   G(P.AttendanceManage)),
        ("GET",   "/api/attendance/events",           G(P.AttendanceView)),
        ("GET",   "/api/attendance/sessions/{id}",    G(P.AttendanceView, P.SelfView)),
        ("POST",  "/api/attendance/{id}/correction",  G(P.AttendanceManage)),
        ("POST",  "/api/attendance/corrections",      G(P.AttendanceManage)),
        ("GET",   "/api/attendance/corrections",      G(P.AttendanceManage, P.AttendanceApprove)),
        ("POST",  "/api/attendance/corrections/{id}/approve", G(P.AttendanceApprove)),
        ("POST",  "/api/attendance/corrections/{id}/reject",  G(P.AttendanceApprove)),
        ("POST",  "/api/attendance/review/run",       G(P.AttendanceManage)),
        ("GET",   "/api/attendance/report",           G(P.AttendanceView)),
        ("GET",   "/api/attendance/report/export",    G(P.AttendanceView)),
        ("GET",   "/api/attendance/policy",           G(P.AttendanceView, P.ShiftsManage)),
        ("PUT",   "/api/attendance/policy",           G(P.AttendanceManage)),
        ("GET",   "/api/attendance/readers",          G(P.AttendanceManage, P.DevicesView)),
        ("POST",  "/api/attendance/readers",          G(P.DevicesManage)),
        ("PUT",   "/api/attendance/readers/{id}",     G(P.DevicesManage)),
        ("GET",   "/api/attendance/{workerId}",       G(P.AttendanceView, P.SelfView)),
        ("POST",  "/api/breaks/start",                G(P.AttendanceRecord)),
        ("POST",  "/api/breaks/end",                  G(P.AttendanceRecord)),
        ("GET",   "/api/breaks",                      G(P.AttendanceView)),
        ("GET",   "/api/overtime",                    G(P.OvertimeView, P.OvertimeApprove)),
        ("GET",   "/api/overtime/{id}",               G(P.OvertimeView, P.OvertimeApprove, P.SelfView)),
        ("POST",  "/api/overtime/request",            G(P.OvertimeManage)),
        ("POST",  "/api/overtime/{id}/submit",        G(P.OvertimeManage)),
        ("POST",  "/api/overtime/{id}/approve",       G(P.OvertimeApprove)),
        ("POST",  "/api/overtime/{id}/reject",        G(P.OvertimeApprove)),
        ("POST",  "/api/overtime/{id}/cancel",        G(P.OvertimeManage)),
        ("POST",  "/api/overtime/{id}/confirm-payable", G(P.AttendanceManage)),
        ("GET",   "/api/simulator/rfid/readers",      G(P.AttendanceManage)),
        ("GET",   "/api/simulator/rfid/events",       G(P.AttendanceManage)),
        ("POST",  "/api/simulator/rfid/check-in",     G(P.AttendanceManage)),
        ("POST",  "/api/simulator/rfid/check-out",    G(P.AttendanceManage)),
        ("POST",  "/api/simulator/rfid/break-start",  G(P.AttendanceManage)),
        ("POST",  "/api/simulator/rfid/break-end",    G(P.AttendanceManage)),

        // Cameras, zones and devices, the device ingestion contract and the device simulator.
        ("GET",   "/api/cameras",                     G(P.CamerasView)),
        ("GET",   "/api/cameras/overview",            G(P.CamerasView)),
        ("POST",  "/api/cameras",                     G(P.CamerasManage)),
        ("GET",   "/api/cameras/{id}",                G(P.CamerasView)),
        ("PUT",   "/api/cameras/{id}",                G(P.CamerasManage)),
        ("PATCH", "/api/cameras/{id}/status",         G(P.CamerasManage)),
        ("DELETE","/api/cameras/{id}",                G(P.CamerasManage)),
        ("PUT",   "/api/cameras/{id}/coverage",       G(P.CamerasManage)),
        ("GET",   "/api/cameras/{id}/sources",        G(P.CamerasView)),
        ("PUT",   "/api/cameras/{id}/source",         G(P.CamerasManage)),
        ("PUT",   "/api/cameras/{id}/source/video",   G(P.CamerasManage)),
        ("GET",   "/api/cameras/{id}/source/video",   G(P.CamerasView)),
        ("PUT",   "/api/cameras/{id}/reference-frame", G(P.CamerasManage)),
        ("GET",   "/api/cameras/{id}/reference-frame", G(P.CamerasView)),
        ("GET",   "/api/cameras/{id}/zones",          G(P.CamerasView)),
        ("POST",  "/api/cameras/{id}/zones",          G(P.CamerasManage)),
        ("PUT",   "/api/camera-zones/{id}",           G(P.CamerasManage)),
        ("GET",   "/api/camera-zones/{id}/history",   G(P.CamerasView)),
        ("GET",   "/api/devices",                     G(P.DevicesView)),
        ("GET",   "/api/devices/health",              G(P.DevicesView)),
        ("POST",  "/api/devices/health/check",        G(P.DevicesManage)),
        ("GET",   "/api/devices/events",              G(P.DevicesLogsView, P.DevicesManage)),
        ("POST",  "/api/devices/ingest",              G(P.DevicesManage)),
        ("POST",  "/api/devices",                     G(P.DevicesManage)),
        ("GET",   "/api/devices/{id}",                G(P.DevicesView)),
        ("PUT",   "/api/devices/{id}",                G(P.DevicesManage)),
        ("PATCH", "/api/devices/{id}/status",         G(P.DevicesManage)),
        ("DELETE","/api/devices/{id}",                G(P.DevicesManage)),
        ("POST",  "/api/devices/{id}/heartbeat",      G(P.DevicesManage)),
        ("POST",  "/api/devices/{id}/events",         G(P.DevicesManage)),
        ("GET",   "/api/devices/{id}/events",         G(P.DevicesLogsView, P.DevicesManage)),
        ("GET",   "/api/devices/{id}/heartbeats",     G(P.DevicesLogsView, P.DevicesManage)),
        ("GET",   "/api/simulator/devices",           G(P.DevicesSimulate)),
        ("GET",   "/api/simulator/devices/events",    G(P.DevicesSimulate)),
        ("POST",  "/api/simulator/devices/online",    G(P.DevicesSimulate)),
        ("POST",  "/api/simulator/devices/offline",   G(P.DevicesSimulate)),
        ("POST",  "/api/simulator/devices/heartbeat", G(P.DevicesSimulate)),
        ("POST",  "/api/simulator/devices/error",     G(P.DevicesSimulate)),

        ("GET",   "/api/audit",                       G(P.AuditView)),
        ("GET",   "/api/inquiries",                   G(P.InquiriesManage)),
        ("PATCH", "/api/inquiries/{id}",              G(P.InquiriesManage)),
        ("PUT",   "/api/site-settings/hero",          G(P.PlatformSettingsManage)),
        ("PUT",   "/api/site-settings/demo-video",    G(P.PlatformSettingsManage)),
        ("DELETE", "/api/site-settings/demo-video",   G(P.PlatformSettingsManage)),

        // Knowledge & AI.
        ("POST",  "/api/ask",                   G(P.KnowledgeView)),
        ("GET",   "/api/ask/status",            G(P.KnowledgeView)),
        ("GET",   "/api/ask/conversations",     G(P.KnowledgeView)),
        ("GET",   "/api/ask/conversations/{conversationId}", G(P.KnowledgeView)),
        ("DELETE", "/api/ask/conversations/{conversationId}", G(P.KnowledgeView)),
        ("GET",   "/api/ask/images/{store}/{assetId}", G(P.KnowledgeView)),
        ("GET",   "/api/agents",                G(P.KnowledgeView)),
        ("POST",  "/api/agents/{agentId}/run",  G(P.AgentsRun)),
        ("GET",   "/api/agents/{agentId}/working", G(P.KnowledgeView)),

        // Excel AI Analysis (404 feature_disabled while EXCEL_AI_ENABLED is off).
        ("GET",    "/api/excel-ai/status",          G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/sessions",        G(P.ExcelAiView)),
        ("POST",   "/api/excel-ai/sessions",        G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/sessions/{id}",   G(P.ExcelAiView)),
        ("PUT",    "/api/excel-ai/sessions/{id}",   G(P.ExcelAiView)),
        ("DELETE", "/api/excel-ai/sessions/{id}",   G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/catalog",          G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/catalog/{source}", G(P.ExcelAiQueryInternal)),
        ("POST",   "/api/excel-ai/catalog/query",    G(P.ExcelAiQueryInternal)),
        ("POST",   "/api/excel-ai/uploads/init",           G(P.ExcelAiUploadExternal)),
        ("PUT",    "/api/excel-ai/uploads/{id}/content",   G(P.ExcelAiUploadExternal)),
        ("POST",   "/api/excel-ai/uploads/{id}/complete",  G(P.ExcelAiUploadExternal)),
        ("GET",    "/api/excel-ai/datasets",               G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/datasets/{id}",          G(P.ExcelAiView)),
        ("POST",   "/api/excel-ai/datasets/{id}/mapping",  G(P.ExcelAiUploadExternal)),
        ("DELETE", "/api/excel-ai/datasets/{id}",          G(P.ExcelAiView)),
        ("POST",   "/api/excel-ai/sessions/{id}/messages", G(P.ExcelAiRunAnalysis)),
        ("GET",    "/api/excel-ai/runs/{id}",              G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/runs/{id}/events",       G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/runs/{id}/replay",       G(P.ExcelAiView)),
        ("POST",   "/api/excel-ai/runs/{id}/cancel",       G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/runs/{id}/scenario",     G(P.ExcelAiSimulate)),
        ("POST",   "/api/excel-ai/runs/{id}/simulate",     G(P.ExcelAiSimulate)),
        ("POST",   "/api/excel-ai/actions/export",         G(P.ExcelAiExport)),
        ("POST",   "/api/excel-ai/actions/apply-draft",    G(P.ExcelAiApplyDraft)),
        ("GET",    "/api/excel-ai/runs/{id}/orders",       G(P.ExcelAiApplyDraft)),
        ("GET",    "/api/excel-ai/proposals/{id}",         G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/rulesets",               G(P.ExcelAiView)),
        ("POST",   "/api/excel-ai/rulesets",               G(P.ExcelAiManageSettings)),
        ("POST",   "/api/excel-ai/rulesets/{id}/approve",  G(P.ExcelAiManageSettings)),
        ("POST",   "/api/excel-ai/rulesets/{id}/reject",   G(P.ExcelAiManageSettings)),
        ("GET",    "/api/excel-ai/templates",              G(P.ExcelAiScheduleReport)),
        ("POST",   "/api/excel-ai/templates",              G(P.ExcelAiScheduleReport)),
        ("PUT",    "/api/excel-ai/templates/{id}",         G(P.ExcelAiScheduleReport)),
        ("DELETE", "/api/excel-ai/templates/{id}",         G(P.ExcelAiScheduleReport)),
        ("POST",   "/api/excel-ai/templates/{id}/run",     G(P.ExcelAiRunAnalysis)),
        ("POST",   "/api/excel-ai/runs/{id}/feedback",     G(P.ExcelAiView)),
        ("GET",    "/api/excel-ai/metrics",                G(P.ExcelAiManageSettings)),
        ("GET",    "/api/excel-ai/settings",        G(P.ExcelAiManageSettings)),
        ("PUT",    "/api/excel-ai/settings",        G(P.ExcelAiManageSettings)),
        ("GET",   "/api/insights",              G(P.KnowledgeView)),
        ("GET",   "/api/insights/{id}",         G(P.KnowledgeView)),
        ("GET",   "/api/brain/graph",           G(P.KnowledgeView)),
        ("GET",   "/api/brain/map",             G(P.KnowledgeView)),
        ("GET",   "/api/integrations/status",   G(P.DevicesView, P.KnowledgeView)),
        ("GET",   "/api/factories/{factoryId}/floor-status", G(P.MonitoringView, P.ProductionView)),
        ("GET",   "/api/rag/documents",         G(P.KnowledgeView, P.KnowledgeCompanyManage)),
        ("GET",   "/api/rag/status",            G(P.KnowledgeView, P.KnowledgeCompanyManage)),
        ("GET",   "/api/rag/usage",             G(P.KnowledgeManage, P.KnowledgeCompanyManage)),
        ("GET",   "/api/rag/usage/companies",   G(P.KnowledgeManage)),
        ("PUT",   "/api/rag/usage/limits/{factoryId}", G(P.KnowledgeManage)),
        ("POST",  "/api/rag/ingest",            G(P.KnowledgeManage, P.KnowledgeCompanyManage)),
        ("POST",  "/api/rag/ingest-pdf",        G(P.KnowledgeManage, P.KnowledgeCompanyManage)),
        ("DELETE","/api/rag/documents/{id}",    G(P.KnowledgeManage, P.KnowledgeCompanyManage)),
        ("POST",  "/api/rag/reindex",           G(P.KnowledgeManage)),
        ("GET",   "/api/rag/reindex/plan",      G(P.KnowledgeManage)),
        ("GET",   "/api/settings/llm",          G(P.KnowledgeView, P.PlatformSettingsManage)),
        ("GET",   "/api/settings/embedding",    G(P.KnowledgeView, P.KnowledgeCompanyManage, P.PlatformSettingsManage)),
        ("POST",  "/api/settings/llm",          G(P.PlatformSettingsManage)),
        ("POST",  "/api/settings/embedding",    G(P.PlatformSettingsManage)),
        ("POST",  "/api/settings/embedding/plan", G(P.PlatformSettingsManage)),
        ("GET",   "/api/brief/morning",         G(P.ReportsView)),

        // Monitoring & devices.
        ("GET",   "/api/floor-alerts",          G(P.MonitoringView, P.ProductionView)),
        ("PATCH", "/api/floor-alerts/{id}",     G(P.MonitoringAlertsReview, P.ProductionAlertsReview)),
        ("GET",   "/api/line-board",            G(P.ProductionView, P.MonitoringView)),
        ("POST",  "/api/line-board/refresh",    G(P.ProductionManage)),
        ("GET",   "/api/sensors/ingest",        G(P.DevicesView, P.MonitoringView)),
        ("GET",   "/api/sensors/latest",        G(P.DevicesView, P.MonitoringView)),
        ("GET",   "/api/sensors/snapshot",      G(P.DevicesView, P.MonitoringView)),
        ("POST",  "/api/sensors/ingest",        G(P.DevicesManage)),
        ("POST",  "/api/sensors/live",          G(P.DevicesManage)),
        ("*",     "/hubs/factory/negotiate",    G(P.MonitoringView, P.ProductionView, P.DevicesView)),
        ("*",     "/hubs/factory",              G(P.MonitoringView, P.ProductionView, P.DevicesView)),

        // Central monitoring.
        ("GET",   "/api/monitoring/overview",                 G(P.MonitoringView, P.DevicesView)),
        ("GET",   "/api/monitoring/contract",                 G(P.MonitoringView, P.DevicesView, P.MonitoringEventsIngest)),
        ("GET",   "/api/monitoring/activity",                 G(P.MonitoringView)),
        // Verified worker identity association.
        ("POST",  "/api/identity/rfid-reads",                 G(P.DevicesManage)),
        ("GET",   "/api/identity/reads",                      G(P.MonitoringView, P.DevicesView)),
        ("GET",   "/api/identity/readers",                    G(P.DevicesView, P.MonitoringView)),
        ("PUT",   "/api/identity/readers/{deviceId}/mapping", G(P.DevicesManage)),
        ("GET",   "/api/identity/readers/{deviceId}/mappings",G(P.DevicesView, P.MonitoringView)),
        ("GET",   "/api/identity/overview",                   G(P.MonitoringView)),
        ("GET",   "/api/identity/tracks",                     G(P.MonitoringView)),
        ("GET",   "/api/identity/associations",               G(P.MonitoringView)),
        ("GET",   "/api/identity/associations/{id}",          G(P.MonitoringView)),
        ("POST",  "/api/identity/associations/{id}/review",   G(P.MonitoringEventsReview)),
        ("POST",  "/api/identity/simulator",                  G(P.DevicesSimulate)),
        // Factory analytics and reports (each section also checks its data's permission).
        ("GET",   "/api/analytics/metrics",                  G(P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView)),
        ("GET",   "/api/analytics/overview",                 G(P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView)),
        ("GET",   "/api/analytics/production",               G(P.ProductionView, P.MonitoringView)),
        ("GET",   "/api/analytics/machines",                 G(P.MonitoringView, P.DevicesView, P.ProductionView)),
        ("GET",   "/api/analytics/workforce",                G(P.AttendanceView, P.OvertimeView, P.WorkersView)),
        ("GET",   "/api/analytics/activity",                 G(P.MonitoringView)),
        ("GET",   "/api/analytics/insights",                 G(P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView)),
        ("GET",   "/api/analytics/reports",                  G(P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView)),
        ("GET",   "/api/analytics/reports/{type}",           G(P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView)),
        ("GET",   "/api/analytics/reports/{type}/export",    G(P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView)),
        ("GET",   "/api/analytics/modules",                  AnyModule()),
        ("GET",   "/api/analytics/filters",                  AnyModule()),
        ("GET",   "/api/analytics/summary",                  AnyModule()),
        ("GET",   "/api/analytics/modules/{module}",         AnyModule()),
        ("GET",   "/api/analytics/modules/{module}/records", AnyModule()),
        ("GET",   "/api/analytics/modules/{module}/export",  AnyModule()),
        // Machine monitoring, production counters and IoT.
        ("POST",  "/api/iot/ingest/{channel}",               G(P.DevicesManage)),
        ("GET",   "/api/iot/overview",                       G(P.MonitoringView, P.DevicesView, P.ProductionView)),
        ("GET",   "/api/iot/machines",                       G(P.MonitoringView, P.DevicesView, P.ProductionView)),
        ("GET",   "/api/iot/machines/{id}",                  G(P.MonitoringView, P.DevicesView, P.ProductionView)),
        ("GET",   "/api/iot/machines/{id}/telemetry",        G(P.MonitoringView, P.DevicesView, P.ProductionView)),
        ("GET",   "/api/iot/machines/{id}/telemetry/daily",  G(P.MonitoringView, P.DevicesView, P.ProductionView)),
        ("GET",   "/api/iot/state-history",                  G(P.MonitoringView, P.DevicesView, P.ProductionView)),
        ("PUT",   "/api/iot/machines/{id}/profile",          G(P.DevicesManage)),
        ("POST",  "/api/iot/machines/{id}/maintenance",      G(P.DevicesManage)),
        ("GET",   "/api/iot/production",                     G(P.ProductionView, P.MonitoringView)),
        ("GET",   "/api/iot/production/counts",              G(P.ProductionView, P.MonitoringView)),
        ("GET",   "/api/iot/production/corrections",         G(P.ProductionView, P.MonitoringView)),
        ("POST",  "/api/iot/production/corrections",         G(P.ProductionManage)),
        ("POST",  "/api/iot/production/counter-reset",       G(P.ProductionManage, P.DevicesManage)),
        ("GET",   "/api/iot/devices",                        G(P.DevicesView, P.MonitoringView)),
        ("GET",   "/api/iot/devices/{id}",                   G(P.DevicesView, P.MonitoringView)),
        ("PUT",   "/api/iot/devices/{id}/config",            G(P.DevicesManage)),
        ("POST",  "/api/iot/devices/{id}/key",               G(P.DevicesManage)),
        ("DELETE","/api/iot/devices/{id}/key",               G(P.DevicesManage)),
        ("GET",   "/api/iot/bridge",                         G(P.DevicesView, P.MonitoringView)),
        ("GET",   "/api/iot/contract",                       G(P.DevicesView, P.MonitoringView)),
        ("POST",  "/api/iot/monitor/run",                    G(P.DevicesManage)),
        ("GET",   "/api/iot/simulator",                      G(P.DevicesSimulate)),
        ("POST",  "/api/iot/simulator/send",                 G(P.DevicesSimulate)),
        ("POST",  "/api/iot/simulator/setup",                G(P.DevicesManage)),
        ("GET",   "/api/iot/simulator/runs",                 G(P.DevicesSimulate)),
        ("POST",  "/api/iot/simulator/runs",                 G(P.DevicesSimulate)),
        ("POST",  "/api/iot/simulator/runs/{id}/stop",       G(P.DevicesSimulate)),
        ("GET",   "/api/monitoring/cameras",                  G(P.MonitoringView, P.CamerasView)),
        ("GET",   "/api/monitoring/cameras/{id}",             G(P.MonitoringView, P.CamerasView)),
        ("GET",   "/api/monitoring/events",                   G(P.MonitoringView, P.DevicesView)),
        ("POST",  "/api/monitoring/events",                   G(P.MonitoringEventsIngest)),
        ("GET",   "/api/monitoring/events/{id}",              G(P.MonitoringView, P.DevicesView)),
        ("POST",  "/api/monitoring/events/{id}/reviews",      G(P.MonitoringEventsReview)),
        ("GET",   "/api/monitoring/alerts",                   G(P.MonitoringView, P.DevicesView)),
        ("GET",   "/api/monitoring/alerts/{id}",              G(P.MonitoringView, P.DevicesView)),
        ("POST",  "/api/monitoring/alerts/{id}/acknowledge",  G(P.MonitoringAlertsReview)),
        ("POST",  "/api/monitoring/alerts/{id}/escalate",     G(P.MonitoringAlertsEscalate)),
        ("POST",  "/api/monitoring/alerts/{id}/resolve",      G(P.MonitoringAlertsReview)),
        ("POST",  "/api/monitoring/alerts/{id}/dismiss",      G(P.MonitoringAlertsDismiss)),
        // Camera AI (browser webcam + OpenAI vision): anyone who may see the camera may analyse it; the service checks scope and ownership.
        ("GET",   "/api/monitoring/sessions",                 G(P.MonitoringView, P.CamerasView)),
        ("POST",  "/api/monitoring/sessions",                 G(P.CamerasView, P.CamerasManage)),
        ("GET",   "/api/monitoring/sessions/{id}",            G(P.MonitoringView, P.CamerasView)),
        ("POST",  "/api/monitoring/sessions/{id}/frames",     G(P.CamerasView, P.CamerasManage)),
        ("POST",  "/api/monitoring/sessions/{id}/stop",       G(P.CamerasView, P.CamerasManage)),
        ("GET",   "/api/monitoring/simulator",                G(P.MonitoringSimulate)),
        ("POST",  "/api/monitoring/simulator/start",          G(P.MonitoringSimulate)),
        ("POST",  "/api/monitoring/simulator/{runId}/stop",   G(P.MonitoringSimulate)),
        ("POST",  "/api/monitoring/simulator/events",         G(P.MonitoringSimulate)),
        ("POST",  "/api/monitoring/simulator/video-signals",  G(P.MonitoringSimulate)),
        ("*",     "/hubs/monitoring/negotiate",               G(P.MonitoringView, P.DevicesView)),
        ("*",     "/hubs/monitoring",                         G(P.MonitoringView, P.DevicesView)),

        // Computer-vision service integration (service key only).
        ("GET",   "/api/integrations/cv/cameras",             Gate.Service("computer-vision")),
        ("GET",   "/api/integrations/cv/cameras/{id}",        Gate.Service("computer-vision")),
        ("GET",   "/api/integrations/cv/cameras/{id}/video",  Gate.Service("computer-vision")),

        // Approvals.
        ("GET",   "/api/approvals",              G(P.ApprovalsView)),
        ("POST",  "/api/approvals/{id}/approve", G(P.ApprovalsDecide)),
        ("POST",  "/api/approvals/{id}/reject",  G(P.ApprovalsDecide)),

        // Quality.
        ("GET",   "/api/qc/defects",            G(P.QcView)),
        ("POST",  "/api/qc/flag",               G(P.QcManage)),
        ("GET",   "/api/qc/inspections",        G(P.QcView)),
        ("POST",  "/api/qc/inspections",        G(P.QcManage)),
        ("GET",   "/api/qc/inspections/{id}",   G(P.QcView)),
        ("GET",   "/api/qc/inspections/{id}/image", G(P.QcView)),
        ("GET",   "/api/qc/inspections/{id}/alerts", G(P.QcView)),
        ("POST",  "/api/qc/inspections/{id}/review", G(P.QcManage)),
        ("POST",  "/api/qc/inspections/{id}/retry",  G(P.QcManage)),
        ("GET",   "/api/qc/summary",            G(P.QcView)),
        ("GET",   "/api/qc/vision/status",      G(P.QcView)),
        ("GET",   "/api/qc/categories",         G(P.QcView)),
        ("POST",  "/api/qc/categories",         G(P.SettingsManage)),
        ("PUT",   "/api/qc/categories/{code}",  G(P.SettingsManage)),
        ("GET",   "/api/vision/analyze",        G(P.QcView)),
        ("POST",  "/api/vision/analyze",        G(P.QcManage)),

        // Production.
        ("GET",   "/api/production/config",     G(P.ProductionView)),
        ("GET",   "/api/production/lines",      G(P.ProductionView)),
        ("POST",  "/api/production/lines",      G(P.LinesManage)),
        ("PUT",   "/api/production/lines/{id}", G(P.LinesManage)),
        ("GET",   "/api/production/lines/{id}/detail", G(P.ProductionView)),
        ("GET",   "/api/production/shifts",     G(P.ProductionView)),
        ("POST",  "/api/production/shifts",     G(P.ProductionSetup)),
        ("PUT",   "/api/production/shifts/{code}", G(P.ProductionSetup)),
        ("GET",   "/api/production/styles",     G(P.ProductionView, P.PlanningView)),
        ("GET",   "/api/production/styles/{id}", G(P.ProductionView, P.PlanningView)),
        ("POST",  "/api/production/styles",     G(P.ProductionSetup, P.PlanningStylesManage)),
        ("PUT",   "/api/production/styles/{id}", G(P.ProductionSetup, P.PlanningStylesManage)),
        ("GET",   "/api/production/orders",     G(P.ProductionView, P.PlanningView)),
        ("GET",   "/api/production/orders/{id}", G(P.ProductionView, P.PlanningView)),
        ("GET",   "/api/production/orders/{id}/transitions", G(P.ProductionView, P.PlanningView)),
        ("GET",   "/api/production/orders/{id}/risk", G(P.ProductionView, P.PlanningView)),
        ("POST",  "/api/production/orders",     G(P.ProductionManage, P.PlanningOrdersManage)),
        ("PUT",   "/api/production/orders/{id}", G(P.ProductionManage, P.PlanningOrdersManage)),
        ("POST",  "/api/production/orders/{id}/status", G(P.ProductionManage, P.PlanningOrdersManage)),
        ("GET",   "/api/production/plans",      G(P.ProductionView)),
        ("GET",   "/api/production/plans/{id}", G(P.ProductionView)),
        ("POST",  "/api/production/plans",      G(P.ProductionManage)),
        ("PUT",   "/api/production/plans/{id}", G(P.ProductionManage)),
        ("POST",  "/api/production/plans/{id}/submit",   G(P.ProductionManage)),
        ("POST",  "/api/production/plans/{id}/activate", G(P.ProductionManage)),
        ("POST",  "/api/production/plans/{id}/changes/{changeId}/resolve", G(P.ProductionManage)),
        ("POST",  "/api/production/plans/{id}/withdraw", G(P.ProductionManage)),
        ("POST",  "/api/production/plans/{id}/changes/{changeId}/withdraw", G(P.ProductionManage)),
        ("POST",  "/api/production/plans/{id}/complete", G(P.ProductionManage)),
        ("POST",  "/api/production/plans/{id}/cancel",   G(P.ProductionManage)),
        ("GET",   "/api/production/output",     G(P.ProductionView)),
        ("POST",  "/api/production/output",     G(P.ProductionManage)),
        ("POST",  "/api/production/output/{id}/correct", G(P.ProductionManage)),
        ("POST",  "/api/production/output/import", G(P.ProductionManage)),
        ("GET",   "/api/production/summary",    G(P.ProductionView)),
        ("GET",   "/api/production/observations", G(P.ProductionView)),
        ("POST",  "/api/production/observations", G(P.ProductionManage)),
        ("GET",   "/api/production/layouts/current", G(P.ProductionView)),
        ("PUT",   "/api/production/layouts/current", G(P.ProductionManage)),
        ("POST",  "/api/production/balance/analyze", G(P.ProductionManage)),
        ("GET",   "/api/production/balance/proposals", G(P.ProductionView)),
        ("GET",   "/api/production/balance/proposals/{id}", G(P.ProductionView)),
        ("POST",  "/api/production/balance/proposals/{id}/submit", G(P.ProductionManage)),
        ("POST",  "/api/production/balance/proposals/{id}/apply",  G(P.ProductionManage)),

        // Production planning & target management.
        ("GET",   "/api/planning/factories",     G(P.PlanningView)),
        ("GET",   "/api/planning/context",       G(P.PlanningView)),
        ("GET",   "/api/planning/lines/{lineId}/capacity-settings", G(P.PlanningView)),
        ("PUT",   "/api/planning/lines/{lineId}/capacity-settings", G(P.PlanningSetup)),
        ("GET",   "/api/planning/output-points", G(P.PlanningView)),
        ("POST",  "/api/planning/output-points", G(P.PlanningSetup)),
        ("DELETE", "/api/planning/output-points/{id}", G(P.PlanningSetup)),
        ("GET",   "/api/planning/allocations",   G(P.PlanningView)),
        ("GET",   "/api/planning/allocations/{id}", G(P.PlanningView)),
        ("GET",   "/api/planning/allocations/{id}/capacity", G(P.PlanningView)),
        ("POST",  "/api/planning/allocations",   G(P.PlanningAllocationsManage)),
        ("PUT",   "/api/planning/allocations/{id}", G(P.PlanningAllocationsManage)),
        ("POST",  "/api/planning/allocations/{id}/status", G(P.PlanningAllocationsManage)),
        ("GET",   "/api/planning/orders/{orderId}/allocations", G(P.PlanningView)),
        ("GET",   "/api/planning/orders/{orderId}/progress", G(P.PlanningView)),
        ("GET",   "/api/planning/targets",       G(P.PlanningView)),
        ("GET",   "/api/planning/targets/effective", G(P.PlanningView)),
        ("GET",   "/api/planning/targets/{id}",  G(P.PlanningView)),
        ("POST",  "/api/planning/targets",       G(P.PlanningTargetsManage)),
        ("POST",  "/api/planning/targets/{id}/revise", G(P.PlanningTargetsManage)),
        ("POST",  "/api/planning/targets/{id}/decision", G(P.PlanningPlansApprove)),
        ("POST",  "/api/planning/targets/{id}/end", G(P.PlanningTargetsManage)),
        ("GET",   "/api/planning/capacity",      G(P.PlanningView)),
        ("GET",   "/api/planning/capacity/overview", G(P.PlanningView)),
        ("GET",   "/api/planning/daily-plans",   G(P.PlanningView)),
        ("GET",   "/api/planning/daily-plans/for-date", G(P.PlanningView)),
        ("GET",   "/api/planning/daily-plans/{id}", G(P.PlanningView)),
        ("POST",  "/api/planning/daily-plans",   G(P.PlanningPlansManage)),
        ("PUT",   "/api/planning/daily-plans/{id}", G(P.PlanningPlansManage)),
        ("POST",  "/api/planning/daily-plans/{id}/items", G(P.PlanningPlansManage)),
        ("PUT",   "/api/planning/daily-plans/{id}/items/{itemId}", G(P.PlanningPlansManage)),
        ("DELETE", "/api/planning/daily-plans/{id}/items/{itemId}", G(P.PlanningPlansManage)),
        ("POST",  "/api/planning/daily-plans/{id}/submit", G(P.PlanningPlansManage)),
        ("POST",  "/api/planning/daily-plans/{id}/approve", G(P.PlanningPlansApprove)),
        ("POST",  "/api/planning/daily-plans/{id}/return", G(P.PlanningPlansApprove)),
        ("POST",  "/api/planning/daily-plans/{id}/publish", G(P.PlanningPlansPublish)),
        ("POST",  "/api/planning/daily-plans/{id}/revise", G(P.PlanningPlansManage)),
        ("POST",  "/api/planning/daily-plans/{id}/cancel", G(P.PlanningPlansManage)),
        ("GET",   "/api/planning/monitor",       G(P.PlanningView)),
        ("GET",   "/api/planning/exceptions",    G(P.PlanningView)),
        ("GET",   "/api/planning/exceptions/{id}", G(P.PlanningView)),
        ("POST",  "/api/planning/exceptions/evaluate", G(P.PlanningExceptionsReview)),
        ("POST",  "/api/planning/exceptions/{id}/acknowledge", G(P.PlanningExceptionsReview)),
        ("POST",  "/api/planning/exceptions/{id}/resolve", G(P.PlanningExceptionsReview)),
        ("GET",   "/api/planning/reports",       G(P.PlanningView)),
        ("GET",   "/api/planning/reports/{type}", G(P.PlanningView)),
        ("GET",   "/api/planning/reports/{type}/export", G(P.PlanningReportsExport)),

        // Merchandising.
        ("GET",   "/api/merchandising/config",  G(P.MerchandisingView)),
        ("GET",   "/api/merchandising/overview", G(P.MerchandisingView)),
        ("GET",   "/api/merchandising/orders",  G(P.MerchandisingView)),
        ("GET",   "/api/merchandising/orders/{id}", G(P.MerchandisingView)),
        ("POST",  "/api/merchandising/orders",  G(P.MerchandisingManage)),
        ("PUT",   "/api/merchandising/orders/{id}", G(P.MerchandisingManage)),
        ("POST",  "/api/merchandising/orders/{id}/milestones", G(P.MerchandisingManage)),
        ("PUT",   "/api/merchandising/milestones/{id}", G(P.MerchandisingManage)),
        ("POST",  "/api/merchandising/conflicts/{id}/resolve", G(P.MerchandisingManage)),
        ("GET",   "/api/merchandising/documents", G(P.MerchandisingView)),
        ("GET",   "/api/merchandising/documents/{id}", G(P.MerchandisingView)),
        ("POST",  "/api/merchandising/orders/{id}/documents", G(P.MerchandisingManage)),
        ("POST",  "/api/merchandising/documents/{id}/versions", G(P.MerchandisingManage)),
        ("GET",   "/api/merchandising/versions/{id}", G(P.MerchandisingView)),
        ("GET",   "/api/merchandising/versions/{id}/file", G(P.MerchandisingView)),
        ("POST",  "/api/merchandising/versions/{id}/retry", G(P.MerchandisingManage)),
        ("POST",  "/api/merchandising/versions/{id}/confirm", G(P.MerchandisingManage)),

        // Factory documents, store inventory, notifications.
        ("GET",   "/api/documents/catalog",          G(P.DocumentsView, P.DocumentsMonitor)),
        ("PUT",   "/api/documents/types/{code}/settings", G(P.DocumentsControl)),
        ("GET",   "/api/documents",                  G(P.DocumentsView)),
        ("POST",  "/api/documents",                  G(P.DocumentsCreate)),
        ("GET",   "/api/documents/monitor",          G(P.DocumentsMonitor)),
        ("GET",   "/api/documents/ai-usage",         G(P.DocumentsControl)),
        ("GET",   "/api/documents/schedule-runs",    G(P.DocumentsControl, P.DocumentsMonitor)),
        ("GET",   "/api/documents/lookup",           G(P.DocumentsView)),
        ("POST",  "/api/documents/classify",         G(P.DocumentsCreate)),
        ("GET",   "/api/documents/{id}",             G(P.DocumentsView)),
        ("PUT",   "/api/documents/{id}",             G(P.DocumentsCreate)),
        ("POST",  "/api/documents/{id}/regenerate",  G(P.DocumentsCreate)),
        ("POST",  "/api/documents/{id}/submit",      G(P.DocumentsCreate)),
        ("POST",  "/api/documents/{id}/start-review", G(P.DocumentsReview)),
        ("POST",  "/api/documents/{id}/verify",      G(P.DocumentsReview)),
        ("POST",  "/api/documents/{id}/approve",     G(P.DocumentsApprove, P.DocumentsApproveHigh)),
        ("POST",  "/api/documents/{id}/reject",      G(P.DocumentsReview, P.DocumentsApprove, P.DocumentsApproveHigh)),
        ("POST",  "/api/documents/{id}/revise",      G(P.DocumentsCreate)),
        ("POST",  "/api/documents/{id}/archive",     G(P.DocumentsControl)),
        ("GET",   "/api/documents/{id}/versions/{number}", G(P.DocumentsView)),
        ("GET",   "/api/documents/{id}/export",      G(P.DocumentsView)),
        ("POST",  "/api/documents/{id}/files",       G(P.DocumentsCreate)),
        ("GET",   "/api/documents/{id}/files/{fileId}", G(P.DocumentsView)),
        ("POST",  "/api/documents/{id}/files/{fileId}/extract", G(P.DocumentsCreate)),
        ("POST",  "/api/documents/{id}/summary",     G(P.DocumentsCreate, P.DocumentsReview, P.DocumentsApprove, P.DocumentsApproveHigh)),
        ("POST",  "/api/documents/{id}/draft-text",  G(P.DocumentsCreate)),
        ("GET",   "/api/inventory/items",            G(P.InventoryView)),
        ("POST",  "/api/inventory/items",            G(P.InventoryManage)),
        ("PUT",   "/api/inventory/items/{id}",       G(P.InventoryManage)),
        ("GET",   "/api/inventory/movements",        G(P.InventoryView)),
        ("GET",   "/api/inventory/rolls",            G(P.InventoryView)),
        ("GET",   "/api/notifications",              G(P.NotificationsView)),
        ("GET",   "/api/inbox/mailboxes",            G(P.InboxManage)),
        ("POST",  "/api/inbox/mailboxes",            G(P.InboxManage)),
        ("PUT",   "/api/inbox/mailboxes/{id}",       G(P.InboxManage)),
        ("POST",  "/api/inbox/mailboxes/{id}/test",  G(P.InboxManage)),
        ("POST",  "/api/inbox/mailboxes/{id}/sync",  G(P.InboxManage)),
        ("GET",   "/api/inbox/messages",             G(P.InboxView)),
        ("GET",   "/api/inbox/messages/{id}",        G(P.InboxView)),
        ("GET",   "/api/inbox/attachments/{id}",     G(P.InboxView)),
        ("POST",  "/api/inbox/messages/{id}/documents", G(P.InboxView)),
        ("POST",  "/api/inbox/messages/{id}/dismiss", G(P.InboxView)),
        ("POST",  "/api/inbox/messages/{id}/reopen", G(P.InboxView)),
        ("POST",  "/api/inbox/messages/{id}/reply-draft", G(P.InboxView)),
        // Medical & worker healthcare (clinical permissions are health-private; see MEDICAL.md).
        ("GET",  "/api/medical/workers",                                   G(P.MedicalRecordsView, P.MedicalAppointmentsManage, P.MedicalEmergencyReport, P.MedicalComplaintsManage, P.MedicalOccupationalManage, P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalReferralsManage)),
        ("GET",  "/api/medical/org",                                       G(P.MedicalView, P.MedicalEmergencyReport)),
        ("GET",  "/api/medical/staff",                                     G(P.MedicalRecordsView, P.MedicalAppointmentsManage, P.MedicalComplaintsManage, P.MedicalReferralsManage)),
        ("GET",  "/api/medical/profiles",                                  G(P.MedicalRecordsView)),
        ("GET",  "/api/medical/profiles/{workerId}",                       G(P.MedicalRecordsView)),
        ("PUT",  "/api/medical/profiles/{workerId}",                       G(P.MedicalRecordsManage)),
        ("POST", "/api/medical/profiles/{workerId}/consents",              G(P.MedicalRecordsManage)),
        ("POST", "/api/medical/consents/{id}/withdraw",                    G(P.MedicalRecordsManage)),
        ("GET",  "/api/medical/visits",                                    G(P.MedicalRecordsView)),
        ("GET",  "/api/medical/visits/{id}",                               G(P.MedicalRecordsView)),
        ("POST", "/api/medical/visits",                                    G(P.MedicalRecordsManage)),
        ("POST", "/api/medical/visits/{id}/assessments",                   G(P.MedicalRecordsManage)),
        ("PUT",  "/api/medical/visits/{id}/consultation",                  G(P.MedicalClinicalDecide)),
        ("POST", "/api/medical/visits/{id}/complete",                      G(P.MedicalClinicalDecide)),
        ("POST", "/api/medical/visits/{id}/cancel",                        G(P.MedicalRecordsManage)),
        ("GET",  "/api/medical/prescriptions",                             G(P.MedicalRecordsView, P.MedicalPharmacyDispense)),
        ("GET",  "/api/medical/prescriptions/{id}",                        G(P.MedicalRecordsView, P.MedicalPharmacyDispense)),
        ("POST", "/api/medical/prescriptions",                             G(P.MedicalRecordsManage, P.MedicalPrescribe)),
        ("PUT",  "/api/medical/prescriptions/{id}",                        G(P.MedicalRecordsManage, P.MedicalPrescribe)),
        ("POST", "/api/medical/prescriptions/{id}/finalize",               G(P.MedicalPrescribe)),
        ("POST", "/api/medical/prescriptions/{id}/cancel",                 G(P.MedicalPrescribe)),
        ("GET",  "/api/medical/appointments",                              G(P.MedicalAppointmentsManage, P.MedicalRecordsView)),
        ("POST", "/api/medical/appointments",                              G(P.MedicalAppointmentsManage)),
        ("POST", "/api/medical/appointments/{id}/schedule",                G(P.MedicalAppointmentsManage)),
        ("POST", "/api/medical/appointments/{id}/cancel",                  G(P.MedicalAppointmentsManage)),
        ("POST", "/api/medical/appointments/{id}/no-show",                 G(P.MedicalAppointmentsManage)),
        ("POST", "/api/medical/appointments/{id}/check-in",                G(P.MedicalAppointmentsManage)),
        ("GET",  "/api/medical/follow-ups",                                G(P.MedicalRecordsView, P.MedicalAppointmentsManage)),
        ("POST", "/api/medical/follow-ups",                                G(P.MedicalRecordsManage)),
        ("POST", "/api/medical/follow-ups/{id}/status",                    G(P.MedicalRecordsManage)),
        ("GET",  "/api/medical/me",                                        G(P.SelfView)),
        ("POST", "/api/medical/me/appointments",                           G(P.SelfView)),
        ("POST", "/api/medical/me/appointments/{id}/cancel",               G(P.SelfView)),
        ("GET",  "/api/medical/emergencies",                               G(P.MedicalEmergencyReport, P.MedicalEmergencyRespond)),
        ("GET",  "/api/medical/emergencies/{id}",                          G(P.MedicalEmergencyReport, P.MedicalEmergencyRespond)),
        ("POST", "/api/medical/emergencies",                               G(P.MedicalEmergencyReport)),
        ("POST", "/api/medical/emergencies/{id}/acknowledge",              G(P.MedicalEmergencyRespond)),
        ("POST", "/api/medical/emergencies/{id}/update",                   G(P.MedicalEmergencyRespond)),
        ("POST", "/api/medical/emergencies/{id}/notes",                    G(P.MedicalEmergencyRespond)),
        ("POST", "/api/medical/emergencies/{id}/visit",                    G(P.MedicalEmergencyRespond)),
        ("POST", "/api/medical/emergencies/{id}/refer",                    G(P.MedicalEmergencyRespond)),
        ("POST", "/api/medical/emergencies/{id}/close",                    G(P.MedicalEmergencyRespond)),
        ("POST", "/api/medical/emergencies/{id}/cancel",                   G(P.MedicalEmergencyRespond)),
        ("GET",  "/api/medical/emergency-fallback",                        G(P.MedicalEmergencyReport, P.MedicalEmergencyRespond, P.MedicalView, P.SelfView)),
        ("POST", "/api/medical/me/emergency",                              G(P.SelfView)),
        ("GET",  "/api/medical/hospitals",                                 G(P.MedicalReferralsManage, P.MedicalClinicalDecide, P.MedicalEmergencyRespond, P.MedicalSettingsManage)),
        ("POST", "/api/medical/hospitals",                                 G(P.MedicalReferralsManage, P.MedicalSettingsManage)),
        ("PUT",  "/api/medical/hospitals/{id}",                            G(P.MedicalReferralsManage, P.MedicalSettingsManage)),
        ("GET",  "/api/medical/referrals",                                 G(P.MedicalReferralsManage, P.MedicalRecordsView)),
        ("GET",  "/api/medical/referrals/{id}",                            G(P.MedicalReferralsManage, P.MedicalRecordsView)),
        ("POST", "/api/medical/referrals",                                 G(P.MedicalClinicalDecide)),
        ("POST", "/api/medical/referrals/{id}/update",                     G(P.MedicalReferralsManage, P.MedicalClinicalDecide)),
        ("POST", "/api/medical/referrals/{id}/cancel",                     G(P.MedicalReferralsManage, P.MedicalClinicalDecide)),
        ("GET",  "/api/medical/pharmacy/medicines",                        G(P.MedicalPharmacyView, P.MedicalPrescribe)),
        ("POST", "/api/medical/pharmacy/medicines",                        G(P.MedicalPharmacyManage)),
        ("PUT",  "/api/medical/pharmacy/medicines/{id}",                   G(P.MedicalPharmacyManage)),
        ("GET",  "/api/medical/pharmacy/batches",                          G(P.MedicalPharmacyView)),
        ("POST", "/api/medical/pharmacy/receipts",                         G(P.MedicalPharmacyManage)),
        ("POST", "/api/medical/pharmacy/adjustments",                      G(P.MedicalPharmacyManage)),
        ("GET",  "/api/medical/pharmacy/transactions",                     G(P.MedicalPharmacyView)),
        ("GET",  "/api/medical/pharmacy/alerts",                           G(P.MedicalPharmacyView)),
        ("GET",  "/api/medical/pharmacy/queue",                            G(P.MedicalPharmacyDispense)),
        ("POST", "/api/medical/pharmacy/dispense/{prescriptionId}",        G(P.MedicalPharmacyDispense)),
        ("GET",  "/api/medical/pharmacy/dispensations",                    G(P.MedicalPharmacyDispense)),
        ("GET",  "/api/medical/checkups/campaigns",                        G(P.MedicalCheckupsManage, P.MedicalRecordsView)),
        ("GET",  "/api/medical/checkups/campaigns/{id}",                   G(P.MedicalCheckupsManage, P.MedicalRecordsView)),
        ("POST", "/api/medical/checkups/campaigns",                        G(P.MedicalCheckupsManage)),
        ("PUT",  "/api/medical/checkups/campaigns/{id}",                   G(P.MedicalCheckupsManage)),
        ("POST", "/api/medical/checkups/campaigns/{id}/status",            G(P.MedicalCheckupsManage)),
        ("POST", "/api/medical/checkups/campaigns/{id}/workers",           G(P.MedicalCheckupsManage)),
        ("POST", "/api/medical/checkups/records/{id}/measure",             G(P.MedicalCheckupsManage)),
        ("POST", "/api/medical/checkups/records/{id}/absent",              G(P.MedicalCheckupsManage)),
        ("POST", "/api/medical/checkups/records/{id}/review",              G(P.MedicalClinicalDecide)),
        ("GET",  "/api/medical/documents/types",                           G(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)),
        ("GET",  "/api/medical/documents",                                 G(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)),
        ("GET",  "/api/medical/documents/{id}",                            G(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)),
        ("POST", "/api/medical/documents/generate",                        G(P.MedicalRecordsManage, P.MedicalClinicalDecide, P.MedicalPrescribe, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)),
        ("POST", "/api/medical/documents/upload",                          G(P.MedicalRecordsManage, P.MedicalReferralsManage)),
        ("POST", "/api/medical/documents/{id}/regenerate",                 G(P.MedicalRecordsManage, P.MedicalClinicalDecide, P.MedicalPrescribe, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)),
        ("POST", "/api/medical/documents/{id}/submit",                     G(P.MedicalRecordsManage, P.MedicalClinicalDecide, P.MedicalPrescribe, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)),
        ("POST", "/api/medical/documents/{id}/approve",                    G(P.MedicalDocumentsApprove)),
        ("POST", "/api/medical/documents/{id}/reject",                     G(P.MedicalDocumentsApprove)),
        ("GET",  "/api/medical/documents/{id}/file",                       G(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)),
        ("GET",  "/api/medical/awareness/content",                         G(P.MedicalAwarenessManage)),
        ("POST", "/api/medical/awareness/content",                         G(P.MedicalAwarenessManage)),
        ("PUT",  "/api/medical/awareness/content/{id}",                    G(P.MedicalAwarenessManage)),
        ("GET",  "/api/medical/awareness/sessions",                        G(P.MedicalAwarenessManage)),
        ("GET",  "/api/medical/awareness/sessions/{id}",                   G(P.MedicalAwarenessManage)),
        ("POST", "/api/medical/awareness/sessions",                        G(P.MedicalAwarenessManage)),
        ("PUT",  "/api/medical/awareness/sessions/{id}",                   G(P.MedicalAwarenessManage)),
        ("POST", "/api/medical/awareness/sessions/{id}/attendance",        G(P.MedicalAwarenessManage)),
        ("POST", "/api/medical/awareness/participation/{id}/feedback",     G(P.MedicalAwarenessManage)),
        ("POST", "/api/medical/me/awareness/{id}/feedback",                G(P.SelfView)),
        ("GET",  "/api/medical/complaints",                                G(P.MedicalComplaintsManage)),
        ("GET",  "/api/medical/complaints/{id}",                           G(P.MedicalComplaintsManage)),
        ("POST", "/api/medical/complaints",                                G(P.MedicalComplaintsManage)),
        ("POST", "/api/medical/complaints/{id}/actions",                   G(P.MedicalComplaintsManage)),
        ("POST", "/api/medical/me/complaints",                             G(P.SelfView)),
        ("POST", "/api/medical/me/complaints/{id}/feedback",               G(P.SelfView)),
        ("GET",  "/api/medical/occupational",                              G(P.MedicalOccupationalManage)),
        ("GET",  "/api/medical/occupational/trends",                       G(P.MedicalOccupationalManage, P.MedicalReportsAggregate)),
        ("GET",  "/api/medical/occupational/{id}",                         G(P.MedicalOccupationalManage)),
        ("POST", "/api/medical/occupational",                              G(P.MedicalOccupationalManage)),
        ("PUT",  "/api/medical/occupational/{id}",                         G(P.MedicalOccupationalManage)),
        ("POST", "/api/medical/occupational/{id}/actions",                 G(P.MedicalOccupationalManage)),
        ("POST", "/api/medical/occupational/actions/{id}/done",            G(P.MedicalOccupationalManage)),
        ("GET",  "/api/medical/dashboard",                                 G(P.MedicalView)),
        ("GET",  "/api/medical/reports",                                   G(P.MedicalReportsAggregate)),
        ("GET",  "/api/medical/audit",                                     G(P.MedicalAuditView)),
        ("GET",  "/api/medical/settings",                                  G(P.MedicalView)),
        ("PUT",  "/api/medical/settings",                                  G(P.MedicalSettingsManage)),
        ("GET",  "/api/medical/ai/status",                                 G(P.MedicalView)),
        ("POST", "/api/medical/ai/visit-summary",                          G(P.MedicalClinicalDecide)),
        ("POST", "/api/medical/ai/awareness-draft",                        G(P.MedicalAwarenessManage)),
        ("*",     "/hubs/medical/negotiate",                                G(P.MedicalEmergencyRespond)),
        ("*",     "/hubs/medical",                                          G(P.MedicalEmergencyRespond)),
        ("POST",  "/api/notifications/read",         G(P.NotificationsView)),
    };

    public static IEnumerable<object[]> Where(Func<Gate, bool> filter) =>
        Rows.Where(r => filter(r.Gate)).Select(r => new object[] { r.Method, r.Route });

    /// <summary>Concrete request target for a route template.</summary>
    public static string Url(string route) => route
        .Replace("{agentId}", "line-throughput-agent")
        .Replace("{changeId}", "change-1")
        .Replace("{lineId}", "line-1")
        .Replace("{factoryId}", "5b1f0c9e-0000-4000-8000-000000000001")
        .Replace("{departmentId}", "5b1f0c9e-0000-4000-8000-000000000002")
        .Replace("{floorId}", "5b1f0c9e-0000-4000-8000-000000000003")
        .Replace("{cardId}", "5b1f0c9e-0000-4000-8000-000000000004")
        .Replace("{workerId}", "5b1f0c9e-0000-4000-8000-000000000005")
        .Replace("{conversationId}", "5b1f0c9e-0000-4000-8000-000000000006")
        .Replace("{id}", "alert-1")
        .Replace("{code}", "stain");

    public static HttpRequestMessage Request(string method, string route, string? body = "{}")
    {
        var verb = method == "*" ? "GET" : method;
        var request = new HttpRequestMessage(new HttpMethod(verb), Url(route));
        if (verb is "POST" or "PATCH" or "PUT" && body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    public static Gate GateOf(string method, string route) => Rows.Single(r => r.Method == method && r.Route == route).Gate;
}

[Collection(ApiCollection.Name)]
public sealed class EndpointAccessMatrixTests
{
    private readonly ApiFactory _factory;
    public EndpointAccessMatrixTests(ApiFactory factory) { _factory = factory; factory.Activate(); }

    [Fact]
    public void Every_mapped_endpoint_has_a_declared_access_level()
    {
        var mapped = MappedEndpoints();
        var declared = EndpointMatrix.Rows.Select(r => Key(r.Method, r.Route)).ToHashSet();

        var undeclared = mapped.Keys.Where(k => !declared.Contains(k)).OrderBy(k => k).ToList();
        var stale      = declared.Where(k => !mapped.ContainsKey(k)).OrderBy(k => k).ToList();

        Assert.True(undeclared.Count == 0, "Endpoints with no declared access level: " + string.Join(", ", undeclared));
        Assert.True(stale.Count == 0, "Declared endpoints that are not mapped: " + string.Join(", ", stale));
    }

    [Fact]
    public void Endpoint_metadata_matches_the_declared_access_level()
    {
        var mapped = MappedEndpoints();
        var mismatches = new List<string>();
        foreach (var row in EndpointMatrix.Rows)
        {
            if (!mapped.TryGetValue(Key(row.Method, row.Route), out var endpoints)) continue;
            foreach (var endpoint in endpoints)
            {
                var actual = EffectiveGate(endpoint);
                if (!actual.Same(row.Gate))
                    mismatches.Add($"{row.Method} {row.Route}: declared {row.Gate}, metadata gives {actual}");
            }
        }
        Assert.True(mismatches.Count == 0, string.Join("; ", mismatches));
    }

    [Fact]
    public void Every_permission_named_by_an_endpoint_exists_and_no_endpoint_uses_a_reserved_one()
    {
        foreach (var (method, route, gate) in EndpointMatrix.Rows.Where(r => r.Gate.IsPermission))
            foreach (var p in gate.AnyOf)
            {
                var def = AccessCatalog.Permission(p);
                Assert.True(def is not null, $"{method} {route}: unknown permission {p}");
                Assert.False(def!.Reserved, $"{method} {route} uses {p}, which the catalog marks reserved");
            }
    }

    public static IEnumerable<object[]> ProtectedEndpoints => EndpointMatrix.Where(g => g.Kind != "anonymous");
    public static IEnumerable<object[]> PermissionEndpoints => EndpointMatrix.Where(g => g.IsPermission);

    [Theory]
    [MemberData(nameof(ProtectedEndpoints))]
    public async Task Anonymous_requests_to_protected_endpoints_get_401(string method, string route)
    {
        using var client = _factory.CreateClient();
        using var response = await client.SendAsync(EndpointMatrix.Request(method, route));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(PermissionEndpoints))]
    public async Task A_signed_in_user_without_permissions_gets_403_on_every_permission_endpoint(string method, string route)
    {
        using var client = _factory.ClientWithToken(_factory.TokenWith(Array.Empty<string>(), Array.Empty<string>()));
        using var response = await client.SendAsync(EndpointMatrix.Request(method, route));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        if (!route.StartsWith("/hubs", StringComparison.Ordinal))
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(AccessProblem.PermissionDenied, doc.RootElement.GetProperty("code").GetString());
            var required = doc.RootElement.GetProperty("requiredPermissions").EnumerateArray().Select(e => e.GetString()).ToHashSet();
            Assert.True(EndpointMatrix.GateOf(method, route).AnyOf.All(required.Contains));
        }
    }

    [Theory]
    [MemberData(nameof(PermissionEndpoints))]
    public async Task A_token_with_another_modules_permissions_is_still_refused(string method, string route)
    {
        // Every permission except the ones this endpoint accepts.
        var gate = EndpointMatrix.GateOf(method, route);
        var others = AccessCatalog.AllPermissions.Select(p => p.Code).Where(p => !gate.AnyOf.Contains(p));
        using var client = _factory.ClientWithToken(_factory.TokenWith(new[] { SystemRoles.FactoryAdmin }, others));
        using var response = await client.SendAsync(EndpointMatrix.Request(method, route));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_pending_temporary_password_blocks_every_permission_endpoint_but_not_the_account()
    {
        var all = AccessCatalog.AllPermissions.Select(p => p.Code);
        using var client = _factory.ClientWithToken(_factory.TokenWith(new[] { SystemRoles.SuperAdmin }, all, mustChangePassword: true));
        foreach (var path in new[] { "/api/users", "/api/qc/vision/status", "/api/sensors/snapshot", "/api/roles" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(AccessProblem.PasswordChangeRequired, doc.RootElement.GetProperty("code").GetString());
        }
        // The account endpoints stay reachable (they need the database, which this host doesn't have).
        using var profile = await client.GetAsync("/api/account/profile");
        Assert.NotEqual(HttpStatusCode.Unauthorized, profile.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, profile.StatusCode);
    }

    [Fact]
    public async Task Readers_reach_database_free_endpoints()
    {
        using var client = _factory.ClientAs(Roles.Viewer);
        foreach (var path in new[] { "/api/qc/vision/status", "/api/sensors/snapshot", "/api/sensors/ingest", "/api/merchandising/config", "/api/permissions" })
        {
            using var response = await client.GetAsync(path);
            var expected = path == "/api/permissions" ? HttpStatusCode.Forbidden : HttpStatusCode.OK;
            Assert.True(response.StatusCode == expected, $"Viewer GET {path} → {(int)response.StatusCode}");
        }
    }

    public static IEnumerable<object[]> ServiceEndpoints => EndpointMatrix.Where(g => g.IsService);

    [Theory]
    [MemberData(nameof(ServiceEndpoints))]
    public async Task No_person_reaches_a_service_endpoint_whatever_their_permissions(string method, string route)
    {
        var all = AccessCatalog.AllPermissions.Select(p => p.Code);
        using var client = _factory.ClientWithToken(_factory.TokenWith(new[] { SystemRoles.SuperAdmin }, all));
        using var response = await client.SendAsync(EndpointMatrix.Request(method, route));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ServiceEndpoints))]
    public async Task A_wrong_service_key_is_refused(string method, string route)
    {
        using var client = _factory.CreateClient();
        using var request = EndpointMatrix.Request(method, route);
        request.Headers.Add(ServiceKeyDefaults.Header, "not-the-service-key-not-the-service-key");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Super_admin_passes_authorization_on_a_platform_endpoint()
    {
        // Settings live in the database, which this host doesn't have: the
        // request gets past authentication and the permission check, reaches
        // the settings store, and fails closed with 503.
        using var client = _factory.ClientAs(SystemRoles.SuperAdmin);
        using var response = await client.SendAsync(
            EndpointMatrix.Request("POST", "/api/settings/llm", """{"clearAll":true}"""));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"error\":\"settings_unavailable\"", body);
    }

    [Fact]
    public async Task Public_endpoints_do_not_demand_authentication()
    {
        using var client = _factory.CreateClient();

        using (var health = await client.GetAsync("/health"))
            Assert.True(health.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable,
                $"/health → {(int)health.StatusCode}");

        using (var login = await client.SendAsync(EndpointMatrix.Request("POST", "/api/auth/login", "{}")))
            Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);

        using (var logout = await client.SendAsync(EndpointMatrix.Request("POST", "/api/auth/logout", null)))
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using (var refresh = await client.SendAsync(EndpointMatrix.Request("POST", "/api/auth/refresh", null)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
            Assert.Contains("Missing refresh token", await refresh.Content.ReadAsStringAsync());
        }
    }

    public static IEnumerable<object[]> AllRoles => AccessCatalog.AllRoles.Select(r => new object[] { r.Id });

    /// <summary>
    /// Every predefined role against every endpoint, through the API's real
    /// authorization policies (in-process: no HTTP, no database). A role may
    /// pass exactly the endpoints that accept one of its catalog permissions.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllRoles))]
    public async Task Each_role_passes_exactly_the_endpoints_its_permissions_allow(string roleId)
    {
        var role = AccessCatalog.Role(roleId)!;
        var principal = Principal(new[] { roleId }, role.Permissions);
        var authz = _factory.Services.GetRequiredService<IAuthorizationService>();
        var mapped = MappedEndpoints();
        var wrong = new List<string>();
        foreach (var (method, route, gate) in EndpointMatrix.Rows)
        {
            if (gate.Kind == "anonymous") continue;
            foreach (var endpoint in mapped[Key(method, route)])
            {
                var allowed = true;
                foreach (var policy in Policies(endpoint))
                    allowed &= (await authz.AuthorizeAsync(principal, null, policy)).Succeeded;
                // Service endpoints are for the service principal only: no role passes them.
                var expected = !gate.IsService && (!gate.IsPermission || gate.AnyOf.Any(role.Permissions.Contains));
                if (allowed != expected) wrong.Add($"{method} {route}: {(allowed ? "allowed" : "denied")}, expected {(expected ? "allowed" : "denied")}");
            }
        }
        Assert.True(wrong.Count == 0, $"{roleId}: " + string.Join("; ", wrong));
    }

    [Fact]
    public async Task Role_claims_alone_grant_nothing()
    {
        // A token that names Super Admin but carries no permission claims is
        // refused: authorization reads permissions, never role names.
        var authz = _factory.Services.GetRequiredService<IAuthorizationService>();
        var principal = Principal(new[] { SystemRoles.SuperAdmin }, Array.Empty<string>());
        var policy = await _factory.Services.GetRequiredService<IAuthorizationPolicyProvider>()
            .GetPolicyAsync(new RequirePermissionAttribute(P.UsersView).Policy!);
        Assert.False((await authz.AuthorizeAsync(principal, null, policy!)).Succeeded);
    }

    // ─── helpers ───────────────────────────────────────────────────────────

    private static ClaimsPrincipal Principal(IEnumerable<string> roles, IEnumerable<string> permissions)
    {
        var claims = new List<Claim> { new("sub", Guid.NewGuid().ToString()), new(AccessClaims.SecurityStamp, "s") };
        claims.AddRange(roles.Select(r => new Claim(AccessClaims.Role, r)));
        claims.AddRange(permissions.Select(p => new Claim(AccessClaims.Permission, p)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "email", AccessClaims.Role));
    }

    /// <summary>The policies an endpoint must satisfy (its own, or the fallback "authenticated" policy).</summary>
    private IEnumerable<AuthorizationPolicy> Policies(Endpoint endpoint)
    {
        var provider = _factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var data = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        var named = data.Select(d => d.Policy).Where(p => p is not null).ToList();
        if (named.Count == 0)
        {
            yield return provider.GetFallbackPolicyAsync().GetAwaiter().GetResult()
                         ?? provider.GetDefaultPolicyAsync().GetAwaiter().GetResult();
            yield break;
        }
        foreach (var name in named) yield return provider.GetPolicyAsync(name!).GetAwaiter().GetResult()!;
    }

    private Dictionary<string, List<RouteEndpoint>> MappedEndpoints()
    {
        var sources = _factory.Services.GetRequiredService<IEnumerable<EndpointDataSource>>();
        var result = new Dictionary<string, List<RouteEndpoint>>(StringComparer.OrdinalIgnoreCase);
        foreach (var endpoint in sources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>())
        {
            var route = "/" + (endpoint.RoutePattern.RawText ?? string.Empty).TrimStart('/');
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
            foreach (var method in methods is { Count: > 0 } ? methods : new[] { "*" })
            {
                var key = Key(method, route);
                if (!result.TryGetValue(key, out var list)) result[key] = list = new List<RouteEndpoint>();
                list.Add(endpoint);
            }
        }
        return result;
    }

    private static string Key(string method, string route) => $"{method.ToUpperInvariant()} {route.TrimEnd('/') switch { "" => "/", var r => r }}";

    /// <summary>Guard implied by the endpoint's authorization metadata plus the fallback policy.</summary>
    private static Gate EffectiveGate(Endpoint endpoint)
    {
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) return Gate.Anonymous;
        var services = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(a => RequireServiceAttribute.Parse(a.Policy)).Where(s => s is not null).ToList();
        if (services.Count > 0) return Gate.Service(services[0]!);
        var perms = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(a => RequirePermissionAttribute.Parse(a.Policy)).Where(p => p is not null).ToList();
        if (perms.Count == 0) return Gate.Authenticated;
        Assert.True(perms.Count == 1, "An endpoint should carry one permission requirement");
        return Gate.Perm(perms[0]!);
    }
}
