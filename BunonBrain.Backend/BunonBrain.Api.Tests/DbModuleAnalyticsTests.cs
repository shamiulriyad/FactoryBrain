using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Module analytics against real PostgreSQL (a disposable local container):
/// figures worked out by hand, corrected records, date edges, empty periods,
/// invalid filters, factory and line isolation, module permissions, medical
/// suppression, the per-caller cache and audited exports.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbModuleAnalyticsTests
{
    private readonly PostgresStack _stack;
    public DbModuleAnalyticsTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private sealed record Reply(HttpStatusCode Status, JsonElement Body, string Raw, byte[] Bytes, string? ContentType);

    private async Task<Reply> Get(string path, string bearer)
    {
        using var client = Api.RawClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Add(TestClientIpStartupFilter.Header, TestClientIpStartupFilter.NewAddress());
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        var res = await client.SendAsync(req);
        var bytes = await res.Content.ReadAsByteArrayAsync();
        var raw = Encoding.UTF8.GetString(bytes);
        var json = raw.StartsWith('{') || raw.StartsWith('[') ? JsonDocument.Parse(raw).RootElement.Clone() : default;
        return new Reply(res.StatusCode, json, raw, bytes, res.Content.Headers.ContentType?.MediaType);
    }

    private async Task<JsonElement> Ok(string path, string bearer)
    {
        var r = await Get(path, bearer);
        Assert.True(r.Status == HttpStatusCode.OK, $"{path}: {(int)r.Status} {r.Raw}");
        return r.Body;
    }

    /// <summary>A figure of a module page; null when it has no data (nulls are left out of the JSON).</summary>
    private static double? Figure(JsonElement module, string id, string field = "value")
    {
        var k = module.GetProperty("kpis").EnumerateArray().First(x => x.GetProperty("id").GetString() == id);
        return k.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    }

    private static readonly DateOnly Day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).AddDays(-10);
    private static string Q(Guid factory, DateOnly from, DateOnly to, string more = "") => $"?factoryId={factory}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}{more}";

    private async Task<string> Person(string role, Guid factory, string? line = null)
    {
        using var scope = Api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
        var id = Guid.NewGuid();
        var user = new User { Id = id, Email = $"{role.ToLowerInvariant()}-{id:N}@modules.test", PasswordHash = "not-a-real-hash" };
        user.Roles.Add(new UserRole { UserId = id, RoleId = role });
        user.Factories.Add(new UserFactoryAssignment { UserId = id, FactoryId = factory });
        if (line is not null) user.Lines.Add(new UserProductionLineAssignment { UserId = id, LineId = line });
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var snapshot = await scope.ServiceProvider.GetRequiredService<IAccessSnapshotLoader>().LoadAsync(id, default);
        return scope.ServiceProvider.GetRequiredService<ITokenService>().IssueAccessToken(snapshot!, out _);
    }

    private sealed record Rig(Guid Factory, string Line1, string Line2, Guid Order, Guid Style, string Manager);

    /// <summary>
    /// Two lines. On <see cref="Day"/>: line 1 made 90 good, 6 rework, 4 rejected; line 2 made 50 good; a superseded
    /// record of 999 must never count. The day before: 100 good on line 1 (the comparison period of a one-day page).
    /// </summary>
    private async Task<Rig> NewRig()
    {
        var t = Guid.NewGuid().ToString("N")[..6];
        var (factory, style, order) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (l1, l2) = ($"mo-{t}-1", $"mo-{t}-2");
        await Rag.WithDb(Api, async db =>
        {
            db.Factories.Add(new Factory { Id = factory, Code = $"M{t.ToUpperInvariant()}", Name = $"Modules {t}" });
            await db.SaveChangesAsync();
            db.ProductionLines.Add(new ProductionLine { Id = l1, Name = $"One {t}", Workstations = 10, FactoryId = factory });
            db.ProductionLines.Add(new ProductionLine { Id = l2, Name = $"Two {t}", Workstations = 10, FactoryId = factory });
            db.ProductionStyles.Add(new ProductionStyle { Id = style, FactoryId = factory, Code = $"S-{t}", Name = "Tee", ApprovedSmv = 6 });
            db.ProductionOrders.Add(new ProductionOrder { Id = order, OrderNumber = $"PO-{t}", StyleId = style, Buyer = $"Buyer {t}", Quantity = 1000, DueDate = Day.AddDays(60), FactoryId = factory, CreatedByEmail = "t@t" });
            await db.SaveChangesAsync();
            ProductionOutputEvent Event(string line, DateOnly day, int good, int rework = 0, int reject = 0, double down = 0, bool superseded = false)
            {
                var start = day.ToDateTime(new TimeOnly(4, 0), DateTimeKind.Utc);
                return new ProductionOutputEvent
                {
                    LineId = line, OrderId = order, Stage = ProductionStage.SewingOutput, IntervalStartUtc = start, IntervalEndUtc = start.AddHours(1), ProductionDate = day,
                    Quantity = good, ReworkQuantity = rework, RejectQuantity = reject, OperatorsPresent = 10, DowntimeMinutes = down, DowntimeReason = down > 0 ? "Needle" : null,
                    IsSuperseded = superseded, Source = ProductionDataSource.Manual, RecordedByEmail = "t@t",
                };
            }
            var corrected = Event(l1, Day, 90, 6, 4, 15);
            db.ProductionOutputEvents.AddRange(corrected, Event(l2, Day, 50), Event(l1, Day.AddDays(-1), 100));
            await db.SaveChangesAsync();
            var replaced = Event(l1, Day, 999, superseded: true);
            replaced.SupersededById = corrected.Id;
            db.ProductionOutputEvents.Add(replaced);
            await db.SaveChangesAsync();
            return 0;
        });
        return new Rig(factory, l1, l2, order, style, await Person(R.FactoryManager, factory));
    }

    [DockerFact]
    public async Task Output_figures_match_the_records_and_corrected_ones_never_count()
    {
        var r = await NewRig();
        var d = await Ok($"/api/analytics/modules/output{Q(r.Factory, Day, Day)}", r.Manager);
        Assert.Equal(140, Figure(d, "output.good"));
        Assert.Equal(100, Figure(d, "output.good", "previous"));
        Assert.Equal(40, Figure(d, "output.good", "changePct"));
        Assert.Equal(4, Figure(d, "output.rework_rate"));      // 6 of 150
        Assert.Equal(2.7, Figure(d, "output.reject_rate"));    // 4 of 150
        Assert.Equal(15, Figure(d, "output.downtime"));
        Assert.Null(Figure(d, "output.achievement"));          // no plan: no data, never zero
        // Line and style filters, and both edges of the period.
        Assert.Equal(50, Figure(await Ok($"/api/analytics/modules/output{Q(r.Factory, Day, Day, $"&lineId={r.Line2}")}", r.Manager), "output.good"));
        Assert.Equal(240, Figure(await Ok($"/api/analytics/modules/output{Q(r.Factory, Day.AddDays(-1), Day, $"&styleId={r.Style}&compare=NONE")}", r.Manager), "output.good"));
        Assert.Null(Figure(await Ok($"/api/analytics/modules/output{Q(r.Factory, Day.AddDays(1), Day.AddDays(2))}", r.Manager), "output.good"));
        // The records list pages and never shows the superseded one.
        var page = await Ok($"/api/analytics/modules/output/records{Q(r.Factory, Day, Day, "&kind=output&page=2&pageSize=1")}", r.Manager);
        Assert.Equal((2, 1), (page.GetProperty("total").GetInt32(), page.GetProperty("items").GetArrayLength()));
        Assert.DoesNotContain("999", page.GetProperty("items")[0].GetProperty("cells").EnumerateArray().Select(c => c.ToString()));
        // Two days of history are not enough for an estimate, and it says so.
        var f = d.GetProperty("forecast");
        Assert.False(f.GetProperty("available").GetBoolean());
        Assert.Contains("at least 14", f.GetProperty("reason").GetString());
    }

    [DockerFact]
    public async Task A_period_that_goes_on_after_the_last_record_says_so()
    {
        var r = await NewRig();
        var d = await Ok($"/api/analytics/modules/output{Q(r.Factory, Day.AddDays(-1), Day.AddDays(8))}", r.Manager);
        Assert.Contains(d.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("8 days after it"));
        var uneven = await Ok($"/api/analytics/modules/output{Q(r.Factory, Day.AddDays(-1), Day, $"&compare=CUSTOM&compareFrom={Day:yyyy-MM-dd}&compareTo={Day:yyyy-MM-dd}")}", r.Manager);
        Assert.Contains(uneven.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("on 2 days, the comparison period on 1"));
        var same = await Ok($"/api/analytics/modules/output{Q(r.Factory, Day, Day)}", r.Manager);
        Assert.DoesNotContain(same.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("days after it"));
    }

    [DockerFact]
    public async Task An_empty_period_opens_every_module_without_figures_or_errors()
    {
        var r = await NewRig();
        var admin = await Person(R.FactoryAdmin, r.Factory);
        var list = (await Ok("/api/analytics/modules", admin)).EnumerateArray().Select(m => m.GetProperty("id").GetString()!).ToList();
        Assert.True(list.Count >= 12, $"only {list.Count} modules");
        foreach (var id in list)
        {
            var d = await Ok($"/api/analytics/modules/{id}{Q(r.Factory, new(2020, 1, 1), new(2020, 1, 31))}", admin);
            Assert.NotEqual(0, d.GetProperty("kpis").GetArrayLength() + d.GetProperty("charts").GetArrayLength());
        }
        var s = await Ok($"/api/analytics/summary{Q(r.Factory, new(2020, 1, 1), new(2020, 1, 31))}", admin);
        Assert.Equal(list.Count, s.GetProperty("modules").GetArrayLength());
        Assert.All(s.GetProperty("modules").EnumerateArray(), m => Assert.False(m.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String, m.GetRawText()));
    }

    [DockerFact]
    public async Task Wrong_filters_are_refused_clearly()
    {
        var r = await NewRig();
        foreach (var bad in new[] { "&compare=DECADE", "&grain=HOUR", "&compare=CUSTOM", "&lineId=no-such-line", "&source=FAKE" })
        {
            var x = await Get($"/api/analytics/modules/output{Q(r.Factory, Day, Day, bad)}", r.Manager);
            Assert.True((int)x.Status is >= 400 and < 500, $"{bad}: {(int)x.Status} {x.Raw}");
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Get($"/api/analytics/modules/output{Q(r.Factory, Day, Day.AddDays(-3))}", r.Manager)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/api/analytics/modules/nothing", r.Manager)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Get($"/api/analytics/modules/output/export{Q(r.Factory, Day, Day, "&format=exe")}", r.Manager)).Status);
    }

    [DockerFact]
    public async Task A_caller_never_sees_another_factory_or_line_even_after_someone_else_asked()
    {
        var (a, b) = (await NewRig(), await NewRig());
        // Fill the cache as the owner first: a cached answer must stay with its caller.
        Assert.Equal(140, Figure(await Ok($"/api/analytics/modules/output{Q(a.Factory, Day, Day)}", a.Manager), "output.good"));
        foreach (var path in new[] { "modules/output", "summary", "modules/output/records", "modules/output/export" })
            Assert.Equal(HttpStatusCode.Forbidden, (await Get($"/api/analytics/{path}{Q(a.Factory, Day, Day, "&kind=output")}", b.Manager)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get($"/api/analytics/filters?factoryId={a.Factory}", b.Manager)).Status);
        // Without a factory each caller gets their own only.
        var mine = await Ok($"/api/analytics/modules/output?from={Day:yyyy-MM-dd}&to={Day:yyyy-MM-dd}", b.Manager);
        Assert.Equal(140, Figure(mine, "output.good"));
        Assert.DoesNotContain(a.Line1, mine.GetRawText());
        Assert.DoesNotContain(a.Line1, (await Ok("/api/analytics/filters", b.Manager)).GetRawText());
        // A line supervisor: only the assigned line, asked for or not.
        var sup = await Person(R.ProductionSupervisor, a.Factory, a.Line2);
        var own = await Ok($"/api/analytics/modules/output{Q(a.Factory, Day, Day)}", sup);
        Assert.Equal(50, Figure(own, "output.good"));
        Assert.DoesNotContain(a.Line1, own.GetRawText());
        Assert.True((int)(await Get($"/api/analytics/modules/output{Q(a.Factory, Day, Day, $"&lineId={a.Line1}")}", sup)).Status is >= 400 and < 500);
    }

    [DockerFact]
    public async Task Modules_follow_the_permissions_of_the_module_they_come_from()
    {
        var r = await NewRig();
        var sup = await Person(R.ProductionSupervisor, r.Factory, r.Line1);
        var allowed = (await Ok("/api/analytics/modules", sup)).EnumerateArray().Select(m => m.GetProperty("id").GetString()!).ToList();
        Assert.Contains("output", allowed);
        foreach (var hidden in new[] { "finance", "audit", "medical" })
        {
            Assert.DoesNotContain(hidden, allowed);
            foreach (var path in new[] { "", "/export", "/records" })
                Assert.Equal(HttpStatusCode.Forbidden, (await Get($"/api/analytics/modules/{hidden}{path}{Q(r.Factory, Day, Day, "&kind=x")}", sup)).Status);
        }
        var summary = await Ok($"/api/analytics/summary{Q(r.Factory, Day, Day)}", sup);
        Assert.Equal(allowed.OrderBy(x => x), summary.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("module").GetProperty("id").GetString()!).OrderBy(x => x));
        foreach (var none in new[] { R.Worker, R.Nurse })
            Assert.Equal(HttpStatusCode.Forbidden, (await Get($"/api/analytics/summary{Q(r.Factory, Day, Day)}", await Person(none, r.Factory))).Status);
    }

    [DockerFact]
    public async Task Medical_analytics_never_show_a_person_or_a_small_group()
    {
        var r = await NewRig();
        var worker = Guid.NewGuid();
        await Rag.WithDb(Api, async db =>
        {
            db.Workers.Add(new WorkerProfile { Id = worker, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = r.Factory, WorkerCode = $"MW-{worker.ToString()[..6]}", FullName = "Secret Person" });
            await db.SaveChangesAsync();
            var at = new DateTimeOffset(Day.ToDateTime(new TimeOnly(5, 0)), TimeSpan.Zero);
            foreach (var type in new[] { "WALK_IN", "WALK_IN", "WALK_IN", "EMERGENCY" })
                db.Set<MedicalVisit>().Add(new MedicalVisit
                {
                    Reference = $"V-{Guid.NewGuid():N}"[..14], FactoryId = r.Factory, WorkerId = worker, VisitType = type, ArrivedAt = at,
                    ChiefComplaint = "SecretComplaint", Diagnosis = "SecretDiagnosis", RegisteredByEmail = "t@t",
                });
            await db.SaveChangesAsync();
            return 0;
        });
        var admin = await Person(R.MedicalAdmin, r.Factory);
        var d = await Ok($"/api/analytics/modules/medical{Q(r.Factory, Day, Day)}", admin);
        var raw = d.GetRawText();
        foreach (var secret in new[] { "Secret", worker.ToString(), "\"EMERGENCY\"" }) Assert.DoesNotContain(secret, raw);
        Assert.Equal(0, d.GetProperty("module").GetProperty("records").GetArrayLength());
        Assert.True((int)(await Get($"/api/analytics/modules/medical/records{Q(r.Factory, Day, Day, "&kind=visits")}", admin)).Status is >= 400 and < 500);
    }

    [DockerFact]
    public async Task Exports_hold_the_same_figures_and_are_audited()
    {
        var r = await NewRig();
        var csv = await Get($"/api/analytics/modules/output/export{Q(r.Factory, Day, Day, "&format=csv")}", r.Manager);
        Assert.Equal((HttpStatusCode.OK, "text/csv"), (csv.Status, csv.ContentType));
        Assert.Contains("Good output", csv.Raw);
        Assert.Contains("140", csv.Raw);
        var pdf = await Get($"/api/analytics/modules/output/export{Q(r.Factory, Day, Day, "&format=pdf")}", r.Manager);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf.Bytes, 0, 4));
        var audits = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().CountAsync(a => a.Action == "analytics.report_exported" && a.FactoryId == r.Factory));
        Assert.Equal(2, audits);
    }
}
