using System.Net;
using System.Text.Json;
using BunonBrain.Application.Access;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Rag;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Document Controllers manage their own company's Knowledge documents (without
/// Ask), and each company's PDFs, pages, figures and scanned pages are counted
/// per month against limits that warn first and refuse only when enforced.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbKnowledgeUsageTests
{
    private readonly PostgresStack _stack;
    public DbKnowledgeUsageTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private static MultipartFormDataContent PdfForm(byte[] pdf, string fileName)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", fileName);
        form.Add(new StringContent("sop"), "source");
        return form;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpClient client, HttpRequestMessage req)
    {
        using var res = await client.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static Task<(HttpStatusCode Status, JsonElement Body)> UploadPdf(HttpClient client, string name, int pages = 2) =>
        Send(client, new HttpRequestMessage(HttpMethod.Post, "/api/rag/ingest-pdf")
        {
            Content = PdfForm(TestDocuments.Pdf(Enumerable.Range(1, pages).Select(p => new[] { $"{name} page {p}", "Change the needle every 8 hours." }).ToArray()), $"{name}.pdf"),
        });

    private static Task<(HttpStatusCode Status, JsonElement Body)> Get(HttpClient client, string url) =>
        Send(client, new HttpRequestMessage(HttpMethod.Get, url));

    private static Task<(HttpStatusCode Status, JsonElement Body)> PutLimits(HttpClient client, Guid factory, object body) =>
        Send(client, new HttpRequestMessage(HttpMethod.Put, $"/api/rag/usage/limits/{factory}") { Content = Rag.Json(body) });

    private static JsonElement Metric(JsonElement report, string key) =>
        report.GetProperty("metrics").EnumerateArray().Single(m => m.GetProperty("key").GetString() == key);

    private async Task SyncUntilSent(string docId)
    {
        for (var i = 0; i < 20; i++)
        {
            using var scope = Api.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BunonBrain.Infrastructure.Persistence.BunonBrainDbContext>();
            await scope.ServiceProvider.GetRequiredService<KnowledgeAskSync>().SyncDueAsync(db, default);
            if (await db.ManualDocuments.AsNoTracking().AnyAsync(d => d.Id == docId && d.AskStatus != KnowledgeAskStatus.Pending)) return;
        }
        throw new Xunit.Sdk.XunitException($"{docId} was never sent to the RAG service.");
    }

    [DockerFact]
    public async Task A_document_controller_manages_its_company_documents_and_sees_its_usage_but_cannot_ask()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KUA");
        var (other, _) = await TestAccess.NewFactory(Api, "KUB");
        using var controller = await TestAccess.ClientIn(Api, SystemRoles.DocumentController, mine);
        using var otherAdmin = await TestAccess.ClientIn(Api, SystemRoles.FactoryAdmin, other);
        using var manager = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, mine);
        using var platform = Rag.Client(Api, Roles.Admin);

        var (status, body) = await UploadPdf(controller, "Bundle SOP", pages: 2);
        Assert.Equal(HttpStatusCode.Created, status);
        var docId = body.GetProperty("documentId").GetString()!;
        Assert.Equal(mine, (await Rag.WithDb(Api, db => db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == docId))).FactoryId);

        // The Knowledge page's list, but not Ask itself.
        var (listStatus, list) = await Get(controller, "/api/rag/documents");
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Contains(list.EnumerateArray(), d => d.GetProperty("id").GetString() == docId);
        using (var ask = await controller.PostAsync("/api/ask", Rag.Json(new { query = "needle policy?" })))
            Assert.Equal(HttpStatusCode.Forbidden, ask.StatusCode);

        // Counted at upload from the text layer, then replaced by what Ask read (fake: 3 pages, 1 figure, 1 scan).
        var (_, usage) = await Get(controller, "/api/rag/usage");
        Assert.Equal((1, 2), (Metric(usage, "pdfs").GetProperty("used").GetInt32(), Metric(usage, "pages").GetProperty("used").GetInt32()));
        Assert.Equal(1, usage.GetProperty("pendingPdfs").GetInt32());
        Assert.False(usage.GetProperty("enforced").GetBoolean());
        await SyncUntilSent(docId);
        (_, usage) = await Get(controller, "/api/rag/usage");
        Assert.Equal((1, 3, 1, 1), (Metric(usage, "pdfs").GetProperty("used").GetInt32(), Metric(usage, "pages").GetProperty("used").GetInt32(),
            Metric(usage, "figures").GetProperty("used").GetInt32(), Metric(usage, "scannedPages").GetProperty("used").GetInt32()));
        Assert.Equal(0, usage.GetProperty("pendingPdfs").GetInt32());

        // Another company's usage is not found; without a manage permission it is refused.
        Assert.Equal(HttpStatusCode.NotFound, (await Get(otherAdmin, $"/api/rag/usage?factoryId={mine}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(manager, "/api/rag/usage")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(controller, "/api/rag/usage/companies")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Get(controller, "/api/rag/usage?month=2026-13")).Status);

        // Deleting the document keeps the month's count: delete and re-add can't reset it.
        using (var res = await controller.DeleteAsync($"/api/rag/documents/{docId}"))
            Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        (_, usage) = await Get(controller, "/api/rag/usage");
        Assert.Equal(1, Metric(usage, "pdfs").GetProperty("used").GetInt32());

        // The platform sees every company; with no company chosen, it must choose for one report.
        var (allStatus, all) = await Get(platform, "/api/rag/usage/companies");
        Assert.Equal(HttpStatusCode.OK, allStatus);
        var row = all.EnumerateArray().Single(r => r.GetProperty("factoryId").GetGuid() == mine);
        Assert.Equal(1, Metric(row, "pdfs").GetProperty("used").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await Get(platform, "/api/rag/usage")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Get(platform, $"/api/rag/usage?factoryId={mine}")).Status);
    }

    [DockerFact]
    public async Task Limits_warn_first_and_refuse_new_pdfs_only_when_enforced()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KUL");
        using var admin = await TestAccess.ClientIn(Api, SystemRoles.FactoryAdmin, mine);
        using var platform = Rag.Client(Api, Roles.Admin);

        // Only the platform sets limits, within range, for a company that exists.
        Assert.Equal(HttpStatusCode.Forbidden, (await PutLimits(admin, mine, new { maxPdfs = 100 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutLimits(platform, mine, new { maxPages = -1 })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await PutLimits(platform, Guid.NewGuid(), new { maxPdfs = 1 })).Status);
        var (setStatus, report) = await PutLimits(platform, mine, new { maxPdfs = 1, maxPages = 0 });
        Assert.Equal(HttpStatusCode.OK, setStatus);
        Assert.Equal((1, "ok"), (Metric(report, "pdfs").GetProperty("limit").GetInt32(), Metric(report, "pdfs").GetProperty("state").GetString()));
        Assert.Equal("unlimited", Metric(report, "pages").GetProperty("state").GetString());
        Assert.True(await Rag.WithDb(Api, db => db.AuditLog.AnyAsync(a => a.Action == "knowledge.limits.updated" && a.EntityId == mine.ToString())));

        // Warnings only: the first PDF reaches the limit, the second is still taken, with a warning.
        var (first, firstBody) = await UploadPdf(admin, "First");
        Assert.Equal(HttpStatusCode.Created, first);
        Assert.False(firstBody.TryGetProperty("usageWarnings", out _));
        var (second, secondBody) = await UploadPdf(admin, "Second");
        Assert.Equal(HttpStatusCode.Created, second);
        Assert.Contains("limit is reached", secondBody.GetProperty("usageWarnings")[0].GetString());

        // Enforced: the next PDF is refused and nothing is stored; text documents aren't counted.
        await PutLimits(platform, mine, new { maxPdfs = 1, enforce = true });
        var before = await Rag.WithDb(Api, db => db.ManualDocuments.CountAsync(d => d.FactoryId == mine));
        var (third, thirdBody) = await UploadPdf(admin, "Third");
        Assert.Equal(HttpStatusCode.TooManyRequests, third);
        Assert.Equal("usage_limit_reached", thirdBody.GetProperty("error").GetString());
        Assert.True(thirdBody.GetProperty("usage").GetProperty("uploadsBlocked").GetBoolean());
        Assert.Equal(before, await Rag.WithDb(Api, db => db.ManualDocuments.CountAsync(d => d.FactoryId == mine)));
        using (var text = await admin.PostAsync("/api/rag/ingest", Rag.Json(new { title = "Text SOP", source = "sop", content = "Steps." })))
            Assert.Equal(HttpStatusCode.Created, text.StatusCode);

        // Back to the default: no own limits, warnings only again.
        var (_, cleared) = await PutLimits(platform, mine, new { });
        Assert.Equal(50, Metric(cleared, "pdfs").GetProperty("limit").GetInt32());
        Assert.False(cleared.GetProperty("enforced").GetBoolean());
        Assert.Equal(HttpStatusCode.Created, (await UploadPdf(admin, "Fourth")).Status);
    }
}
