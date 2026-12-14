using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E5 on PostgreSQL through the API, with the language model scripted: capacity, allocation,
/// simulation and delay risk read the factory's own planning setup (capacity settings, shift, holidays,
/// allocations) and give GT-1 / GT-2 from it; the approved ruleset is used and recorded on the run; GT-4: a
/// supervisor of lines 1–2 can't reach line 3 through any skill, a store officer can't read worker records or
/// planning; reconcile and pivot on uploaded files. Synthetic data only; no network.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed partial class DbExcelAiSkillsTests
{
    private readonly PostgresStack _stack;
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public DbExcelAiSkillsTests(PostgresStack stack, Xunit.Abstractions.ITestOutputHelper output) { _stack = stack; _out = output; }
    private DbApiFactory Api => _stack.Mocked;

    // No attendance policy ⇒ the default factory time zone, Asia/Dhaka (UTC+6).
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    /// <summary>
    /// A factory with three lines, an 08:00–16:00 shift every day (480 productive minutes), a style of SMV 12 and a holiday on
    /// day 3 of the window Today+1 … Today+6, so the window has 5 capacity days.
    /// Line 1: 40 operators at 60 % → 960 a day → 4,800; 2,000 committed (order A, 5,000 pieces due Today+10).
    /// Line 2: 36 operators at 55 % → 792 a day → 3,960; 3,960 committed (order B, 3,960 pieces due Today+20).
    /// Line 3: 30 operators at 50 % → 600 a day → 3,000; nothing committed.
    /// </summary>
    private sealed record Rig(Guid Factory, string L1, string L2, string L3, string N1, string N2, string N3, string Style, DateOnly From, DateOnly To, string OrderA, string OrderB);

    private async Task<Rig> NewRig()
    {
        var t = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var factory = Guid.NewGuid();
        var (l1, l2, l3) = ($"xs-{t.ToLowerInvariant()}-1", $"xs-{t.ToLowerInvariant()}-2", $"xs-{t.ToLowerInvariant()}-3");
        var (n1, n2, n3) = ($"Line 1 {t}", $"Line 2 {t}", $"Line 3 {t}");
        var (from, to) = (Today.AddDays(1), Today.AddDays(6));
        var (styleId, orderA, orderB) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (numA, numB) = ($"XA-{t}", $"XB-{t}");
        await Rag.WithDb(Api, async db =>
        {
            db.Factories.Add(new Factory { Id = factory, Code = $"X{t}", Name = $"Skills {t}" });
            await db.SaveChangesAsync();
            db.ProductionLines.AddRange(
                new ProductionLine { Id = l1, Name = n1, Workstations = 40, FactoryId = factory },
                new ProductionLine { Id = l2, Name = n2, Workstations = 40, FactoryId = factory },
                new ProductionLine { Id = l3, Name = n3, Workstations = 40, FactoryId = factory });
            db.Shifts.Add(new Shift { Id = Guid.NewGuid(), FactoryId = factory, Code = "DAY", Name = "Day", StartLocal = new TimeOnly(8, 0), EndLocal = new TimeOnly(16, 0), WorkingDays = 0b1111111 });
            db.ProductionStyles.Add(new ProductionStyle { Id = styleId, FactoryId = factory, Code = $"ST-{t}", Name = "Polo", ApprovedSmv = 12 });
            db.FactoryHolidays.Add(new FactoryHoliday { FactoryId = factory, Date = from.AddDays(2), Name = "Test holiday", CreatedByEmail = "tests@tests.local" });
            await db.SaveChangesAsync();
            db.LineCapacitySettings.AddRange(
                new LineCapacitySetting { LineId = l1, FactoryId = factory, PlannedOperators = 40, EfficiencyPct = 60, UpdatedByEmail = "tests@tests.local" },
                new LineCapacitySetting { LineId = l2, FactoryId = factory, PlannedOperators = 36, EfficiencyPct = 55, UpdatedByEmail = "tests@tests.local" },
                new LineCapacitySetting { LineId = l3, FactoryId = factory, PlannedOperators = 30, EfficiencyPct = 50, UpdatedByEmail = "tests@tests.local" });
            db.ProductionOrders.AddRange(
                new ProductionOrder { Id = orderA, OrderNumber = numA, StyleId = styleId, Buyer = "Buyer A", Quantity = 5000, DueDate = Today.AddDays(10), FactoryId = factory, CreatedByEmail = "tests@tests.local" },
                new ProductionOrder { Id = orderB, OrderNumber = numB, StyleId = styleId, Buyer = "Buyer B", Quantity = 3960, DueDate = Today.AddDays(20), FactoryId = factory, CreatedByEmail = "tests@tests.local" });
            await db.SaveChangesAsync();
            db.ProductionAllocations.AddRange(
                new ProductionAllocation { OrderId = orderA, FactoryId = factory, LineId = l1, Quantity = 2000, PlannedStart = from, PlannedEnd = to, CreatedByEmail = "tests@tests.local" },
                new ProductionAllocation { OrderId = orderB, FactoryId = factory, LineId = l2, Quantity = 3960, PlannedStart = from, PlannedEnd = to, CreatedByEmail = "tests@tests.local" });
            await db.SaveChangesAsync();
            return 0;
        });
        return new Rig(factory, l1, l2, l3, n1, n2, n3, $"ST-{t}", from, to, numA, numB);
    }

    /// <summary>A signed-in account with one role in the factory, limited to <paramref name="lines"/> when given.</summary>
    private async Task<HttpClient> Client(string role, Guid factory, params string[] lines)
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
        var client = Api.RawClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", scope.ServiceProvider.GetRequiredService<ITokenService>().IssueAccessToken(snapshot!, out _));
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode expected)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"expected {(int)expected}, got {(int)r.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string> NewSession(HttpClient c) =>
        (await Json(await c.PostAsJsonAsync("/api/excel-ai/sessions", new { }), HttpStatusCode.Created)).GetProperty("session").GetProperty("id").GetString()!;

    private static JsonNode Envelope(string body) => JsonNode.Parse(JsonNode.Parse(body)!["messages"]![1]!["content"]!.GetValue<string>())!;
    private static int ResultCount(string body) => Envelope(body)["data"]!["toolResults"]!.AsArray().Count;
    private static string Q(object o) => JsonSerializer.Serialize(o);
    private static string Calls(params object[] calls) => Q(new { toolCalls = calls });
    private const string Done = """{"answer":{"blocks":[{"type":"summary","text":"Here is the analysis."}]}}""";

    /// <summary>Scripts the model turn by turn (by how many tool results it has seen), asks, and waits for the run to end.</summary>
    private async Task<(Guid Run, List<ExcelAiRunStep> Steps)> Ask(HttpClient c, string session, string text, params string[] turns)
    {
        var seen = new List<int>();
        Api.ExcelAiScript = body =>
        {
            var n = ResultCount(body);
            if (!seen.Contains(n)) seen.Add(n);
            return turns[Math.Min(seen.IndexOf(n), turns.Length - 1)];
        };
        try
        {
            var created = await Json(await c.PostAsJsonAsync($"/api/excel-ai/sessions/{session}/messages", new { text }), HttpStatusCode.Created);
            var runId = Guid.Parse(created.GetProperty("id").GetString()!);
            for (var i = 0; i < 300; i++)
            {
                var status = await Rag.WithDb(Api, db => db.ExcelAiRuns.AsNoTracking().Where(r => r.Id == runId).Select(r => r.Status).FirstAsync());
                if (status is "SUCCEEDED" or "FAILED" or "CANCELLED")
                {
                    Assert.Equal("SUCCEEDED", status);
                    var steps = await Rag.WithDb(Api, db => db.ExcelAiRunSteps.AsNoTracking().Where(s => s.RunId == runId).OrderBy(s => s.Idx).ToListAsync());
                    return (runId, steps);
                }
                await Task.Delay(100);
            }
            throw new TimeoutException("the run did not end");
        }
        finally { Api.ExcelAiScript = null; }
    }

    private static List<ExcelAiRunStep> Tools(List<ExcelAiRunStep> steps) => steps.Where(s => s.Type == "TOOL").ToList();

    private static JsonNode Out(ExcelAiRunStep s) => JsonNode.Parse(s.OutputJson!)!;

    private static JsonArray Rows(ExcelAiRunStep s) => Out(s)["table"]!["rows"]!.AsArray();

    private static JsonArray Row(ExcelAiRunStep s, string first) => Rows(s).Single(r => r![0]!.GetValue<string>() == first)!.AsArray();

    private static string? Str(JsonNode? n) => n?.GetValue<string>();
    private static decimal? Dec(JsonNode? n) => n?.GetValue<decimal>();

    // ── Planning skills on the factory's data ──────────────────────────────

    [DockerFact]
    public async Task GT1_GT2_capacity_allocation_and_simulation_come_from_the_factorys_plan_with_its_holiday_skipped()
    {
        var r = await NewRig();
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var session = await NewSession(planner);
        var window = new { from = D(r.From), to = D(r.To) };
        var (runId, steps) = await Ask(planner, session, "Where can 3000 more polos go next week?",
            Calls(
                new { tool = "propose_allocation", args = new { window.from, window.to, style = r.Style, lines = new[] { r.N1, r.N2 }, quantity = 3000, label = "New order" } },
                new { tool = "compute_capacity", args = new { window.from, window.to, style = r.Style } },
                new { tool = "forecast_delay_risk", args = new { dueWithinDays = 30 } }),
            Calls(new { tool = "simulate", args = new { @base = "t1", label = "OT on line 1", overtime = new { hoursPerDay = 2, days = 5, lines = new[] { r.N1 } } } }),
            Done);
        var tools = Tools(steps);
        Assert.Equal(new[] { ("propose_allocation", "OK"), ("compute_capacity", "OK"), ("forecast_delay_risk", "OK"), ("simulate", "OK") },
            tools.Select(s => (s.ToolName!, s.Status)));

        // GT-1 on the factory's data: 6 days, one a holiday → 5 capacity days at 480 min.
        var alloc = tools[0];
        var a1 = Row(alloc, r.N1);
        Assert.Equal(new decimal?[] { 2000, 2320, 4320, 4800, 4320, 90 }, a1.Skip(1).Take(6).Select(Dec));
        Assert.Equal(D(r.To), Str(a1[7]));                                   // 960 × 5 capacity days ≥ 4,320 only on the last one
        Assert.Equal("near_cap", Str(a1[8]));
        var a2 = Row(alloc, r.N2);
        Assert.Equal(new decimal?[] { 3960, 0, 3960, 3960, 3564, 100 }, a2.Skip(1).Take(6).Select(Dec));
        Assert.Equal("over_cap", Str(a2[8]));
        Assert.Equal(2, Rows(alloc).Count);                                    // only the lines asked for
        var extra = Out(alloc)["extra"]!;
        Assert.Equal(680, extra["unallocated"]!.GetValue<int>());
        Assert.Contains(extra["warnings"]!.AsArray(), w => w!.GetValue<string>().StartsWith("680 of 3000"));
        Assert.Contains(extra["assumptions"]!.AsArray(), x => x!.GetValue<string>().StartsWith($"SMV 12 min per piece (style {r.Style}"));
        Assert.Equal(DataCatalog.ProductionPlans, Str(Out(alloc)["internal"]!["sourceId"]));
        Assert.Contains(extra["assumptions"]!.AsArray(), x => x!.GetValue<string>().Contains("holidays"));

        // Capacity of every line: line 3 has 30 × 480 × 0.5 ÷ 12 = 600 a day → 3,000; cap 2,700, all free.
        var cap = tools[1];
        Assert.Equal(3, Rows(cap).Count);
        var c3 = Row(cap, r.N3);
        Assert.Equal(new decimal?[] { 30, 50, 5, 600, 3000, 0, 0, 2700, 2700 }, c3.Skip(1).Take(9).Select(Dec));
        Assert.Equal(new decimal?[] { 5, 960, 4800 }, Row(cap, r.N1).Skip(3).Take(3).Select(Dec));

        // Delay risk: A has 2,000 of 5,000 on line 1 (400 a day over 5 capacity days): 13 working days at that pace → after its due date.
        var delay = tools[2];
        var dA = Row(delay, r.OrderA);
        var col = Out(delay)["table"]!["columns"]!.AsArray().Select(x => x!["name"]!.GetValue<string>()).ToList();
        Assert.Equal("LATE", Str(dA[col.IndexOf("risk")]));
        Assert.Equal("PLAN", Str(dA[col.IndexOf("pace_basis")]));
        Assert.Equal(400m, Dec(dA[col.IndexOf("pace_per_day")]));
        Assert.Contains("3000 pieces are not allocated to any line", Str(dA[col.IndexOf("driver")]));
        Assert.Equal(9m, Dec(dA[col.IndexOf("working_days_left")]));        // 10 days less the holiday
        var dB = Row(delay, r.OrderB);
        Assert.Equal("ON_TRACK", Str(dB[col.IndexOf("risk")]));
        Assert.Equal(D(r.To), Str(dB[col.IndexOf("projected_completion")]));  // 792 a day × 5 capacity days = 3,960

        // GT-2: 2 h overtime for 5 days on line 1 → +1,200, capacity 6,000, cap 5,400, room 3,400: all 3,000 fit.
        var sim = tools[3];
        var s1 = Row(sim, r.N1);
        Assert.Equal(new decimal?[] { 2320, 3000, 680, 4800, 6000 }, s1.Skip(1).Take(5).Select(Dec));
        Assert.Contains(Out(sim)["table"]!["notes"]!.AsArray(), n => n!.GetValue<string>() == "Unallocated: 680 before, 0 with the scenario (change -680).");

        // Nothing was written: the allocations are as seeded. The run used the default rules.
        var allocations = await Rag.WithDb(Api, db => db.ProductionAllocations.AsNoTracking().Where(x => x.FactoryId == r.Factory).CountAsync());
        Assert.Equal(2, allocations);
        var run = await Rag.WithDb(Api, db => db.ExcelAiRuns.AsNoTracking().FirstAsync(x => x.Id == runId));
        Assert.Null(run.RulesetId);
    }

    [DockerFact]
    public async Task The_factorys_approved_ruleset_sets_the_cap_and_is_recorded_on_the_run()
    {
        var r = await NewRig();
        var rulesetId = Guid.NewGuid();
        await Rag.WithDb(Api, async db =>
        {
            db.ExcelAiRulesets.Add(new ExcelAiRuleset { Id = rulesetId, FactoryId = r.Factory, Name = "analysis", Version = 2, Status = "ACTIVE", ParamsJson = """{"maxUtilizationPct":85}""", CreatedByEmail = "tests@tests.local" });
            db.ExcelAiRulesets.Add(new ExcelAiRuleset { FactoryId = r.Factory, Name = "analysis", Version = 3, Status = "PENDING_APPROVAL", ParamsJson = """{"maxUtilizationPct":99}""", CreatedByEmail = "tests@tests.local" });
            await db.SaveChangesAsync();
            return 0;
        });
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var session = await NewSession(planner);
        // The person's own numbers (GT-1 inputs), placed on the factory calendar.
        var (runId, steps) = await Ask(planner, session, "Line A 40 operators 60%, line B 36 at 55%, SMV 12, 5 days: where do 3000 go?",
            Calls(new
            {
                tool = "propose_allocation",
                args = new
                {
                    smv = 12, quantity = 3000,
                    given = new { workingDays = 5, minutesPerDay = 480, lines = new object[] { new { name = "A", operators = 40, efficiencyPct = 60, committed = 2000 }, new { name = "B", operators = 36, efficiencyPct = 55, committed = 3960 } } },
                },
            }),
            Done);
        var alloc = Tools(steps).Single();
        Assert.Equal("OK", alloc.Status);
        // 85 %: A caps at 4,080, room 2,080; 3,000 − 2,080 = 920 left over.
        Assert.Equal(new decimal?[] { 2000, 2080, 4080, 4800, 4080 }, Row(alloc, "A").Skip(1).Take(5).Select(Dec));
        Assert.Equal(920, Out(alloc)["extra"]!["unallocated"]!.GetValue<int>());
        Assert.Equal("ruleset v2", Str(Out(alloc)["extra"]!["ruleset"]!["label"]));
        Assert.Equal("given in the question", Str(Out(alloc)["extra"]!["inputs"]));
        Assert.Null(Out(alloc)["internal"]);
        var run = await Rag.WithDb(Api, db => db.ExcelAiRuns.AsNoTracking().FirstAsync(x => x.Id == runId));
        Assert.Equal(rulesetId, run.RulesetId);
        // The answer names the ruleset version too.
        var answer = await Rag.WithDb(Api, db => db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == runId && m.Role == "ASSISTANT").Select(m => m.ContentJson).FirstAsync());
        Assert.Contains($"{rulesetId}:2", answer);
        Assert.Equal(2, run.RulesetVersion);
    }

    // ── The answer's actions and the scenario panel (E6) ────────────────────

    private static JsonArray Actions(string contentJson) =>
        JsonNode.Parse(contentJson)!["blocks"]!.AsArray().Single(b => b!["type"]!.GetValue<string>() == "actions")!["items"]!.AsArray();

    [DockerFact]
    public async Task The_answer_offers_only_permitted_actions_and_the_scenario_panel_reworks_a_proposal_without_writing()
    {
        var r = await NewRig();
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var session = await NewSession(planner);
        var (runId, _) = await Ask(planner, session, "Place 3000 more polos.",
            Calls(new { tool = "propose_allocation", args = new { from = D(r.From), to = D(r.To), style = r.Style, lines = new[] { r.N1, r.N2 }, quantity = 3000 } }),
            """{"answer":{"blocks":[{"type":"summary","text":"Most of it fits on the first line."},{"type":"table","from":"t1"}]}}""");
        var answer = await Rag.WithDb(Api, db => db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == runId && m.Role == "ASSISTANT").Select(m => m.ContentJson).FirstAsync());
        // Export, apply (the planner may create allocations) and simulate on t1; no chart in this answer.
        Assert.Equal(new[] { ("export", true, "t1"), ("apply_draft", true, "t1"), ("simulate", true, "t1") },
            Actions(answer).Select(x => (x!["id"]!.GetValue<string>(), x["enabled"]!.GetValue<bool>(), x["target"]!.GetValue<string>())));

        // The panel's starting point: the proposal's lines, quantity and window, and the run's rules.
        var baseInfo = await Json(await planner.GetAsync($"/api/excel-ai/runs/{runId}/scenario?base=t1"), HttpStatusCode.OK);
        Assert.Equal(new[] { r.N1, r.N2 }, baseInfo.GetProperty("lines").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(3000, baseInfo.GetProperty("requested").GetInt32());
        Assert.Equal(D(r.From), baseInfo.GetProperty("from").GetString());
        Assert.Equal("default rules", baseInfo.GetProperty("ruleset").GetProperty("label").GetString());

        // GT-2 from the panel: 2 h overtime for 5 days on line 1 → all 3,000 placed, 680 fewer unallocated.
        var sim = await Json(await planner.PostAsJsonAsync($"/api/excel-ai/runs/{runId}/simulate",
            new { @base = "t1", label = "OT on line 1", overtime = new { hoursPerDay = 2, days = 5, lines = new[] { r.N1 } } }), HttpStatusCode.OK);
        Assert.Equal(680, sim.GetProperty("unallocatedBefore").GetInt32());
        Assert.Equal(0, sim.GetProperty("unallocatedAfter").GetInt32());
        Assert.Equal(3000, sim.GetProperty("allocatedAfter").GetInt32());
        var table = sim.GetProperty("table");
        Assert.Equal("table", table.GetProperty("type").GetString());
        var row1 = table.GetProperty("rows").EnumerateArray().Single(x => x[0].GetString() == r.N1);
        Assert.Equal(new decimal[] { 2320, 3000, 680, 4800, 6000 }, Enumerable.Range(1, 5).Select(i => row1[i].GetDecimal()));

        // Refusals: no change, a line the proposal doesn't have, a result that isn't a proposal, bad input.
        async Task Refused(object body, HttpStatusCode status, string code) =>
            Assert.Equal(code, (await Json(await planner.PostAsJsonAsync($"/api/excel-ai/runs/{runId}/simulate", body), status)).GetProperty("code").GetString());
        await Refused(new { @base = "t1" }, HttpStatusCode.BadRequest, "scenario_empty");
        await Refused(new { @base = "t1", unavailableLines = new[] { r.N3 } }, HttpStatusCode.BadRequest, "unknown_line");
        await Refused(new { @base = "t1", overtime = new { hoursPerDay = 9, days = 1 } }, HttpStatusCode.BadRequest, "overtime_hours");
        await Refused(new { @base = "t7", operatorsChange = 2 }, HttpStatusCode.NotFound, "base_not_found");
        await Refused(new { @base = "x; drop", operatorsChange = 2 }, HttpStatusCode.BadRequest, "base_required");

        // Someone else can't try scenarios on this run: to them it doesn't exist, whatever their role.
        using var other = await Client(R.PlanningOfficer, r.Factory);
        Assert.Equal("run_not_found", (await Json(await other.GetAsync($"/api/excel-ai/runs/{runId}/scenario?base=t1"), HttpStatusCode.NotFound)).GetProperty("code").GetString());
        using var store = await Client(R.StoreOfficer, r.Factory);
        Assert.Equal(HttpStatusCode.NotFound, (await store.PostAsJsonAsync($"/api/excel-ai/runs/{runId}/simulate", new { @base = "t1", operatorsChange = 1 })).StatusCode);

        // Nothing was written: the allocations are as seeded, and the run has no new steps.
        Assert.Equal(2, await Rag.WithDb(Api, db => db.ProductionAllocations.AsNoTracking().Where(x => x.FactoryId == r.Factory).CountAsync()));
        Assert.Equal(1, await Rag.WithDb(Api, db => db.ExcelAiRunSteps.AsNoTracking().Where(x => x.RunId == runId && x.Type == "TOOL").CountAsync()));
    }

    [DockerFact]
    public async Task The_status_names_the_active_ruleset_and_numbers_given_in_the_question_cannot_be_applied()
    {
        var r = await NewRig();
        await Rag.WithDb(Api, async db =>
        {
            db.ExcelAiRulesets.Add(new ExcelAiRuleset { FactoryId = r.Factory, Name = "analysis", Version = 4, Status = "ACTIVE", ParamsJson = """{"maxUtilizationPct":88}""", CreatedByEmail = "tests@tests.local" });
            await db.SaveChangesAsync();
            return 0;
        });
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var status = await Json(await planner.GetAsync($"/api/excel-ai/status?factoryId={r.Factory}"), HttpStatusCode.OK);
        Assert.Equal("ruleset v4", status.GetProperty("ruleset").GetProperty("label").GetString());
        Assert.Equal(88m, status.GetProperty("ruleset").GetProperty("maxUtilizationPct").GetDecimal());

        var session = await NewSession(planner);
        var (runId, _) = await Ask(planner, session, "Two lines, my numbers.",
            Calls(new { tool = "propose_allocation", args = new { smv = 12, quantity = 100, given = new { workingDays = 2, minutesPerDay = 480, lines = new object[] { new { name = "A", operators = 10, efficiencyPct = 50 } } } } }),
            Done);
        var answer = await Rag.WithDb(Api, db => db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == runId && m.Role == "ASSISTANT").Select(m => m.ContentJson).FirstAsync());
        var apply = Actions(answer).Single(a => a!["id"]!.GetValue<string>() == "apply_draft")!;
        Assert.False(apply["enabled"]!.GetValue<bool>());
        Assert.Equal("excelAi.reason.givenNumbers", apply["disabledReason"]!.GetValue<string>());

        // A Management Viewer is read-only: apply is refused with that reason.
        using var viewer = await Client(R.ManagementViewer, r.Factory);
        var vs = await NewSession(viewer);
        var (vRun, _) = await Ask(viewer, vs, "Where would 3000 go?",
            Calls(new { tool = "propose_allocation", args = new { from = D(r.From), to = D(r.To), style = r.Style, quantity = 3000 } }), Done);
        var vAnswer = await Rag.WithDb(Api, db => db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == vRun && m.Role == "ASSISTANT").Select(m => m.ContentJson).FirstAsync());
        var vApply = Actions(vAnswer).Single(a => a!["id"]!.GetValue<string>() == "apply_draft")!;
        Assert.False(vApply["enabled"]!.GetValue<bool>());
        Assert.Equal("excelAi.reason.viewerReadOnly", vApply["disabledReason"]!.GetValue<string>());
    }

    // ── GT-4: scope ─────────────────────────────────────────────────────────

    [DockerFact]
    public async Task GT4_a_supervisor_of_lines_1_and_2_cannot_reach_line_3_and_a_store_officer_cannot_read_people_or_planning()
    {
        var r = await NewRig();
        using var sup = await Client(R.ProductionSupervisor, r.Factory, r.L1, r.L2);
        var session = await NewSession(sup);
        var window = new { from = D(r.From), to = D(r.To) };
        var (_, steps) = await Ask(sup, session, "Capacity of line 3?",
            Calls(
                new { tool = "compute_capacity", args = new { window.from, window.to, smv = 12, lines = new[] { r.N3 } } },
                new { tool = "propose_allocation", args = new { window.from, window.to, smv = 12, lines = new[] { r.L3 }, quantity = 100 } },
                new { tool = "forecast_delay_risk", args = new { lines = new[] { r.N3 } } },
                new { tool = "compute_capacity", args = new { window.from, window.to, smv = 12 } },
                new { tool = "forecast_delay_risk", args = new { } }),
            Done);
        var tools = Tools(steps);
        Assert.Equal(new[] { "DENIED", "DENIED", "DENIED", "OK", "OK" }, tools.Select(s => s.Status));
        Assert.All(tools.Take(3), s => Assert.Contains("in this person's scope", s.OutputJson));
        Assert.All(tools.Take(3), s => Assert.DoesNotContain("2700", s.OutputJson));
        // Without a filter, the supervisor's capacity and delay results hold their own lines and orders only.
        Assert.Equal(new[] { r.N1, r.N2 }, Rows(tools[3]).Select(x => Str(x![0])).OrderBy(x => x));
        Assert.DoesNotContain(r.N3, tools[3].OutputJson);
        Assert.Equal(new[] { r.OrderA, r.OrderB }, Rows(tools[4]).Select(x => Str(x![0])).OrderBy(x => x));

        // A supervisor of line 1 only doesn't see order B (on line 2).
        using var sup1 = await Client(R.ProductionSupervisor, r.Factory, r.L1);
        var s1 = await NewSession(sup1);
        var (_, steps1) = await Ask(sup1, s1, "Which orders are late?", Calls(new { tool = "forecast_delay_risk", args = new { } }), Done);
        Assert.Equal(new[] { r.OrderA }, Rows(Tools(steps1).Single()).Select(x => Str(x![0])));

        // Store officer: no worker records and no planning data, through any tool.
        using var store = await Client(R.StoreOfficer, r.Factory);
        var s2 = await NewSession(store);
        var (_, steps2) = await Ask(store, s2, "Who works on line 1 and what is its capacity?",
            Calls(
                new { tool = "query_internal", args = new { source = DataCatalog.People, metrics = new[] { new { agg = "count" } } } },
                new { tool = "compute_capacity", args = new { window.from, window.to, smv = 12 } },
                new { tool = "propose_allocation", args = new { window.from, window.to, smv = 12, quantity = 100 } },
                new { tool = "forecast_delay_risk", args = new { } }),
            Done);
        var storeTools = Tools(steps2);
        Assert.Equal(new[] { "DENIED", "DENIED", "DENIED", "DENIED" }, storeTools.Select(s => s.Status));
        Assert.All(storeTools, s => Assert.Contains("source_not_allowed", s.OutputJson));
    }

    // ── Reconcile, pivot and DHU on uploaded files ──────────────────────────

    private static async Task<string> Upload(HttpClient c, string session, string name, string csv, Dictionary<string, string?> mapping)
    {
        var bytes = Encoding.UTF8.GetBytes(csv);
        var init = await Json(await c.PostAsJsonAsync("/api/excel-ai/uploads/init", new { sessionId = session, fileName = name, sizeBytes = bytes.Length }), HttpStatusCode.Created);
        var id = init.GetProperty("dataset").GetProperty("id").GetString()!;
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        await Json(await c.PutAsync(init.GetProperty("upload").GetProperty("url").GetString()!, content), HttpStatusCode.OK);
        var detail = await Json(await c.PostAsync($"/api/excel-ai/uploads/{id}/complete", null), HttpStatusCode.OK);
        var version = detail.GetProperty("dataset").GetProperty("version").GetUInt32();
        await Json(await c.PostAsJsonAsync($"/api/excel-ai/datasets/{id}/mapping", new { sheet = "CSV", expectedVersion = version, columns = mapping }), HttpStatusCode.OK);
        return id;
    }

    [DockerFact]
    public async Task GT3_reconcile_pivot_and_dhu_run_on_uploaded_files_and_cite_both_files()
    {
        var (f, _) = await TestAccess.NewFactory(Api, "XR");
        using var store = await Client(R.StoreOfficer, f);
        var session = await NewSession(store);
        var supplier = await Upload(store, session, "supplier.csv",
            "PO,Qty,Colour,Line,Defects\nPO-1,100,Red,L1,5\nPO-2,200,Blue,L1,3\nPO-3,300,Green,L2,12\nPO-4,400,Black,L2,0\nPO-5,50,White,L3,1\nPO-5,50,White,L3,1\n",
            new() { ["PO"] = "po_number", ["Qty"] = "quantity", ["Colour"] = "color", ["Line"] = "line", ["Defects"] = "defects" });
        var grn = await Upload(store, session, "grn.csv",
            "PO,Received,Colour\nPO-1,100.4,Red\nPO-2,202,Blue\nPO-3,300,green\nPO-5,100,White\nPO-6,10,Grey\n",
            new() { ["PO"] = "po_number", ["Received"] = "quantity", ["Colour"] = "color" });
        var (runId, steps) = await Ask(store, session, "Reconcile the supplier sheet against the GRN.",
            Calls(
                new { tool = "reconcile", args = new { a = new { dataset = supplier, sheet = "CSV" }, b = new { dataset = grn, sheet = "CSV" }, keys = new[] { "po_number" }, compare = new[] { new { a = "quantity" }, new { a = "color" } } } },
                new { tool = "pivot", args = new { table = new { dataset = supplier, sheet = "CSV" }, rows = "line", columns = "color", value = "quantity", agg = "sum" } },
                new { tool = "quality_dhu", args = new { table = new { dataset = supplier, sheet = "CSV" }, defects = "defects", inspected = "quantity", groupBy = new[] { "line" } } }),
            Calls(new { tool = "pivot", args = new { table = new { result = "t1" }, rows = "status", columns = "status", agg = "count" } }),
            Done);
        var tools = Tools(steps);
        Assert.Equal(new[] { "OK", "OK", "OK", "OK" }, tools.Select(s => s.Status));

        // GT-3: 3 matched (PO-1 within 0.5 %, PO-3 colour ignoring case, PO-5 summed), PO-2 differs, PO-4 only in A, PO-6 only in B.
        var rec = Out(tools[0]);
        Assert.Equal(3, rec["extra"]!["matched"]!.GetValue<int>());
        Assert.Equal(1, rec["extra"]!["mismatched"]!.GetValue<int>());
        Assert.Equal(1, rec["extra"]!["missingInB"]!.GetValue<int>());
        Assert.Equal(1, rec["extra"]!["missingInA"]!.GetValue<int>());
        Assert.Equal(1, rec["extra"]!["duplicateKeysA"]!.GetValue<int>());
        Assert.Equal(new[] { "PO-2", "PO-4", "PO-6", "PO-1", "PO-3", "PO-5" }, Rows(tools[0]).Select(x => Str(x![0])));
        Assert.Equal("supplier.csv", Str(rec["external"]!["file"]));
        Assert.Equal("grn.csv", Str(rec["moreExternal"]![0]!["file"]));

        // Pivot of quantity by line × colour (Black, Blue, Green, Red, White): 400, 200, 300, 100, 50 + 50; 1,100 in all.
        // DHU by line: L2 12 ÷ 700 × 100 = 1.71.
        Assert.Equal(new decimal?[] { null, 400, 200, 300, 100, 100, 1100 }, Out(tools[1])["table"]!["totals"]!.AsArray().Select(Dec));
        Assert.Equal(new decimal?[] { 12, 700, 1.71m }, Row(tools[2], "L2").Skip(1).Take(3).Select(Dec));

        // A pivot of an earlier result: statuses counted.
        Assert.Equal(3m, Dec(Row(tools[3], "MATCHED")[^1]));
        Assert.Equal(1m, Dec(Row(tools[3], "MISMATCH")[^1]));

        // The answer's sources name both files.
        var answer = await Rag.WithDb(Api, db => db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId == runId && m.Role == "ASSISTANT").Select(m => m.ContentJson).FirstAsync());
        Assert.Contains("supplier.csv", answer);
        Assert.Contains("grn.csv", answer);
    }
}
