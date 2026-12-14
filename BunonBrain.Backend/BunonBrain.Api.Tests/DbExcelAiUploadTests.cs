using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.ExcelAi.Upload;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E3 on PostgreSQL through the API: upload slot → file → check,
/// parse and profile → confirmed mapping with its quality report → delete, every
/// step audited; bad files refused and deleted with a reason; quotas; files
/// private to their owner and company (others get "not found", the company's
/// administrator may look but not change); retention deletes files and derived
/// data. Local file store (Supabase Storage is off in tests). Synthetic files only.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbExcelAiUploadTests
{
    private readonly PostgresStack _stack;
    public DbExcelAiUploadTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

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

    private static async Task<string> NewSession(HttpClient c, string title = "Upload test") =>
        (await Json(await c.PostAsJsonAsync("/api/excel-ai/sessions", new { title }), HttpStatusCode.Created)).GetProperty("session").GetProperty("id").GetString()!;

    private static Task<HttpResponseMessage> Init(HttpClient c, string session, string name, long size) =>
        c.PostAsJsonAsync("/api/excel-ai/uploads/init", new { sessionId = session, fileName = name, sizeBytes = size });

    private static async Task<HttpResponseMessage> Put(HttpClient c, string url, byte[] bytes, string mime)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mime);
        return await c.PutAsync(url, content);
    }

    /// <summary>init → PUT to the slot → complete; returns the dataset detail after complete.</summary>
    private static async Task<JsonElement> Upload(HttpClient c, string session, string name, byte[] bytes, string mime = XlsxMime)
    {
        var init = await Json(await Init(c, session, name, bytes.Length), HttpStatusCode.Created);
        var slot = init.GetProperty("upload");
        Assert.Equal("api", slot.GetProperty("mode").GetString());
        var id = init.GetProperty("dataset").GetProperty("id").GetString()!;
        Assert.Equal($"/api/excel-ai/uploads/{id}/content", slot.GetProperty("url").GetString());
        await Json(await Put(c, slot.GetProperty("url").GetString()!, bytes, mime), HttpStatusCode.OK);
        return await Json(await c.PostAsync($"/api/excel-ai/uploads/{id}/complete", null), HttpStatusCode.OK);
    }

    private static string Id(JsonElement detail) => detail.GetProperty("dataset").GetProperty("id").GetString()!;
    private static string Status(JsonElement detail) => detail.GetProperty("dataset").GetProperty("status").GetString()!;
    private static uint Version(JsonElement detail) => detail.GetProperty("dataset").GetProperty("version").GetUInt32();

    private Task<List<string>> Audit(Guid factory) => Rag.WithDb(Api, db => db.AuditLog.AsNoTracking()
        .Where(a => a.FactoryId == factory && a.Action.StartsWith("excel_ai.")).OrderBy(a => a.Id).Select(a => a.Action).ToListAsync());

    private string[] FilesOf(Guid factory)
    {
        var dir = Path.Combine(Api.ExcelAiStoragePath, factory.ToString("N"));
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories) : Array.Empty<string>();
    }

    private Task SetLimits(Guid factory, Func<ExcelAiLimits, ExcelAiLimits> change) => Rag.WithDb(Api, async db =>
    {
        var l = change(ExcelAiLimits.Defaults);
        db.ExcelAiSettings.Add(new ExcelAiSettingsRecord
        {
            FactoryId = factory, MaxFileMb = l.MaxFileMb, SupervisorMaxFileMb = l.SupervisorMaxFileMb, MaxSheets = l.MaxSheets, MaxRows = l.MaxRows,
            MaxColumns = l.MaxColumns, MaxFilesPerSession = l.MaxFilesPerSession, DailyUploadsPerUser = l.DailyUploadsPerUser, RetentionDays = l.RetentionDays,
            MaxSteps = l.MaxSteps, MaxToolCalls = l.MaxToolCalls, DailyTokenBudget = l.DailyTokenBudget, DisabledRolesJson = "[]", UpdatedByEmail = "tests@tests.local",
        });
        await db.SaveChangesAsync();
        return 0;
    });

    [DockerFact]
    public async Task An_upload_is_checked_profiled_mapped_and_deleted_with_every_step_audited()
    {
        var (f, _) = await TestAccess.NewFactory(Api, "U");
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f);
        var session = await NewSession(planner);

        var detail = await Upload(planner, session, "Dec orders.xlsx", XlsxFixture.OrderBook());
        Assert.Equal("MAPPING_NEEDED", Status(detail));
        var id = Id(detail);
        var profile = detail.GetProperty("profile");
        Assert.Equal("xlsx", profile.GetProperty("kind").GetString());
        Assert.Equal("not_configured", profile.GetProperty("scan").GetString());
        var sheet = profile.GetProperty("sheets")[0];
        Assert.Equal("Orders", sheet.GetProperty("sheet").GetString());
        Assert.Equal(3, sheet.GetProperty("rows").GetInt32());
        Assert.Equal(3, sheet.GetProperty("headerRow").GetInt32());
        var proposed = sheet.GetProperty("proposed").EnumerateArray().ToDictionary(p => p.GetProperty("column").GetString()!, p => p.GetProperty("concept").GetString());
        Assert.Equal("po_number", proposed["PO No"]);
        Assert.Equal("delivery_date", proposed["Ex-Fty"]);
        Assert.Contains(detail.GetProperty("concepts").EnumerateArray(), c => c.GetProperty("id").GetString() == "quantity" && c.GetProperty("type").GetString() == "number");
        // The file and its parsed rows sit under the factory's own prefix.
        Assert.Equal(new[] { ".gz", ".xlsx" }, FilesOf(f).Select(Path.GetExtension).OrderBy(x => x));

        // Completing again changes nothing; viewing and listing work.
        Assert.Equal("MAPPING_NEEDED", Status(await Json(await planner.PostAsync($"/api/excel-ai/uploads/{id}/complete", null), HttpStatusCode.OK)));
        detail = await Json(await planner.GetAsync($"/api/excel-ai/datasets/{id}"), HttpStatusCode.OK);
        var list = await Json(await planner.GetAsync($"/api/excel-ai/datasets?sessionId={session}"), HttpStatusCode.OK);
        Assert.Equal(id, Assert.Single(list.EnumerateArray()).GetProperty("id").GetString());
        // The bytes can't be replaced once received.
        await Problem(await Put(planner, $"/api/excel-ai/uploads/{id}/content", XlsxFixture.OrderBook(), XlsxMime), HttpStatusCode.Conflict, "upload_closed");

        // Mapping: version required, types checked, then confirmed with a quality report.
        var mapping = new Dictionary<string, string?> { ["PO No"] = "po_number", ["Order Qty"] = "quantity", ["Ex-Fty"] = "delivery_date", ["Style"] = "style", ["Buyer"] = null };
        await Problem(await planner.PostAsJsonAsync($"/api/excel-ai/datasets/{id}/mapping", new { sheet = "Orders", columns = mapping }), HttpStatusCode.BadRequest, "version_required");
        await Problem(await planner.PostAsJsonAsync($"/api/excel-ai/datasets/{id}/mapping",
            new { sheet = "Orders", columns = new Dictionary<string, string?> { ["Buyer"] = "quantity" }, expectedVersion = Version(detail) }), HttpStatusCode.BadRequest, "concept_type_mismatch");
        await Problem(await planner.PostAsJsonAsync($"/api/excel-ai/datasets/{id}/mapping",
            new { sheet = "Nope", columns = mapping, expectedVersion = Version(detail) }), HttpStatusCode.BadRequest, "sheet_not_found");
        var mapped = await Json(await planner.PostAsJsonAsync($"/api/excel-ai/datasets/{id}/mapping", new { sheet = "Orders", columns = mapping, expectedVersion = Version(detail) }), HttpStatusCode.OK);
        Assert.Equal("READY", Status(mapped));
        var confirmed = mapped.GetProperty("mapping").GetProperty("sheets")[0];
        Assert.Equal("quantity", confirmed.GetProperty("columns").GetProperty("Order Qty").GetString());
        Assert.False(confirmed.GetProperty("columns").TryGetProperty("Buyer", out _));
        Assert.Equal("ok", confirmed.GetProperty("quality").GetProperty("status").GetString());
        await Problem(await planner.PostAsJsonAsync($"/api/excel-ai/datasets/{id}/mapping", new { sheet = "Orders", columns = mapping, expectedVersion = Version(detail) }),
            HttpStatusCode.Conflict, "version_conflict");

        // Delete: files and derived data gone, a tombstone row stays.
        Assert.Equal("DELETED", (await Json(await planner.DeleteAsync($"/api/excel-ai/datasets/{id}"), HttpStatusCode.OK)).GetProperty("status").GetString());
        await Problem(await planner.GetAsync($"/api/excel-ai/datasets/{id}"), HttpStatusCode.NotFound, "dataset_not_found");
        Assert.Empty(FilesOf(f));
        var row = await Rag.WithDb(Api, db => db.ExcelAiDatasets.AsNoTracking().SingleAsync(d => d.Id == Guid.Parse(id)));
        Assert.Equal(("DELETED", null, null, "{}", "{}"), (row.Status, row.StorageKey, row.DataKey, row.ProfileJson, row.MappingJson));
        Assert.NotNull(row.FileHash);

        Assert.Equal(new[]
        {
            "excel_ai.session_created", "excel_ai.upload_started", "excel_ai.uploaded", "excel_ai.dataset_viewed",
            "excel_ai.mapping_confirmed", "excel_ai.dataset_deleted",
        }, await Audit(f));
    }

    [DockerFact]
    public async Task Bad_files_are_refused_deleted_and_explained()
    {
        var (f, _) = await TestAccess.NewFactory(Api, "U");
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f);
        var session = await NewSession(planner);

        // Refused by name or size before any upload.
        await Problem(await Init(planner, session, "book.xlsm", 100), HttpStatusCode.BadRequest, "macro_enabled");
        await Problem(await Init(planner, session, "book.xls", 100), HttpStatusCode.BadRequest, "legacy_xls");
        await Problem(await Init(planner, session, "tool.exe", 100), HttpStatusCode.BadRequest, "unsupported_type");
        await Problem(await Init(planner, session, "big.xlsx", 10L * 1024 * 1024 + 1), HttpStatusCode.RequestEntityTooLarge, "file_too_large");
        await Problem(await Init(planner, session, "nothing.csv", 0), HttpStatusCode.BadRequest, "empty_file");

        // Refused after upload: the file is deleted and the reason kept.
        var cases = new (string Name, byte[] Bytes, string Mime, string Code)[]
        {
            ("macros.xlsx", XlsxFixture.WithBinaryEntry(XlsxFixture.OrderBook(), "xl/vbaProject.bin", new byte[] { 1, 2, 3 }), XlsxMime, "macro_enabled"),
            ("bomb.xlsx", XlsxFixture.WithBinaryEntry(XlsxFixture.OrderBook(), "xl/media/pad.bin", new byte[8 * 1024 * 1024]), XlsxMime, "zip_bomb"),
            ("entities.xlsx", XlsxFixture.WithEntry(XlsxFixture.OrderBook(), "xl/workbook.xml",
                old => "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]>" + old![(old.IndexOf("?>", StringComparison.Ordinal) + 2)..]), XlsxMime, "xml_entities"),
            ("renamed.xlsx", Encoding.UTF8.GetBytes("PO,Qty\nA,1"), XlsxMime, "type_mismatch"),
        };
        foreach (var (name, bytes, mime, code) in cases)
        {
            var detail = await Upload(planner, session, name, bytes, mime);
            Assert.Equal("REJECTED", Status(detail));
            Assert.Equal(code, detail.GetProperty("dataset").GetProperty("rejectCode").GetString());
            // No profile for a refused file (the API omits null fields).
            Assert.False(detail.TryGetProperty("profile", out var p) && p.ValueKind != JsonValueKind.Null);
        }
        // Windows-1252 text (0xE9 "é" alone) is not UTF-8. Refused files don't count against the session's limit.
        var csv = await Upload(planner, session, "latin.csv", new byte[] { (byte)'P', (byte)'O', (byte)'\n', (byte)'c', 0xE9 }, "text/csv");
        Assert.Equal("csv_not_utf8", csv.GetProperty("dataset").GetProperty("rejectCode").GetString());
        Assert.Empty(FilesOf(f));

        // Out-of-order calls.
        var init = await Json(await Init(planner, session, "late.csv", 10), HttpStatusCode.Created);
        var id = init.GetProperty("dataset").GetProperty("id").GetString()!;
        await Problem(await planner.PostAsync($"/api/excel-ai/uploads/{id}/complete", null), HttpStatusCode.Conflict, "upload_missing");
        await Problem(await planner.PostAsJsonAsync($"/api/excel-ai/datasets/{id}/mapping", new { columns = new Dictionary<string, string?> { ["PO"] = "po_number" }, expectedVersion = 1 }),
            HttpStatusCode.Conflict, "not_ready_for_mapping");

        var audit = await Audit(f);
        Assert.Equal(5, audit.Count(a => a == "excel_ai.upload_rejected"));
    }

    [DockerFact]
    public async Task Session_and_daily_quotas_are_enforced()
    {
        var (f, _) = await TestAccess.NewFactory(Api, "U");
        await SetLimits(f, l => l with { MaxFilesPerSession = 1, DailyUploadsPerUser = 3, MaxFileMb = 1, SupervisorMaxFileMb = 1 });
        using var planner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f);
        var a = await NewSession(planner, "a");
        await Problem(await Init(planner, a, "big.csv", 1024 * 1024 + 1), HttpStatusCode.RequestEntityTooLarge, "file_too_large");
        await Json(await Init(planner, a, "one.csv", 10), HttpStatusCode.Created);
        await Problem(await Init(planner, a, "two.csv", 10), (HttpStatusCode)429, "session_file_limit");
        await Json(await Init(planner, await NewSession(planner, "b"), "two.csv", 10), HttpStatusCode.Created);
        await Json(await Init(planner, await NewSession(planner, "c"), "three.csv", 10), HttpStatusCode.Created);
        await Problem(await Init(planner, await NewSession(planner, "d"), "four.csv", 10), (HttpStatusCode)429, "daily_upload_limit");

        // A body larger than the limit is refused while it streams in.
        using var other = await TestAccess.ClientIn(Api, R.PlanningOfficer, f);
        var s = await NewSession(other);
        var init = await Json(await Init(other, s, "small.csv", 10), HttpStatusCode.Created);
        await Problem(await Put(other, init.GetProperty("upload").GetProperty("url").GetString()!, new byte[1024 * 1024 + 10], "text/csv"),
            HttpStatusCode.RequestEntityTooLarge, "file_too_large");
        Assert.Empty(FilesOf(f));
    }

    [DockerFact]
    public async Task Uploads_are_private_to_their_owner_and_company_and_expire()
    {
        var (f1, _) = await TestAccess.NewFactory(Api, "U");
        var (f2, _) = await TestAccess.NewFactory(Api, "U");
        using var owner = await TestAccess.ClientIn(Api, R.PlanningOfficer, f1);
        using var colleague = await TestAccess.ClientIn(Api, R.PlanningOfficer, f1);
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, f1);
        using var viewer = await TestAccess.ClientIn(Api, R.ManagementViewer, f1);
        using var foreign = await TestAccess.ClientIn(Api, R.FactoryAdmin, f2);

        var session = await NewSession(owner);
        var csv = Encoding.UTF8.GetBytes("PO No,Qty,Ex-Fty\nPO-1,100,25/12/2026\nPO-2,200,03/01/2027\n");
        var detail = await Upload(owner, session, "orders.csv", csv, "text/csv");
        var id = Id(detail);
        var url = $"/api/excel-ai/datasets/{id}";
        var mapBody = new { columns = new Dictionary<string, string?> { ["PO No"] = "po_number" }, expectedVersion = Version(detail) };

        // A colleague without "see every session" and anyone of another company: not found, whatever they try.
        foreach (var c in new[] { colleague, foreign })
        {
            await Problem(await c.GetAsync(url), HttpStatusCode.NotFound, "dataset_not_found");
            await Problem(await c.GetAsync($"/api/excel-ai/datasets?sessionId={session}"), HttpStatusCode.NotFound, "session_not_found");
            await Problem(await c.DeleteAsync(url), HttpStatusCode.NotFound, "dataset_not_found");
            await Problem(await c.PostAsJsonAsync($"{url}/mapping", mapBody), HttpStatusCode.NotFound, "dataset_not_found");
            await Problem(await c.PostAsync($"/api/excel-ai/uploads/{id}/complete", null), HttpStatusCode.NotFound, "dataset_not_found");
            await Problem(await Init(c, session, "mine.csv", 10), HttpStatusCode.NotFound, "session_not_found");
        }
        // The company's administrator can look (audited) but not change it.
        await Json(await admin.GetAsync(url), HttpStatusCode.OK);
        await Problem(await admin.PostAsJsonAsync($"{url}/mapping", mapBody), HttpStatusCode.Forbidden, "not_dataset_owner");
        await Problem(await admin.DeleteAsync(url), HttpStatusCode.Forbidden, "not_dataset_owner");
        // The Management Viewer is read-only: no upload at all.
        var viewerSession = await NewSession(viewer);
        await Problem(await Init(viewer, viewerSession, "v.csv", 10), HttpStatusCode.Forbidden, "permission_denied");
        // Guessed and malformed ids.
        await Problem(await owner.GetAsync($"/api/excel-ai/datasets/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "dataset_not_found");
        await Problem(await owner.GetAsync("/api/excel-ai/datasets/not-a-guid"), HttpStatusCode.NotFound, "dataset_not_found");

        // Deleting the session makes its files expire; the retention sweep removes them and says so.
        await Json(await owner.DeleteAsync($"/api/excel-ai/sessions/{session}"), HttpStatusCode.OK);
        Assert.Equal(2, FilesOf(f1).Length);
        await Rag.WithDb(Api, async db =>
        {
            using var scope = Api.Services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IExcelAiFileStore>();
            return await ExcelAiRetention.SweepAsync(db, store, NullLogger.Instance, DateTimeOffset.UtcNow.AddSeconds(1), 1000, default);
        });
        Assert.Empty(FilesOf(f1));
        var row = await Rag.WithDb(Api, db => db.ExcelAiDatasets.AsNoTracking().SingleAsync(d => d.Id == Guid.Parse(id)));
        Assert.Equal("DELETED", row.Status);
        var expired = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().SingleAsync(a => a.Action == "excel_ai.dataset_expired" && a.EntityId == id));
        Assert.Equal("system:excel-ai-retention", expired.ActorEmail);
        Assert.Contains("excel_ai.dataset_viewed", await Audit(f1));
    }
}
