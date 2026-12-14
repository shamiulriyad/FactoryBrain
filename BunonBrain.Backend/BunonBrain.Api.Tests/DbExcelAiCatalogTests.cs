using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Attendance;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E2 on PostgreSQL: the data catalog reads factory data as the
/// caller. GT-4: a supervisor of lines 1–2 never sees line 3 through any source,
/// and a store officer can't open person-level attendance. The production figures
/// are the planning monitor's (the Home cards). Queries are validated before any
/// read, reproducible, snapshotted into the caller's own session only, and closed
/// to other companies. Synthetic data only.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbExcelAiCatalogTests
{
    private readonly PostgresStack _stack;
    public DbExcelAiCatalogTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private static DateOnly Today =>
        AttendanceCalculator.LocalDate(DateTimeOffset.UtcNow, AttendanceRules.ResolveTimeZone(AttendanceRules.DefaultTimeZone)!);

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

    private static Task<HttpResponseMessage> Query(HttpClient c, object body) => c.PostAsJsonAsync("/api/excel-ai/catalog/query", body);

    /// <summary>A signed-in account holding one role in one factory and several lines.</summary>
    private async Task<HttpClient> ClientWithLines(string role, Guid factory, params string[] lines)
    {
        using var scope = Api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
        var id = Guid.NewGuid();
        var user = new User { Id = id, Email = $"{role.ToLowerInvariant()}-{id:N}@tests.local", PasswordHash = "not-a-real-hash" };
        user.Roles.Add(new UserRole { UserId = id, RoleId = role });
        user.Factories.Add(new UserFactoryAssignment { UserId = id, FactoryId = factory });
        foreach (var l in lines) user.Lines.Add(new UserProductionLineAssignment { UserId = id, LineId = l });
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var snapshot = await scope.ServiceProvider.GetRequiredService<IAccessSnapshotLoader>().LoadAsync(id, default);
        var token = scope.ServiceProvider.GetRequiredService<ITokenService>().IssueAccessToken(snapshot!, out _);
        var client = Api.RawClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private sealed record Rig(Guid Factory, string L1, string L2, string L3);

    /// <summary>
    /// One factory, three lines. Each line has an allocation, a published plan item (targets 100 / 200 / 300),
    /// a planning exception and a QC inspection; L1 has three workers present today, L3 one.
    /// </summary>
    private async Task<Rig> SeedAsync()
    {
        var t = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var f = Guid.NewGuid();
        var (l1, l2, l3) = ($"x1-{t}".ToLowerInvariant(), $"x2-{t}".ToLowerInvariant(), $"x3-{t}".ToLowerInvariant());
        var shift = Guid.NewGuid();
        var today = Today;
        var now = DateTimeOffset.UtcNow;
        await Rag.WithDb(Api, async db =>
        {
            db.Factories.Add(new Factory { Id = f, Code = $"XC{t}", Name = $"Catalog {t}" });
            await db.SaveChangesAsync();
            foreach (var (l, i) in new[] { (l1, 1), (l2, 2), (l3, 3) })
                db.ProductionLines.Add(new ProductionLine { Id = l, Name = $"Line {i} {t}", Workstations = 10, FactoryId = f });
            db.Shifts.Add(new Shift { Id = shift, FactoryId = f, Code = "ALLDAY", Name = "All day", StartLocal = new TimeOnly(0, 0), EndLocal = new TimeOnly(23, 59), WorkingDays = 0b1111111 });
            var style = new ProductionStyle { Id = Guid.NewGuid(), FactoryId = f, Code = $"ST-{t}", Name = "Tee", ApprovedSmv = 12 };
            db.ProductionStyles.Add(style);
            var order = new ProductionOrder { Id = Guid.NewGuid(), OrderNumber = $"PO-{t}", StyleId = style.Id, Buyer = "Synthetic Buyer", Quantity = 5000, DueDate = today.AddDays(20), FactoryId = f, CreatedByEmail = "t@tests.local" };
            db.ProductionOrders.Add(order);
            var category = new QcDefectCategory { Code = $"xt_{t.ToLowerInvariant()}", Name = $"Synthetic stain {t}" };
            db.Set<QcDefectCategory>().Add(category);
            await db.SaveChangesAsync();

            var plan = new DailyProductionPlan { FactoryId = f, Reference = $"DP-{t}", PlanDate = today, RevisionNo = 1, Status = "PUBLISHED", PublishedAt = now, CreatedByEmail = "t@tests.local" };
            db.DailyProductionPlans.Add(plan);
            await db.SaveChangesAsync();
            var n = 0;
            foreach (var l in new[] { l1, l2, l3 })
            {
                n++;
                db.ProductionAllocations.Add(new ProductionAllocation { OrderId = order.Id, FactoryId = f, LineId = l, Quantity = 1000, PlannedStart = today.AddDays(-2), PlannedEnd = today.AddDays(5),
                    Priority = "NORMAL", Status = "PLANNED", CreatedByEmail = "t@tests.local" });
                db.DailyPlanItems.Add(new DailyPlanItem { PlanId = plan.Id, FactoryId = f, PlanDate = today, OrderId = order.Id, LineId = l, ShiftId = shift, TargetQuantity = 100 * n, TargetSource = "MANUAL" });
                db.ProductionExceptions.Add(new ProductionException { FactoryId = f, Type = "OUTPUT_BEHIND_TARGET", Severity = "HIGH", Status = "OPEN", DedupeKey = $"xc-{t}-{l}", LineId = l,
                    Title = $"Behind on {l}", Reason = "Synthetic", SupportingData = "{}", SuggestedInvestigation = "Check", SourceType = "REAL", DetectedAt = now, LastDetectedAt = now, Occurrences = 1 });
                db.QcInspections.Add(new QcInspection { FactoryId = f, Reference = $"QC-{t}-{n}", ProductType = "T-shirt", Stage = QcInspectionStage.EndOfLine, LineId = l, ImageStorageKey = "synthetic",
                    ImageContentType = "image/jpeg", ImageSizeBytes = 10, ImageSha256 = new string('a', 64), ImageWidth = 10, ImageHeight = 10, Status = QcInspectionStatus.Completed,
                    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, CreatedByEmail = "t@tests.local",
                    Findings = { new QcInspectionFinding { Source = QcFindingSource.Inspector, CategoryCode = category.Code, Severity = QcDefectSeverity.Major } } });
            }
            await db.SaveChangesAsync();

            foreach (var (l, count) in new[] { (l1, 3), (l3, 1) })
                for (var i = 0; i < count; i++)
                {
                    var w = Guid.NewGuid();
                    db.Workers.Add(new WorkerProfile { Id = w, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = f, WorkerCode = $"W-{t}-{l[..2]}{i}", FullName = "Synthetic Worker", LineId = l });
                    await db.SaveChangesAsync();
                    db.ShiftAssignments.Add(new WorkerShiftAssignment { WorkerId = w, FactoryId = f, ShiftId = shift, EffectiveFrom = today.AddDays(-30), AssignedByEmail = "t@tests.local" });
                    db.AttendanceSessions.Add(new AttendanceSession { WorkerId = w, FactoryId = f, LineId = l, ShiftId = shift, WorkDate = today, CheckInAt = now.AddHours(-1),
                        CheckInSource = "Device", Status = "Open", AttendanceMinutes = 60, NetWorkingMinutes = 60 });
                }
            await db.SaveChangesAsync();
            return 0;
        });
        return new Rig(f, l1, l2, l3);
    }

    private static List<string?> FirstColumn(JsonElement result) =>
        result.GetProperty("rows").EnumerateArray().Select(r => r[0].ValueKind == JsonValueKind.Null ? null : r[0].GetString()).ToList();

    [DockerFact]
    public async Task GT4_a_supervisor_of_lines_1_and_2_never_sees_line_3_and_a_store_officer_cant_open_person_level_data()
    {
        var rig = await SeedAsync();
        using var supervisor = await ClientWithLines(R.ProductionSupervisor, rig.Factory, rig.L1, rig.L2);
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        using var hr = await TestAccess.ClientIn(Api, R.HrOfficer, rig.Factory);
        using var store = await TestAccess.ClientIn(Api, R.StoreOfficer, rig.Factory);

        // The supervisor's catalog: only sources their role opens.
        var catalog = await Json(await supervisor.GetAsync("/api/excel-ai/catalog"), HttpStatusCode.OK);
        var ids = catalog.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("id").GetString()!).ToList();
        Assert.Contains("production.targets_and_counts", ids);
        Assert.Contains("quality.inspections", ids);
        Assert.DoesNotContain("workforce.people_detail", ids);
        Assert.DoesNotContain("store.inventory", ids);
        Assert.DoesNotContain("finance.bills", ids);
        Assert.DoesNotContain("documents.workflow", ids);
        await Problem(await Query(supervisor, new { source = "documents.workflow", metrics = new[] { new { agg = "count" } } }), HttpStatusCode.Forbidden, "source_not_allowed");

        // Every source with a line: grouped by line, the supervisor gets only lines 1–2; asking for line 3 finds nothing.
        var withLine = new[] { "production.targets_and_counts", "production.plans_and_allocations", "quality.inspections", "alerts.exceptions", "workforce.attendance_aggregate", "maintenance.downtime" };
        foreach (var source in withLine.Where(ids.Contains))
        {
            var grouped = await Json(await Query(supervisor, new { source, groupBy = new[] { "line_id" }, metrics = new[] { new { agg = "count" } } }), HttpStatusCode.OK);
            Assert.All(FirstColumn(grouped), l => Assert.True(l is null || l == rig.L1 || l == rig.L2, $"{source} leaked line {l}"));
            Assert.DoesNotContain(rig.L3, grouped.GetRawText());
            var line3 = await Json(await Query(supervisor, new { source, filters = new[] { new { column = "line_id", op = "eq", value = rig.L3 } }, metrics = new[] { new { agg = "count" } } }), HttpStatusCode.OK);
            Assert.Equal(0, line3.GetProperty("matchedRows").GetInt32());
        }
        // Line-scoped results say so.
        var scoped = await Json(await Query(supervisor, new { source = "production.targets_and_counts", metrics = new[] { new { agg = "sum", column = "target_pcs" } } }), HttpStatusCode.OK);
        Assert.Contains("your lines", scoped.GetProperty("scope").GetString());
        Assert.Equal(300m, scoped.GetProperty("rows")[0][0].GetDecimal()); // 100 + 200, never line 3's 300

        // The data is there: the factory manager sees line 3 in the same sources (the test isn't vacuous).
        foreach (var source in new[] { "production.targets_and_counts", "production.plans_and_allocations", "quality.inspections", "alerts.exceptions", "workforce.attendance_aggregate" })
        {
            var all = await Json(await Query(manager, new { source, groupBy = new[] { "line_id" }, metrics = new[] { new { agg = "count" } } }), HttpStatusCode.OK);
            Assert.True(FirstColumn(all).Contains(rig.L3) || all.GetProperty("hiddenGroups").GetInt32() > 0, $"manager should reach line 3 in {source}");
        }

        // Person-level attendance: HR only; a store officer is refused, and even HR can't rank people.
        await Problem(await Query(store, new { source = "workforce.people_detail", groupBy = new[] { "department" }, metrics = new[] { new { agg = "sum", column = "present" } } }),
            HttpStatusCode.Forbidden, "source_not_allowed");
        var people = await Json(await Query(hr, new { source = "workforce.people_detail", groupBy = new[] { "line_id" }, metrics = new[] { new { agg = "sum", column = "present" } } }), HttpStatusCode.OK);
        Assert.Equal(4m, people.GetProperty("totals")[1].GetDecimal());
        await Problem(await Query(hr, new { source = "workforce.people_detail", groupBy = new[] { "worker_code" }, metrics = new[] { new { agg = "sum", column = "late_minutes", @as = "late" } },
            sort = new[] { new { by = "late", desc = true } } }), HttpStatusCode.BadRequest, "ranking_not_allowed");
        await Problem(await Query(hr, new { source = "workforce.people_detail" }), HttpStatusCode.BadRequest, "aggregate_required");
        // No names leave the catalog.
        Assert.DoesNotContain("Synthetic Worker", people.GetRawText());

        // Aggregated attendance hides groups too small to be anonymous (line 3 has one worker), but they count in the totals.
        var att = await Json(await Query(manager, new { source = "workforce.attendance_aggregate", groupBy = new[] { "line_id" }, metrics = new[] { new { agg = "sum", column = "present" } } }), HttpStatusCode.OK);
        Assert.Equal(new[] { rig.L1 }, FirstColumn(att));
        Assert.Equal(1, att.GetProperty("hiddenGroups").GetInt32());
        Assert.Equal(4m, att.GetProperty("totals")[1].GetDecimal());
    }

    [DockerFact]
    public async Task Production_figures_are_the_planning_monitors_and_queries_are_validated_reproducible_and_snapshotted()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, rig.Factory);
        using var viewer = await TestAccess.ClientIn(Api, R.ManagementViewer, rig.Factory);

        // Target today = the planning monitor's (the Home "Today's production" card), per line and in total.
        var monitor = await Json(await manager.GetAsync($"/api/planning/monitor?factoryId={rig.Factory}"), HttpStatusCode.OK);
        var targets = await Json(await Query(manager, new
        {
            source = "production.targets_and_counts", from = Today, to = Today, groupBy = new[] { "line_id" },
            metrics = new object[] { new { agg = "sum", column = "target_pcs", @as = "target" }, new { agg = "sum", column = "actual_pcs", @as = "counted" }, new { ratio = "achievement_pct" } },
        }), HttpStatusCode.OK);
        Assert.Equal(monitor.GetProperty("summary").GetProperty("targetToday").GetInt32(), (int)targets.GetProperty("totals")[1].GetDecimal());
        Assert.Equal(600m, targets.GetProperty("totals")[1].GetDecimal());
        // No counter evidence: counted and achievement are empty, never 0.
        Assert.Equal(JsonValueKind.Null, targets.GetProperty("totals")[2].ValueKind);
        Assert.Equal(JsonValueKind.Null, targets.GetProperty("totals")[3].ValueKind);
        Assert.Contains(targets.GetProperty("definitions").EnumerateArray(), d => d.GetString()!.Contains("PUBLISHED daily production plan"));
        Assert.Equal(3, targets.GetProperty("rows").GetArrayLength());
        Assert.NotEqual(JsonValueKind.Null, targets.GetProperty("asOf").ValueKind);

        // The catalog shows when each source was last updated.
        var catalog = await Json(await viewer.GetAsync("/api/excel-ai/catalog"), HttpStatusCode.OK);
        var targetsSource = catalog.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "production.targets_and_counts");
        Assert.True(targetsSource.TryGetProperty("lastUpdated", out _));
        var described = await Json(await planner.GetAsync("/api/excel-ai/catalog/production.targets_and_counts"), HttpStatusCode.OK);
        Assert.Contains(described.GetProperty("columns").EnumerateArray(), c => c.GetProperty("name").GetString() == "actual_pcs");

        // The same query on the same data gives the same hash and rows.
        var q = new { source = "production.plans_and_allocations", groupBy = new[] { "line_id" }, metrics = new[] { new { agg = "sum", column = "quantity" } } };
        var a = await Json(await Query(planner, q), HttpStatusCode.OK);
        var b = await Json(await Query(planner, q), HttpStatusCode.OK);
        Assert.Equal(a.GetProperty("queryHash").GetString(), b.GetProperty("queryHash").GetString());
        Assert.Equal(a.GetProperty("rows").GetRawText(), b.GetProperty("rows").GetRawText());
        Assert.Equal(3000m, a.GetProperty("totals")[1].GetDecimal());

        // Refused before any data is read.
        await Problem(await Query(planner, new { source = "no.such.source" }), HttpStatusCode.NotFound, "source_not_found");
        await Problem(await Query(planner, new { source = "production.plans_and_allocations", groupBy = new[] { "quantity" } }), HttpStatusCode.BadRequest, "group_by_measure");
        await Problem(await Query(planner, new { source = "production.plans_and_allocations", groupBy = new[] { "password" } }), HttpStatusCode.BadRequest, "unknown_column");
        await Problem(await Query(planner, new { source = "production.targets_and_counts", from = Today.AddDays(-200), to = Today }), HttpStatusCode.BadRequest, "period_too_long");
        await Problem(await Query(planner, new { source = "quality.inspections", from = Today, to = Today.AddDays(1) }), HttpStatusCode.BadRequest, "period_in_future");
        await Problem(await Query(planner, new { source = "production.targets_and_counts", from = Today, to = Today.AddDays(-1) }), HttpStatusCode.BadRequest, "invalid_period");
        await Problem(await Query(planner, new { source = "production.targets_and_counts", dataSource = "FAKE" }), HttpStatusCode.BadRequest, "data_source_invalid");

        // Snapshots go into the caller's own session only.
        var session = (await Json(await planner.PostAsJsonAsync("/api/excel-ai/sessions", new { title = "Snapshot" }), HttpStatusCode.Created)).GetProperty("session").GetProperty("id").GetString()!;
        var snap = await Json(await Query(planner, new { q.source, q.groupBy, q.metrics, sessionId = session }), HttpStatusCode.OK);
        var snapshotId = Guid.Parse(snap.GetProperty("snapshotId").GetString()!);
        var row = await Rag.WithDb(Api, db => db.ExcelAiDatasets.AsNoTracking().SingleAsync(d => d.Id == snapshotId));
        Assert.Equal("INTERNAL_SNAPSHOT", row.Origin);
        Assert.Equal("READY", row.Status);
        Assert.Contains(snap.GetProperty("queryHash").GetString()!, row.SnapshotJson);
        Assert.Equal(64, row.FileHash!.Length);
        using var colleague = await TestAccess.ClientIn(Api, R.PlanningOfficer, rig.Factory);
        await Problem(await Query(colleague, new { q.source, sessionId = session, metrics = new[] { new { agg = "count" } } }), HttpStatusCode.NotFound, "session_not_found");
    }

    [DockerFact]
    public async Task Other_companies_switched_off_roles_and_people_without_excel_ai_get_nothing()
    {
        var rig = await SeedAsync();
        var (other, _) = await TestAccess.NewFactory(Api, "X");
        using var foreignManager = await TestAccess.ClientIn(Api, R.FactoryManager, other);
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, rig.Factory);
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, rig.Factory);
        using var worker = await TestAccess.ClientIn(Api, R.Worker, rig.Factory);
        using var doctor = await TestAccess.ClientIn(Api, R.Doctor, rig.Factory);

        // Another company's data: "not found", by catalog and by query.
        await Problem(await foreignManager.GetAsync($"/api/excel-ai/catalog?factoryId={rig.Factory}"), HttpStatusCode.NotFound, "factory_not_found");
        await Problem(await Query(foreignManager, new { source = "production.targets_and_counts", factoryId = rig.Factory, metrics = new[] { new { agg = "count" } } }),
            HttpStatusCode.NotFound, "factory_not_found");
        // Their own factory has none of these rows.
        var own = await Json(await Query(foreignManager, new { source = "production.plans_and_allocations", metrics = new[] { new { agg = "count" } } }), HttpStatusCode.OK);
        Assert.Equal(0m, own.GetProperty("rows")[0][0].GetDecimal());

        // Workers and medical roles: no route.
        foreach (var c in new[] { worker, doctor })
        {
            await Problem(await c.GetAsync("/api/excel-ai/catalog"), HttpStatusCode.Forbidden, "permission_denied");
            await Problem(await Query(c, new { source = "production.targets_and_counts" }), HttpStatusCode.Forbidden, "permission_denied");
        }

        // A role switched off in the factory settings loses the catalog at once.
        await Json(await Query(planner, new { source = "production.plans_and_allocations", metrics = new[] { new { agg = "count" } } }), HttpStatusCode.OK);
        await Json(await admin.PutAsJsonAsync("/api/excel-ai/settings", new { disabledRoles = new[] { R.PlanningOfficer } }), HttpStatusCode.OK);
        await Problem(await planner.GetAsync("/api/excel-ai/catalog"), HttpStatusCode.Forbidden, "excel_ai_switched_off");
        await Problem(await Query(planner, new { source = "production.plans_and_allocations", metrics = new[] { new { agg = "count" } } }), HttpStatusCode.Forbidden, "excel_ai_switched_off");
    }
}
