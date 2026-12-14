using System.Net;
using System.Text.Json;
using BunonBrain.Application.Attendance;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// The department agents (merchandising, planning, store, quality, workforce):
/// each reads only its own module's records of one company, keeps only what
/// needs attention, and a run goes through the same RAG → insight → approval
/// path as the floor agents. Workforce readings never name a worker.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbDepartmentAgentTests
{
    private readonly PostgresStack _stack;
    public DbDepartmentAgentTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private static readonly string[] DepartmentIds = { "merchandising-agent", "planning-agent", "store-agent", "quality-agent", "workforce-agent" };

    private static DateOnly Today =>
        AttendanceCalculator.LocalDate(DateTimeOffset.UtcNow, AttendanceRules.ResolveTimeZone(AttendanceRules.DefaultTimeZone)!);

    private sealed record Rig(Guid Factory, string Tag, string L1, string L2, string WorkerName, string WorkerCode);

    /// <summary>One company with something for every department agent to flag, and things it must leave out.</summary>
    private async Task<Rig> SeedAsync()
    {
        var t = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var f = Guid.NewGuid();
        var (l1, l2) = ($"da1-{t}".ToLowerInvariant(), $"da2-{t}".ToLowerInvariant());
        var today = Today;
        var now = DateTimeOffset.UtcNow;
        var workerName = $"Rahima Synthetic {t}";
        var workerCode = $"W-DA-{t}";
        await Rag.WithDb(Api, async db =>
        {
            db.Factories.Add(new Factory { Id = f, Code = $"DA{t}", Name = $"Dept agents {t}" });
            await db.SaveChangesAsync();
            db.ProductionLines.Add(new ProductionLine { Id = l1, Name = $"Line A {t}", Workstations = 10, FactoryId = f });
            db.ProductionLines.Add(new ProductionLine { Id = l2, Name = $"Line B {t}", Workstations = 10, FactoryId = f });

            // Merchandising: one order slipping, one on track.
            var late = new MerchOrder
            {
                FactoryId = f, Reference = $"MO-LATE-{t}", Buyer = "H&M", BuyerKey = "h&m", BuyerOrderNumber = $"PO-L-{t}",
                DeliveryDate = today.AddDays(6), RequiredDocumentTypes = new() { "purchase_order", "tech_pack" }, CreatedByEmail = "t@tests.local"
            };
            var fine = new MerchOrder
            {
                FactoryId = f, Reference = $"MO-FINE-{t}", Buyer = "Zara", BuyerKey = "zara", BuyerOrderNumber = $"PO-F-{t}",
                DeliveryDate = today.AddDays(90), CreatedByEmail = "t@tests.local"
            };
            db.MerchOrders.AddRange(late, fine);
            await db.SaveChangesAsync();
            db.MerchMilestones.Add(new MerchMilestone { OrderId = late.Id, Name = "Fabric booking", DueDate = today.AddDays(-3), CreatedByEmail = "t@tests.local" });
            db.MerchMilestones.Add(new MerchMilestone { OrderId = late.Id, Name = "PP sample approval", DueDate = today.AddDays(2), CreatedByEmail = "t@tests.local" });
            db.MerchMilestones.Add(new MerchMilestone { OrderId = fine.Id, Name = "Shipment booking", DueDate = today.AddDays(60), CreatedByEmail = "t@tests.local" });
            db.MerchConflicts.Add(new MerchConflict { OrderId = late.Id, FieldKey = "quantity", ValuesJson = "[]", Fingerprint = $"fp-{t}" });

            // Planning: an order due soon, only a third on a line and planned past its due date; one far away.
            var style = new ProductionStyle { Id = Guid.NewGuid(), FactoryId = f, Code = $"ST-{t}", Name = "Tee", ApprovedSmv = 12 };
            db.ProductionStyles.Add(style);
            var due = new ProductionOrder { Id = Guid.NewGuid(), OrderNumber = $"PO-DUE-{t}", StyleId = style.Id, Buyer = "H&M", Quantity = 3000, DueDate = today.AddDays(5), FactoryId = f, CreatedByEmail = "t@tests.local" };
            var later = new ProductionOrder { Id = Guid.NewGuid(), OrderNumber = $"PO-LATER-{t}", StyleId = style.Id, Quantity = 1000, DueDate = today.AddDays(45), FactoryId = f, CreatedByEmail = "t@tests.local" };
            db.ProductionOrders.AddRange(due, later);
            await db.SaveChangesAsync();
            db.ProductionAllocations.Add(new ProductionAllocation { OrderId = due.Id, FactoryId = f, LineId = l1, Quantity = 1000, PlannedStart = today, PlannedEnd = today.AddDays(8),
                Priority = "NORMAL", Status = "PLANNED", CreatedByEmail = "t@tests.local" });

            // Store: one item below its reorder level, one well stocked.
            var grn = new FactoryDocument { FactoryId = f, TypeCode = "store.grn", Category = "STORE", Reference = $"GRN-{t}", Title = "Receipt", CreatedByEmail = "t@tests.local" };
            db.FactoryDocuments.Add(grn);
            var low = new InventoryItem { FactoryId = f, Code = $"TRIM-{t}", CodeKey = $"trim-{t}".ToLowerInvariant(), Name = "Main label", Unit = "pcs", ReorderLevel = 500, CreatedByEmail = "t@tests.local" };
            var full = new InventoryItem { FactoryId = f, Code = $"FAB-{t}", CodeKey = $"fab-{t}".ToLowerInvariant(), Name = "Jersey fabric", Unit = "kg", ReorderLevel = 10, CreatedByEmail = "t@tests.local" };
            db.InventoryItems.AddRange(low, full);
            await db.SaveChangesAsync();
            db.StockMovements.Add(new StockMovement { FactoryId = f, ItemId = low.Id, Kind = "RECEIPT", Quantity = 1000, MovementDate = today.AddDays(-20), DocumentId = grn.Id, DocumentReference = grn.Reference, LineNo = 1, RecordedByEmail = "t@tests.local" });
            db.StockMovements.Add(new StockMovement { FactoryId = f, ItemId = low.Id, Kind = "ISSUE", Quantity = 700, MovementDate = today.AddDays(-2), DocumentId = grn.Id, DocumentReference = grn.Reference, LineNo = 2, RecordedByEmail = "t@tests.local" });
            db.StockMovements.Add(new StockMovement { FactoryId = f, ItemId = full.Id, Kind = "RECEIPT", Quantity = 5000, MovementDate = today.AddDays(-20), DocumentId = grn.Id, DocumentReference = grn.Reference, LineNo = 3, RecordedByEmail = "t@tests.local" });

            // Quality: a rejected inspection with a major defect on line A.
            var category = new QcDefectCategory { Code = $"da_{t.ToLowerInvariant()}", Name = $"Open seam {t}" };
            db.Set<QcDefectCategory>().Add(category);
            await db.SaveChangesAsync();
            db.QcInspections.Add(new QcInspection
            {
                FactoryId = f, Reference = $"QC-DA-{t}", ProductType = "T-shirt", Stage = QcInspectionStage.EndOfLine, LineId = l1, ImageStorageKey = "synthetic",
                ImageContentType = "image/jpeg", ImageSizeBytes = 10, ImageSha256 = new string('a', 64), ImageWidth = 10, ImageHeight = 10,
                Status = QcInspectionStatus.Reviewed, Outcome = QcInspectionOutcome.Reject, ReviewedAt = DateTime.UtcNow, ReviewedByEmail = "qa@tests.local",
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, CreatedByEmail = "t@tests.local",
                Findings = { new QcInspectionFinding { Source = QcFindingSource.Inspector, CategoryCode = category.Code, Severity = QcDefectSeverity.Major } }
            });

            // Workforce: a named worker who came late on line B.
            var shift = Guid.NewGuid();
            db.Shifts.Add(new Shift { Id = shift, FactoryId = f, Code = "DAY", Name = "Day", StartLocal = new TimeOnly(8, 0), EndLocal = new TimeOnly(17, 0), WorkingDays = 0b1111111 });
            var w = Guid.NewGuid();
            db.Workers.Add(new WorkerProfile { Id = w, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = f, WorkerCode = workerCode, FullName = workerName, LineId = l2 });
            await db.SaveChangesAsync();
            db.AttendanceSessions.Add(new AttendanceSession
            {
                WorkerId = w, FactoryId = f, LineId = l2, ShiftId = shift, WorkDate = today, CheckInAt = now.AddHours(-1), CheckInSource = "Device", Status = "Open",
                AttendanceMinutes = 60, NetWorkingMinutes = 60, IsLate = true, LateMinutes = 25
            });
            await db.SaveChangesAsync();
            return 0;
        });
        return new Rig(f, t, l1, l2, workerName, workerCode);
    }

    private static async Task<JsonElement> Working(HttpClient c, string agent, Guid factory)
    {
        using var r = await c.GetAsync($"/api/agents/{agent}/working?factoryId={factory}");
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static List<(string Slice, string Label, string Value)> Readings(JsonElement view) =>
        view.GetProperty("readings").EnumerateArray()
            .Select(r => (r.GetProperty("slice").GetString()!, r.GetProperty("label").GetString()!, r.GetProperty("value").GetString()!)).ToList();

    [DockerFact]
    public async Task Every_company_gets_the_five_department_agents_in_its_roster()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        using var doc = JsonDocument.Parse(await manager.GetStringAsync($"/api/agents?factoryId={rig.Factory}"));
        var ids = doc.RootElement.EnumerateArray().Select(a => a.GetProperty("id").GetString()).ToList();
        Assert.All(DepartmentIds, id => Assert.Contains(id, ids));
        Assert.Contains("line-throughput-agent", ids);
        Assert.All(doc.RootElement.EnumerateArray(), a => Assert.Equal(rig.Factory.ToString(), a.GetProperty("factoryId").GetString()));
    }

    [DockerFact]
    public async Task The_merchandising_agent_flags_the_slipping_buyer_order_and_leaves_the_one_on_track()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        var view = await Working(manager, "merchandising-agent", rig.Factory);
        var readings = Readings(view);

        var order = Assert.Single(readings, r => r.Label.Contains($"MO-LATE-{rig.Tag}"));
        Assert.Equal("merch", order.Slice);
        Assert.Contains("Fabric booking", order.Value);
        Assert.Contains("3 days late", order.Value);
        Assert.Contains("PP sample approval in 2 days", order.Value);
        Assert.Contains("not linked to a production order", order.Value);
        Assert.Contains("1 open document conflict(s) on: quantity", order.Value);
        Assert.Contains("purchase order, tech pack", order.Value);
        Assert.DoesNotContain(readings, r => r.Label.Contains($"MO-FINE-{rig.Tag}"));
        Assert.All(readings, r => Assert.Equal("merch", r.Slice));
        Assert.True(view.GetProperty("approvalRequired").GetBoolean());
        Assert.Contains($"- {order.Label}: {order.Value}", view.GetProperty("question").GetString());
    }

    [DockerFact]
    public async Task The_planning_agent_flags_the_order_not_fully_on_a_line_and_planned_past_its_due_date()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        var readings = Readings(await Working(manager, "planning-agent", rig.Factory));

        var due = Assert.Single(readings, r => r.Label.Contains($"PO-DUE-{rig.Tag}"));
        Assert.Contains("only 1000 of 3000 pcs are on a line (2000 pcs unplanned)", due.Value);
        Assert.Contains("3 days after the due date", due.Value);
        Assert.DoesNotContain(readings, r => r.Label.Contains($"PO-LATER-{rig.Tag}"));
    }

    [DockerFact]
    public async Task The_store_agent_flags_the_item_below_its_reorder_level_only()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        var readings = Readings(await Working(manager, "store-agent", rig.Factory));

        var low = Assert.Single(readings, r => r.Label.Contains($"TRIM-{rig.Tag}"));
        Assert.Contains("on hand 300 pcs", low.Value);
        Assert.Contains("reorder level 500 (at or below)", low.Value);
        Assert.Contains("issued 700 in the last 7 days", low.Value);
        Assert.Contains("about 3 day(s) of stock left", low.Value);
        Assert.DoesNotContain(readings, r => r.Label.Contains($"FAB-{rig.Tag}"));
    }

    [DockerFact]
    public async Task The_quality_agent_names_the_rejecting_line_and_the_defect()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        var readings = Readings(await Working(manager, "quality-agent", rig.Factory));

        var line = Assert.Single(readings, r => r.Label == $"Line A {rig.Tag}");
        Assert.Contains("1 inspection(s): 1 reject, 0 rework (100% not passed), 1 major/critical defect(s)", line.Value);
        var defect = Assert.Single(readings, r => r.Label == $"Defect da_{rig.Tag.ToLowerInvariant()}");
        Assert.Contains($"most on Line A {rig.Tag}", defect.Value);
    }

    [DockerFact]
    public async Task The_workforce_agent_counts_lateness_per_line_and_never_names_a_worker()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        var view = await Working(manager, "workforce-agent", rig.Factory);
        var readings = Readings(view);

        var line = Assert.Single(readings, r => r.Label == $"Line B {rig.Tag}");
        Assert.Contains("1 shift(s) worked, 1 late (100%, 25 min in total)", line.Value);
        var raw = view.GetRawText();
        Assert.DoesNotContain(rig.WorkerName, raw);
        Assert.DoesNotContain(rig.WorkerCode, raw);
        Assert.False(view.GetProperty("approvalRequired").GetBoolean());
    }

    [DockerFact]
    public async Task Another_company_never_sees_these_readings()
    {
        var rig = await SeedAsync();
        var other = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, other.Factory);
        foreach (var id in DepartmentIds)
        {
            var raw = (await Working(manager, id, other.Factory)).GetRawText();
            Assert.DoesNotContain(rig.Tag, raw);
        }
        // And the first company is out of the other's reach.
        using var r = await manager.GetAsync($"/api/agents/merchandising-agent/working?factoryId={rig.Factory}");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [DockerFact]
    public async Task A_merchandising_run_stores_its_finding_under_the_company_and_waits_for_approval()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        using var res = await manager.PostAsync($"/api/agents/merchandising-agent/run?factoryId={rig.Factory}", Rag.Json(new { }));
        var raw = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{(int)res.StatusCode}: {raw}");
        using var body = JsonDocument.Parse(raw);
        Assert.True(body.RootElement.GetProperty("approvalPending").GetBoolean());
        var insightId = body.RootElement.GetProperty("insight").GetProperty("id").GetString()!;

        var (question, _) = Api.RagQuestions.Last();
        Assert.Contains($"MO-LATE-{rig.Tag}", question);
        var stored = await Rag.WithDb(Api, db => db.Insights.AsNoTracking().SingleAsync(i => i.Id == insightId));
        Assert.Equal(rig.Factory, stored.FactoryId);
        Assert.Equal("merchandising-agent", stored.AgentId);
        Assert.True(await Rag.WithDb(Api, db => db.Approvals.AnyAsync(a => a.InsightId == insightId && a.FactoryId == rig.Factory)));
    }

    [DockerFact]
    public async Task With_nothing_flagged_the_question_names_what_the_agent_reads()
    {
        var empty = Guid.NewGuid();
        await Rag.WithDb(Api, async db =>
        {
            db.Factories.Add(new Factory { Id = empty, Code = $"DE{Guid.NewGuid():N}"[..8].ToUpperInvariant(), Name = "Empty dept company" });
            await db.SaveChangesAsync();
            return 0;
        });
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, empty);
        var view = await Working(manager, "store-agent", empty);
        Assert.Empty(view.GetProperty("readings").EnumerateArray());
        Assert.Contains("No store item of this company is behind plan or flagged", view.GetProperty("question").GetString());
    }
}

