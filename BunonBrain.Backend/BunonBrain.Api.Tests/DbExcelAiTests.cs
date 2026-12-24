using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E1 on PostgreSQL: sessions are private to their owner and
/// company (guessing an id reveals nothing), administrators audit every
/// session of their own company only, settings are versioned, audited and can
/// switch the feature off for a role, and the migration goes up and down.
/// Synthetic data only.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbExcelAiTests
{
    private readonly PostgresStack _stack;
    public DbExcelAiTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode expected)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"expected {(int)expected}, got {(int)r.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task Problem(HttpResponseMessage r, HttpStatusCode expected, string code)
    {
        var body = await Json(r, expected);
        Assert.Equal(code, body.GetProperty("code").GetString());
    }

    private Task<List<string>> Audit(Guid factory) => Rag.WithDb(Api, db => db.AuditLog.AsNoTracking()
        .Where(a => a.FactoryId == factory && a.Action.StartsWith("excel_ai.")).OrderBy(a => a.Id).Select(a => a.Action + "|" + a.ActorEmail).ToListAsync());

    [DockerFact]
    public async Task Sessions_are_private_to_their_owner_and_company_and_ids_reveal_nothing()
    {
        var (f1, _) = await TestAccess.NewFactory(Api, "X");
        var (f2, _) = await TestAccess.NewFactory(Api, "X");
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f1);
        using var otherPlanner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f1);
        using var foreignPlanner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f2);
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, f1);
        using var foreignAdmin = await TestAccess.ClientIn(Api, R.FactoryAdmin, f2);

        var created = await Json(await planner.PostAsJsonAsync("/api/excel-ai/sessions", new { title = "  Dec allocation check  " }), HttpStatusCode.Created);
        var session = created.GetProperty("session");
        var id = session.GetProperty("id").GetString()!;
        Assert.Equal("Dec allocation check", session.GetProperty("title").GetString());
        Assert.True(session.GetProperty("isMine").GetBoolean());
        Assert.Equal(0, created.GetProperty("messages").GetArrayLength());
        Assert.Equal(f1.ToString(), session.GetProperty("factoryId").GetString());

        // The owner opens and lists it.
        await Json(await planner.GetAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.OK);
        var mine = await Json(await planner.GetAsync("/api/excel-ai/sessions"), HttpStatusCode.OK);
        Assert.Equal(1, mine.GetProperty("total").GetInt32());

        // A colleague of the same company and anyone of another company get "not found", by id or by listing.
        await Problem(await otherPlanner.GetAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.NotFound, "session_not_found");
        Assert.Equal(0, (await Json(await otherPlanner.GetAsync("/api/excel-ai/sessions"), HttpStatusCode.OK)).GetProperty("total").GetInt32());
        await Problem(await foreignPlanner.GetAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.NotFound, "session_not_found");
        await Problem(await foreignPlanner.DeleteAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.NotFound, "session_not_found");
        await Problem(await foreignPlanner.PutAsJsonAsync($"/api/excel-ai/sessions/{id}", new { title = "mine now" }), HttpStatusCode.NotFound, "session_not_found");
        await Problem(await foreignAdmin.GetAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.NotFound, "session_not_found");
        // Asking for another company's sessions directly: not found, never forbidden-with-details.
        await Problem(await foreignPlanner.GetAsync($"/api/excel-ai/sessions?factoryId={f1}"), HttpStatusCode.NotFound, "factory_not_found");
        // Made-up and malformed ids.
        await Problem(await planner.GetAsync($"/api/excel-ai/sessions/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "session_not_found");
        await Problem(await planner.GetAsync("/api/excel-ai/sessions/not-a-guid"), HttpStatusCode.NotFound, "session_not_found");

        // The company's administrator audits it (all sessions), but only its owner changes it.
        await Json(await admin.GetAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.OK);
        var all = await Json(await admin.GetAsync("/api/excel-ai/sessions?all=true"), HttpStatusCode.OK);
        Assert.Contains(all.GetProperty("items").EnumerateArray(), s => s.GetProperty("id").GetString() == id && !s.GetProperty("isMine").GetBoolean());
        await Problem(await admin.DeleteAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.Forbidden, "not_session_owner");
        await Problem(await planner.GetAsync("/api/excel-ai/sessions?all=true"), HttpStatusCode.Forbidden, "all_sessions_not_allowed");

        // Rename and delete (soft) by the owner; afterwards it is gone for everyone.
        await Problem(await planner.PutAsJsonAsync($"/api/excel-ai/sessions/{id}", new { title = " " }), HttpStatusCode.BadRequest, "title_required");
        await Problem(await planner.PutAsJsonAsync($"/api/excel-ai/sessions/{id}", new { title = new string('x', 121) }), HttpStatusCode.BadRequest, "title_too_long");
        var renamed = await Json(await planner.PutAsJsonAsync($"/api/excel-ai/sessions/{id}", new { title = "Dec allocation v2" }), HttpStatusCode.OK);
        Assert.Equal("Dec allocation v2", renamed.GetProperty("title").GetString());
        Assert.Equal("DELETED", (await Json(await planner.DeleteAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.OK)).GetProperty("status").GetString());
        await Problem(await planner.GetAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.NotFound, "session_not_found");
        await Problem(await admin.GetAsync($"/api/excel-ai/sessions/{id}"), HttpStatusCode.NotFound, "session_not_found");
        var row = await Rag.WithDb(Api, db => db.ExcelAiSessions.AsNoTracking().SingleAsync(s => s.Id == Guid.Parse(id)));
        Assert.Equal("DELETED", row.Status);
        Assert.NotNull(row.DeletedAt);

        var audit = await Audit(f1);
        Assert.Equal(new[] { "excel_ai.session_created", "excel_ai.session_renamed", "excel_ai.session_deleted" }, audit.Select(a => a.Split('|')[0]));
    }

    [DockerFact]
    public async Task Status_reports_health_and_each_roles_capabilities_and_locks_out_who_must_not_see_it()
    {
        var (f, line) = await TestAccess.NewFactory(Api, "X");
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f);
        using var viewer = await TestAccess.ClientIn(Api, R.ManagementViewer, f);
        using var supervisor = await TestAccess.ClientIn(Api, R.ProductionSupervisor, f, line);
        using var worker = await TestAccess.ClientIn(Api, R.Worker, f);
        using var doctor = await TestAccess.ClientIn(Api, R.Doctor, f);
        using var security = await TestAccess.ClientIn(Api, R.SecurityOfficer, f);

        var p = await Json(await planner.GetAsync("/api/excel-ai/status"), HttpStatusCode.OK);
        // No language model is configured on the test host: degraded, with the reason, never "online" by default.
        Assert.Equal("degraded", p.GetProperty("health").GetString());
        Assert.Equal("excelAi.health.modelNotConfigured", p.GetProperty("healthReason").GetString());
        Assert.Equal("excel-ai-system.v1", p.GetProperty("promptVersion").GetString());
        var pc = p.GetProperty("capabilities");
        Assert.True(pc.GetProperty("uploadExternal").GetBoolean() && pc.GetProperty("applyDraft").GetBoolean() && pc.GetProperty("scheduleReport").GetBoolean());
        Assert.False(pc.GetProperty("readOnly").GetBoolean() || pc.GetProperty("manageSettings").GetBoolean() || pc.GetProperty("viewAllSessions").GetBoolean());
        Assert.False(pc.TryGetProperty("applyDisabledReason", out _));
        Assert.Equal(10, p.GetProperty("limits").GetProperty("maxFileMb").GetInt32());

        // The Management Viewer: read-only mode, with the reason the UI shows.
        var vc = (await Json(await viewer.GetAsync("/api/excel-ai/status"), HttpStatusCode.OK)).GetProperty("capabilities");
        Assert.True(vc.GetProperty("readOnly").GetBoolean() && vc.GetProperty("runAnalysis").GetBoolean() && vc.GetProperty("export").GetBoolean());
        Assert.False(vc.GetProperty("uploadExternal").GetBoolean() || vc.GetProperty("applyDraft").GetBoolean());
        Assert.Equal("excelAi.reason.viewerReadOnly", vc.GetProperty("uploadDisabledReason").GetString());
        Assert.Equal("excelAi.reason.viewerReadOnly", vc.GetProperty("applyDisabledReason").GetString());
        // The supervisor analyses and uploads but applies nothing.
        var sc = (await Json(await supervisor.GetAsync("/api/excel-ai/status"), HttpStatusCode.OK)).GetProperty("capabilities");
        Assert.True(sc.GetProperty("uploadExternal").GetBoolean());
        Assert.Equal("excelAi.reason.noPermission", sc.GetProperty("applyDisabledReason").GetString());

        // Workers, medical roles and hidden roles: no route opens.
        foreach (var c in new[] { worker, doctor, security })
        {
            await Problem(await c.GetAsync("/api/excel-ai/status"), HttpStatusCode.Forbidden, "permission_denied");
            await Problem(await c.PostAsJsonAsync("/api/excel-ai/sessions", new { }), HttpStatusCode.Forbidden, "permission_denied");
        }
        // Only administrators read the settings.
        await Problem(await planner.GetAsync("/api/excel-ai/settings"), HttpStatusCode.Forbidden, "permission_denied");
    }

    [DockerFact]
    public async Task Settings_are_versioned_audited_kept_per_company_and_can_switch_a_role_off()
    {
        var (f1, _) = await TestAccess.NewFactory(Api, "X");
        var (f2, _) = await TestAccess.NewFactory(Api, "X");
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, f1);
        using var foreignAdmin = await TestAccess.ClientIn(Api, R.FactoryAdmin, f2);
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f1);
        using var qc = await TestAccess.ClientIn(Api, R.QcOfficer, f1);

        var first = await Json(await admin.GetAsync("/api/excel-ai/settings"), HttpStatusCode.OK);
        Assert.True(first.GetProperty("isDefault").GetBoolean());
        Assert.False(first.TryGetProperty("version", out _));
        Assert.Contains(first.GetProperty("switchableRoles").EnumerateArray(), r => r.GetString() == R.PlanningOfficer);
        Assert.DoesNotContain(first.GetProperty("switchableRoles").EnumerateArray(), r => r.GetString() == R.FactoryAdmin);
        await Problem(await foreignAdmin.GetAsync($"/api/excel-ai/settings?factoryId={f1}"), HttpStatusCode.NotFound, "factory_not_found");

        // Invalid changes are refused and change nothing.
        await Problem(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { maxFileMb = 500 }), HttpStatusCode.BadRequest, "maxFileMb_out_of_range");
        await Problem(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { disabledRoles = new[] { R.FactoryAdmin } }), HttpStatusCode.BadRequest, "disabledRoles_role_not_switchable");
        await Problem(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { viewerEphemeralUpload = true }), HttpStatusCode.BadRequest, "viewerEphemeralUpload_not_available");
        Assert.Equal(0, await Rag.WithDb(Api, db => db.ExcelAiSettings.CountAsync(s => s.FactoryId == f1)));

        // Switch the feature off for planners, and lower the retention.
        var saved = await Json(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { retentionDays = 14, disabledRoles = new[] { R.PlanningOfficer }, reason = "pilot with QC first" }), HttpStatusCode.OK);
        Assert.False(saved.GetProperty("isDefault").GetBoolean());
        Assert.Equal(14, saved.GetProperty("limits").GetProperty("retentionDays").GetInt32());
        var version = saved.GetProperty("version").GetUInt32();
        await Problem(await planner.GetAsync("/api/excel-ai/status"), HttpStatusCode.Forbidden, "excel_ai_switched_off");
        await Problem(await planner.PostAsJsonAsync("/api/excel-ai/sessions", new { }), HttpStatusCode.Forbidden, "excel_ai_switched_off");
        Assert.Equal(14, (await Json(await qc.GetAsync("/api/excel-ai/status"), HttpStatusCode.OK)).GetProperty("limits").GetProperty("retentionDays").GetInt32());
        // The other company is untouched.
        Assert.True((await Json(await foreignAdmin.GetAsync("/api/excel-ai/settings"), HttpStatusCode.OK)).GetProperty("isDefault").GetBoolean());

        // Later saves need the version they were based on.
        await Problem(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { retentionDays = 30 }), HttpStatusCode.BadRequest, "version_required");
        await Problem(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { retentionDays = 30, expectedVersion = version + 1000 }), HttpStatusCode.Conflict, "version_conflict");
        await Json(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { disabledRoles = Array.Empty<string>(), expectedVersion = version }), HttpStatusCode.OK);
        await Json(await planner.GetAsync("/api/excel-ai/status"), HttpStatusCode.OK);

        var audit = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().Where(a => a.FactoryId == f1 && a.Action == "excel_ai.settings_updated")
            .OrderBy(a => a.Id).Select(a => a.Reason).ToListAsync());
        Assert.Equal(2, audit.Count);
        Assert.Contains("retentionDays: 30 → 14", audit[0]);
        Assert.Contains("disabledRoles:  → PlanningOfficer", audit[0]);
        Assert.Contains("pilot with QC first", audit[0]);
        Assert.Contains("disabledRoles: PlanningOfficer → ", audit[1]);
    }

    [DockerFact]
    public async Task The_migration_creates_only_the_excel_ai_tables_and_rolls_back_cleanly()
    {
        const string previous = "20261204113822_AddMedicalModule";
        const string latestExcelAi = "20261213210037_AddExcelAi"; // later modules add their own tables
        var database = "bunonbrain_test_excel_ai_migration_" + Guid.NewGuid().ToString("N")[..8];
        var admin = new NpgsqlConnectionStringBuilder(_stack.ConnectionStringFor("postgres")) { Pooling = false, ApplicationName = "excel-ai-migration-test" };
        await using (var conn = new NpgsqlConnection(admin.ConnectionString))
        {
            await conn.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", conn);
            await create.ExecuteNonQueryAsync();
        }
        var options = new DbContextOptionsBuilder<BunonBrainDbContext>()
            .UseNpgsql(_stack.ConnectionStringFor(database), npg => { npg.MigrationsHistoryTable("__ef_migrations"); npg.UseVector(); })
            .Options;
        var tables = new[] { "excel_ai_actions", "excel_ai_datasets", "excel_ai_decisions", "excel_ai_messages", "excel_ai_rulesets", "excel_ai_run_steps",
            "excel_ai_runs", "excel_ai_sessions", "excel_ai_settings", "excel_ai_templates" };

        await using (var db = new BunonBrainDbContext(options))
        {
            async Task<List<string>> Tables() => await db.Database.SqlQueryRaw<string>(
                "SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' ORDER BY table_name").ToListAsync();
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(previous);
            var before = await Tables();
            Assert.DoesNotContain(before, t => t.StartsWith("excel_ai_", StringComparison.Ordinal));

            await migrator.MigrateAsync(latestExcelAi);
            var after = await Tables();
            Assert.Equal(tables, after.Where(t => t.StartsWith("excel_ai_", StringComparison.Ordinal)).ToArray());
            // Nothing else appeared or disappeared.
            Assert.Equal(before, after.Where(t => !t.StartsWith("excel_ai_", StringComparison.Ordinal)).ToList());
            // The rulesets table enforces "one prepares, another approves" in the database too.
            var check = await db.Database.SqlQueryRaw<string>(
                "SELECT pg_get_constraintdef(oid) AS \"Value\" FROM pg_constraint WHERE conname = 'CK_excel_ai_rulesets_separate_approver'").ToListAsync();
            Assert.Single(check);

            await migrator.MigrateAsync(previous);
            Assert.Equal(before, await Tables());
        }

        await using (var conn = new NpgsqlConnection(admin.ConnectionString))
        {
            await conn.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{database}\" WITH (FORCE)", conn);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
