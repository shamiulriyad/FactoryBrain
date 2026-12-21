using System.Net;
using System.Text.Json;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Infrastructure.Brain;
using Microsoft.EntityFrameworkCore;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// The one-brain map (<c>GET /api/brain/map</c>): every module of one company
/// as a region of one brain, with live numbers. A region the caller can't open
/// is locked and carries no numbers; a line supervisor sees only their lines;
/// medical counts are anonymised; another company's map is not found.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbBrainMapTests
{
    private readonly PostgresStack _stack;
    public DbBrainMapTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private sealed record Rig(Guid Factory, string Tag, string L1, string L2, string QcOne, string QcTwo, string InsightTitle, string AlertBody);

    private static QcInspection Qc(Guid f, string line, string reference) => new()
    {
        FactoryId = f, Reference = reference, ProductType = "T-shirt", Stage = QcInspectionStage.EndOfLine, LineId = line, ImageStorageKey = "synthetic",
        ImageContentType = "image/jpeg", ImageSizeBytes = 10, ImageSha256 = new string('a', 64), ImageWidth = 10, ImageHeight = 10,
        Status = QcInspectionStatus.Reviewed, Outcome = QcInspectionOutcome.Reject, ReviewedAt = DateTime.UtcNow, ReviewedByEmail = "qa@tests.local",
        CreatedByEmail = "qa@tests.local",
    };

    /// <summary>One company: a QC check on each of two lines, one agent finding, one floor alert, one clinic visit.</summary>
    private async Task<Rig> SeedAsync(bool medicalVisit = true)
    {
        var t = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var f = Guid.NewGuid();
        var (l1, l2) = ($"bm1-{t}".ToLowerInvariant(), $"bm2-{t}".ToLowerInvariant());
        var title = $"Line A is behind plan {t}";
        var alert = $"Needle broke on Line A {t}";
        await Rag.WithDb(Api, async db =>
        {
            db.Factories.Add(new Factory { Id = f, Code = $"BM{t}", Name = $"Brain map {t}" });
            await db.SaveChangesAsync();
            db.ProductionLines.Add(new ProductionLine { Id = l1, Name = $"Line A {t}", Workstations = 10, FactoryId = f });
            db.ProductionLines.Add(new ProductionLine { Id = l2, Name = $"Line B {t}", Workstations = 10, FactoryId = f });
            await db.SaveChangesAsync();
            db.QcInspections.Add(Qc(f, l1, $"QC-BM1-{t}"));
            db.QcInspections.Add(Qc(f, l2, $"QC-BM2-{t}"));
            db.Insights.Add(new Insight
            {
                Id = $"ins-bm-{t}", FactoryId = f, AgentId = "line-agent", AgentLabel = "Line Efficiency Agent",
                Title = title, TitleBn = "লাইন পিছিয়ে", Finding = "Output below plan.", FindingBn = "উৎপাদন কম।",
                Recommendation = new InsightRecommendation
                {
                    Title = "Move an operator", TitleBn = "অপারেটর সরান", Action = "Balance the line", ActionBn = "লাইন ব্যালান্স",
                    RiskTier = RiskTier.Low, TargetStage = Stage.Approved,
                },
                Stage = Stage.Approved, Confidence = 0.7,
            });
            db.FloorAlerts.Add(new FloorAlert { Id = $"alert-bm-{t}", FactoryId = f, BodyEn = alert, BodyBn = "সুই ভেঙেছে" });
            if (medicalVisit)
            {
                var w = Guid.NewGuid();
                db.Workers.Add(new WorkerProfile { Id = w, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = f, WorkerCode = $"W-BM-{t}", FullName = "Synthetic worker", LineId = l1 });
                await db.SaveChangesAsync();
                db.MedicalVisits.Add(new MedicalVisit { FactoryId = f, WorkerId = w, Reference = $"MV-BM-{t}", ChiefComplaint = "Headache", RegisteredByEmail = "nurse@tests.local" });
            }
            await db.SaveChangesAsync();
            return 0;
        });
        return new Rig(f, t, l1, l2, $"QC-BM1-{t}", $"QC-BM2-{t}", title, alert);
    }

    private static async Task<JsonElement> MapAsync(HttpClient c, Guid factory)
    {
        using var r = await c.GetAsync($"/api/brain/map?factoryId={factory}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static JsonElement Region(JsonElement map, string id) =>
        map.GetProperty("regions").EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);

    /// <summary>Null fields are left out of the JSON.</summary>
    private static bool Missing(JsonElement e, string name) => !e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null;

    private static string Feed(JsonElement map) =>
        string.Join("\n", map.GetProperty("feed").EnumerateArray().Select(s => s.GetProperty("text").GetString()));

    [Fact]
    public async Task Manager_sees_the_whole_brain_with_live_numbers_wiring_models_and_roles()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        var map = await MapAsync(manager, rig.Factory);

        Assert.Equal(rig.Factory, map.GetProperty("factoryId").GetGuid());
        Assert.Equal(18, map.GetProperty("regions").GetArrayLength());
        Assert.Equal(2, Region(map, "qc-camera").GetProperty("week").GetInt64());
        Assert.Equal(2, Region(map, "qc-camera").GetProperty("total").GetInt64());
        Assert.False(Missing(Region(map, "qc-camera"), "lastAt"));
        Assert.Equal(1, Region(map, "alerts").GetProperty("week").GetInt64());
        Assert.False(Missing(Region(map, "alerts"), "lastAt"));
        Assert.Equal(1, Region(map, "agents").GetProperty("total").GetInt64());
        Assert.True(Missing(Region(map, "store"), "lastAt"));
        Assert.Equal(1, Region(map, "agents").GetProperty("week").GetInt64());
        Assert.Equal("live", Region(map, "agents").GetProperty("status").GetString());
        Assert.Equal("idle", Region(map, "store").GetProperty("status").GetString());

        // Every region is wired to the core, directly or through another region.
        var flows = map.GetProperty("flows").EnumerateArray().ToList();
        Assert.Contains(flows, f => f.GetProperty("from").GetString() == "qc-camera" && f.GetProperty("to").GetString() == "core");
        Assert.Contains(flows, f => f.GetProperty("from").GetString() == "agents" && f.GetProperty("to").GetString() == "approvals");
        var wired = flows.SelectMany(f => new[] { f.GetProperty("from").GetString(), f.GetProperty("to").GetString() }).ToHashSet();
        Assert.All(map.GetProperty("regions").EnumerateArray(), r => Assert.Contains(r.GetProperty("id").GetString(), wired));

        Assert.True(map.GetProperty("core").GetProperty("models").GetArrayLength() >= 4);
        Assert.Contains(rig.InsightTitle, Feed(map));
        Assert.Contains(rig.QcOne, Feed(map));
        Assert.Contains($"Floor alert: {rig.AlertBody}", Feed(map));
        Assert.Contains($"({rig.QcOne}): reject", Feed(map));
        var roles = map.GetProperty("roles").EnumerateArray().ToList();
        Assert.Equal(BunonBrain.Application.Access.AccessCatalog.AllRoles.Count, roles.Count);
        Assert.Equal("full", roles.Single(r => r.GetProperty("roleId").GetString() == R.FactoryManager).GetProperty("reach").GetString());
        Assert.NotEqual("full", roles.Single(r => r.GetProperty("roleId").GetString() == R.Worker).GetProperty("reach").GetString());
    }

    [Fact]
    public async Task Medical_counts_are_anonymised_small_groups_hidden_and_no_dates()
    {
        var rig = await SeedAsync();
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, rig.Factory);
        var medical = Region(await MapAsync(manager, rig.Factory), "medical");
        Assert.True(medical.GetProperty("private").GetBoolean());
        Assert.Equal(BrainMapService.SmallCount - 1, medical.GetProperty("week").GetInt64()); // one visit is shown as "fewer than 3"
        Assert.True(Missing(medical, "total"));
        Assert.True(Missing(medical, "lastAt"));
    }

    [Fact]
    public async Task Line_supervisor_sees_their_own_line_and_locked_regions_carry_no_numbers()
    {
        var rig = await SeedAsync();
        using var supervisor = await TestAccess.ClientIn(Api, R.ProductionSupervisor, rig.Factory, rig.L1);
        var map = await MapAsync(supervisor, rig.Factory);

        Assert.Equal(1, Region(map, "qc-camera").GetProperty("week").GetInt64());
        var feed = Feed(map);
        Assert.Contains(rig.QcOne, feed);
        Assert.DoesNotContain(rig.QcTwo, feed);

        foreach (var id in new[] { "guard", "medical", "store" })
        {
            var r = Region(map, id);
            Assert.Equal("locked", r.GetProperty("status").GetString());
            Assert.True(Missing(r, "week"));
            Assert.True(Missing(r, "total"));
            Assert.True(Missing(r, "lastAt"));
        }
        // A locked region still says what it is and who can open it.
        Assert.Contains(R.FactoryAdmin, Region(map, "guard").GetProperty("roles").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task Another_companys_brain_is_not_found_and_roles_without_the_assistant_are_refused()
    {
        var rig = await SeedAsync(medicalVisit: false);
        var other = await SeedAsync(medicalVisit: false);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryManager, other.Factory);
        using var r = await outsider.GetAsync($"/api/brain/map?factoryId={rig.Factory}");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);

        // Without a factory the caller gets their own company.
        using var mine = await outsider.GetAsync("/api/brain/map");
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        Assert.Equal(other.Factory, JsonDocument.Parse(await mine.Content.ReadAsStringAsync()).RootElement.GetProperty("factoryId").GetGuid());

        using var worker = await TestAccess.ClientIn(Api, R.Worker, rig.Factory);
        using var w = await worker.GetAsync($"/api/brain/map?factoryId={rig.Factory}");
        Assert.Equal(HttpStatusCode.Forbidden, w.StatusCode);
    }
}