/// <summary>The department agents' definitions and wording, without a database.</summary>
public sealed class DepartmentAgentUnitTests
{
    [Fact]
    public void Each_department_agent_reads_one_known_slice_and_has_a_unique_id()
    {
        var agents = DbInitializer.DepartmentAgents().ToList();
        Assert.Equal(5, agents.Count);
        Assert.Equal(agents.Count, agents.Select(a => a.Id).Distinct().Count());
        Assert.All(agents, a =>
        {
            var slice = Assert.Single(a.ContextSlices);
            Assert.Contains(slice, AgentDepartmentReadings.All);
            Assert.False(string.IsNullOrWhiteSpace(a.Purpose));
            Assert.False(string.IsNullOrWhiteSpace(a.PurposeBn));
        });
        // Workforce only counts; the others go to Approvals before anyone acts.
        Assert.Equal(RiskTier.Low, agents.Single(a => a.Id == "workforce-agent").Risk);
        Assert.All(agents.Where(a => a.Id != "workforce-agent"), a => Assert.Equal(RiskTier.Medium, a.Risk));
    }

    [Theory]
    [InlineData("merch", "buyer order, milestone or order document")]
    [InlineData("stock", "store item")]
    [InlineData("*", "line, order or machine")]
    [InlineData("machines", "line, order or machine")]
    public void The_empty_question_names_what_the_agent_reads(string slice, string expected)
    {
        var agent = new AgentDefinition { Id = "x", Name = "x", NameBn = "x", Purpose = "x", PurposeBn = "x", ContextSlices = new() { slice } };
        Assert.Equal(expected, AgentRunService.Scope(agent));
    }
}
