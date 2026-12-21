using System.Net;
using System.Text.Json;
using BunonBrain.Application.Access;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Rag;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Each company has its own store in the Python RAG service (faked at
/// <see cref="DbApiFactory.FakeRagHost"/>) and BunonBrain's shared library is
/// one more store. A company's questions search its own store plus the shared
/// library, never another company's. Knowledge page documents are copied to the
/// right store by <see cref="KnowledgeAskSync"/>.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbKnowledgeCompanyStoresTests
{
    private readonly PostgresStack _stack;
    public DbKnowledgeCompanyStoresTests(PostgresStack stack) { _stack = stack; }

    private DbApiFactory Api => _stack.Local;
    private static string Shared => DbApiFactory.FakeRagCollection;
    private static string Store(Guid factory) => $"{DbApiFactory.FakeRagCollection}_{factory:N}";

    private async Task<(string Status, JsonElement Body)> AskAs(HttpClient client, object body)
    {
        using var res = await client.PostAsync("/api/ask", Rag.Json(body));
        var text = await res.Content.ReadAsStringAsync();
        return (((int)res.StatusCode).ToString(), text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private (string Collection, string[] Extra) ScopeOf(string question) =>
        Api.RagQueryScopes.Where(q => q.Question == question).Select(q => (q.Collection, q.Extra)).Last();

    private async Task<string> Ingest(HttpClient admin, string title, Guid? factoryId, string content = "Check the needle guard, then re-time the hook before restarting.")
    {
        using var res = await admin.PostAsync("/api/rag/ingest", Rag.Json(new { title, source = "sop", tags = new[] { "test" }, content, factoryId }));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("documentId").GetString()!;
    }

    /// <summary>Runs sync passes until <paramref name="docId"/> has been tried (other tests' documents may be queued first).</summary>
    private async Task<ManualDocument> SyncUntilTried(string docId)
    {
        for (var i = 0; i < 20; i++)
        {
            using var scope = Api.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BunonBrain.Infrastructure.Persistence.BunonBrainDbContext>();
            await scope.ServiceProvider.GetRequiredService<KnowledgeAskSync>().SyncDueAsync(db, default);
            var doc = await db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == docId);
            if (doc.AskStatus != KnowledgeAskStatus.Pending) return doc;
        }
        throw new Xunit.Sdk.XunitException($"{docId} was never sent to the RAG service.");
    }

    [DockerFact]
    public async Task A_company_question_searches_its_own_store_and_the_shared_library()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "KS");
        using var manager = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, factory);

        var question = "needle keeps breaking " + Guid.NewGuid().ToString("N")[..6];
        var (status, answer) = await AskAs(manager, new { query = question });

        Assert.Equal("200", status);
        Assert.Equal("live", answer.GetProperty("mode").GetString());
        var (collection, extra) = ScopeOf(question);
        Assert.Equal(Store(factory), collection);
        Assert.Equal(new[] { Shared }, extra);
    }

    [DockerFact]
    public async Task Nobody_can_ask_in_another_company_store()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KM");
        var (other, _) = await TestAccess.NewFactory(Api, "KO");
        using var manager = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, mine);

        var question = "other company's SOP " + Guid.NewGuid().ToString("N")[..6];
        var (status, body) = await AskAs(manager, new { query = question, factoryId = other });

        Assert.Equal("404", status);
        Assert.Equal("factory_not_found", body.GetProperty("error").GetString());
        Assert.DoesNotContain(Api.RagQueryScopes, q => q.Question == question);
    }

    [DockerFact]
    public async Task A_platform_administrator_asks_the_shared_library_or_the_company_they_choose()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "KP");
        using var admin = Rag.Client(Api, Roles.Admin);

        var plain = "shared only " + Guid.NewGuid().ToString("N")[..6];
        Assert.Equal("200", (await AskAs(admin, new { query = plain })).Status);
        Assert.Equal((Shared, Array.Empty<string>()), ScopeOf(plain));

        var chosen = "chosen company " + Guid.NewGuid().ToString("N")[..6];
        Assert.Equal("200", (await AskAs(admin, new { query = chosen, factoryId = factory })).Status);
        var (collection, extra) = ScopeOf(chosen);
        Assert.Equal(Store(factory), collection);
        Assert.Equal(new[] { Shared }, extra);
    }

    [DockerFact]
    public async Task A_company_document_is_listed_and_sent_only_for_that_company()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KD");
        var (other, _) = await TestAccess.NewFactory(Api, "KE");
        using var admin = Rag.Client(Api, Roles.Admin);
        var tag = Guid.NewGuid().ToString("N")[..6];

        var companyDoc = await Ingest(admin, $"Company SOP {tag}", mine);
        var sharedDoc = await Ingest(admin, $"Library SOP {tag}", null);

        // Listing: the company sees its own document and the library; another company only the library.
        async Task<List<JsonElement>> ListAs(HttpClient c)
        {
            var json = JsonDocument.Parse(await c.GetStringAsync("/api/rag/documents")).RootElement;
            return json.EnumerateArray().Where(d => d.GetProperty("title").GetString()!.EndsWith(tag)).Select(d => d.Clone()).ToList();
        }
        using var mineClient = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, mine);
        using var otherClient = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, other);
        var seenByMine = await ListAs(mineClient);
        var seenByOther = await ListAs(otherClient);
        Assert.Equal(new[] { companyDoc, sharedDoc }.OrderBy(x => x), seenByMine.Select(d => d.GetProperty("id").GetString()).OrderBy(x => x));
        Assert.Equal(new[] { sharedDoc }, seenByOther.Select(d => d.GetProperty("id").GetString()));
        var listed = seenByMine.Single(d => d.GetProperty("id").GetString() == companyDoc);
        Assert.Equal(mine, listed.GetProperty("factoryId").GetGuid());
        Assert.Equal("pending", listed.GetProperty("askStatus").GetString());

        // Copy to the RAG service: the company's store, the library's store.
        var synced = await SyncUntilTried(companyDoc);
        Assert.Equal(KnowledgeAskStatus.Synced, synced.AskStatus);
        Assert.Equal(3, synced.AskChunks);
        Assert.NotNull(synced.AskSyncedAt);
        var sent = Api.RagDocuments.Last(d => d.DocumentId == companyDoc);
        Assert.Equal(Store(mine), sent.Collection);
        Assert.Equal($"Company SOP {tag}", sent.Title);
        Assert.Contains("re-time the hook", sent.Text);
        Assert.False(sent.Shared);

        await SyncUntilTried(sharedDoc);
        var sentShared = Api.RagDocuments.Last(d => d.DocumentId == sharedDoc);
        Assert.Equal(Shared, sentShared.Collection);
        Assert.True(sentShared.Shared);
        Assert.DoesNotContain(Api.RagDocuments, d => d.DocumentId == companyDoc && d.Collection != Store(mine));
    }

    private static MultipartFormDataContent PdfForm(byte[] pdf, string fileName, string? title, Guid? factoryId)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", fileName);
        if (title is not null) form.Add(new StringContent(title), "title");
        form.Add(new StringContent("sop"), "source");
        form.Add(new StringContent("needles, qc"), "tags");
        if (factoryId is { } id) form.Add(new StringContent(id.ToString()), "factoryId");
        return form;
    }

    [DockerFact]
    public async Task A_pdf_is_sent_whole_to_its_company_store_and_its_chart_is_shown_only_to_that_company()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KPF");
        var (other, _) = await TestAccess.NewFactory(Api, "KPO");
        var tag = Guid.NewGuid().ToString("N")[..8];
        using var admin = Rag.Client(Api, Roles.Admin);

        var pdf = TestDocuments.Pdf(new[] { $"Needle policy {tag}", "Change the needle every 8 hours." }, new[] { "Defect chart" });
        using var res = await admin.PostAsync("/api/rag/ingest-pdf", PdfForm(pdf, $"QC report {tag}.pdf", title: null, mine));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var docId = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("documentId").GetString()!;

        // Kept here, with the PDF's text layer as its body; listed as a PDF waiting for Ask.
        var row = await Rag.WithDb(Api, db => db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == docId));
        Assert.Equal($"QC report {tag}.pdf", row.FileName);
        Assert.Equal($"QC report {tag}", row.TitleEn);
        Assert.Equal(pdf.LongLength, row.FileBytes);
        Assert.Contains("every 8 hours", row.BodyEn);
        Assert.True(File.Exists(Path.Combine(Api.KnowledgeStoragePath, row.FileKey!)));
        Assert.Equal(mine, row.FactoryId);

        // The sync sends the PDF itself (not its text) to the company's store, replacing any earlier copy.
        var synced = await SyncUntilTried(docId);
        Assert.Equal(KnowledgeAskStatus.Synced, synced.AskStatus);
        Assert.Equal((7, 2, 1, 1), (synced.AskChunks, synced.AskTables, synced.AskFigures, synced.AskScannedPages));
        var sent = Api.RagPdfs.Last(d => d.DocumentId == docId);
        Assert.Equal((Store(mine), $"QC report {tag}.pdf", true, false, true), (sent.Collection, sent.FileName, sent.Replace, sent.Shared, sent.IsPdf));
        Assert.DoesNotContain(Api.RagDocuments, d => d.DocumentId == docId);

        var listed = JsonDocument.Parse(await admin.GetStringAsync("/api/rag/documents")).RootElement
            .EnumerateArray().Single(d => d.GetProperty("id").GetString() == docId);
        Assert.Equal($"QC report {tag}.pdf", listed.GetProperty("fileName").GetString());
        Assert.Equal(2, listed.GetProperty("askTables").GetInt32());
        Assert.Equal(1, listed.GetProperty("askFigures").GetInt32());

        // An answer read from the chart links its picture, in the store it came from.
        using var mineClient = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, mine);
        var (status, body) = await AskAs(mineClient, new { query = $"{DbApiFactory.RagChartMarker} which month {tag}?" });
        Assert.Equal("200", status);
        var citation = body.GetProperty("citations")[0];
        Assert.Equal("chart", citation.GetProperty("kind").GetString());
        Assert.EndsWith("· chart", citation.GetProperty("title").GetString());
        var imageUrl = citation.GetProperty("imageUrl").GetString()!;
        Assert.Equal($"/api/ask/images/{mine:N}/{DbApiFactory.FakeRagAsset}", imageUrl);

        using (var img = await mineClient.GetAsync(imageUrl))
        {
            Assert.Equal(HttpStatusCode.OK, img.StatusCode);
            Assert.Equal("image/jpeg", img.Content.Headers.ContentType?.MediaType);
            Assert.Equal(DbApiFactory.FakeRagJpeg, await img.Content.ReadAsByteArrayAsync());
        }
        // Another company never gets it, not even a sign that the store exists.
        using var otherClient = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, other);
        using (var img = await otherClient.GetAsync(imageUrl))
            Assert.Equal(HttpStatusCode.NotFound, img.StatusCode);
        // The shared library's pictures are for everyone who can ask; a bad id or store is just not found.
        using (var img = await otherClient.GetAsync($"/api/ask/images/shared/{DbApiFactory.FakeRagAsset}"))
            Assert.Equal(HttpStatusCode.OK, img.StatusCode);
        foreach (var bad in new[] { $"/api/ask/images/shared/{new string('0', 32)}", "/api/ask/images/shared/..%2F..%2Fetc", $"/api/ask/images/kb/{DbApiFactory.FakeRagAsset}" })
        {
            using var img = await mineClient.GetAsync(bad);
            Assert.Equal(HttpStatusCode.NotFound, img.StatusCode);
        }
    }

    [DockerFact]
    public async Task A_scanned_pdf_is_accepted_and_bad_uploads_are_refused()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KPS");
        using var admin = Rag.Client(Api, Roles.Admin);

        // No text layer: still accepted, because the RAG service reads its pages with a vision model.
        using (var res = await admin.PostAsync("/api/rag/ingest-pdf", PdfForm(TestDocuments.ScannedPdf(), "scan.pdf", "Scanned SOP", mine)))
        {
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            var id = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("documentId").GetString()!;
            var row = await Rag.WithDb(Api, db => db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == id));
            Assert.Contains("scanned PDF", row.BodyEn);
        }

        using (var res = await admin.PostAsync("/api/rag/ingest-pdf", PdfForm(TestDocuments.Text("not a pdf"), "fake.pdf", "Fake", mine)))
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        using (var res = await admin.PostAsync("/api/rag/ingest-pdf", PdfForm(TestDocuments.Pdf(new[] { "x" }), "notes.txt", "Notes", mine)))
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        // Adding to the library stays with whoever may manage knowledge.
        using var manager = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, mine);
        using (var res = await manager.PostAsync("/api/rag/ingest-pdf", PdfForm(TestDocuments.Pdf(new[] { "x" }), "a.pdf", "A", mine)))
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [DockerFact]
    public async Task A_document_the_service_cannot_take_is_marked_failed_and_retried_later_not_at_once()
    {
        using var admin = Rag.Client(Api, Roles.Admin);
        var docId = await Ingest(admin, $"{DbApiFactory.RagUploadFailureMarker} SOP {Guid.NewGuid():N}", null);

        var failed = await SyncUntilTried(docId);
        Assert.Equal(KnowledgeAskStatus.Failed, failed.AskStatus);
        Assert.Equal(1, failed.AskAttempts);
        Assert.Contains("out of credits", failed.AskError);
        Assert.True(failed.AskNextAttemptAt > DateTime.UtcNow);

        // Not due yet: the next pass leaves it alone.
        using (var scope = Api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BunonBrain.Infrastructure.Persistence.BunonBrainDbContext>();
            await scope.ServiceProvider.GetRequiredService<KnowledgeAskSync>().SyncDueAsync(db, default);
            Assert.Equal(1, (await db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == docId)).AskAttempts);
        }

        // The list says why it isn't in Ask yet.
        var list = JsonDocument.Parse(await admin.GetStringAsync("/api/rag/documents")).RootElement;
        var row = list.EnumerateArray().Single(d => d.GetProperty("id").GetString() == docId);
        Assert.Equal("failed", row.GetProperty("askStatus").GetString());
        Assert.Contains("out of credits", row.GetProperty("askError").GetString());
    }

    [DockerFact]
    public async Task A_factory_admin_adds_and_removes_only_their_own_company_documents()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KCA");
        var (other, _) = await TestAccess.NewFactory(Api, "KCB");
        var tag = Guid.NewGuid().ToString("N")[..8];
        using var admin = await TestAccess.ClientIn(Api, SystemRoles.FactoryAdmin, mine);
        using var otherAdmin = await TestAccess.ClientIn(Api, SystemRoles.FactoryAdmin, other);
        using var manager = await TestAccess.ClientIn(Api, SystemRoles.FactoryManager, mine);
        using var platform = Rag.Client(Api, Roles.Admin);

        // A Factory Admin's document always goes to their own company, never the shared library.
        var text = await Ingest(admin, $"Line SOP {tag}", factoryId: null);
        Assert.Equal(mine, (await Rag.WithDb(Api, db => db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == text))).FactoryId);
        using (var res = await admin.PostAsync("/api/rag/ingest", Rag.Json(new { title = $"Not mine {tag}", source = "sop", content = "x", factoryId = other })))
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        using (var res = await manager.PostAsync("/api/rag/ingest", Rag.Json(new { title = $"No right {tag}", source = "sop", content = "x" })))
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        var pdf = TestDocuments.Pdf(new[] { $"Needle policy {tag}", "Change the needle every 8 hours." });
        string pdfId;
        using (var res = await admin.PostAsync("/api/rag/ingest-pdf", PdfForm(pdf, $"Policy {tag}.pdf", title: null, factoryId: null)))
        {
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            pdfId = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("documentId").GetString()!;
        }
        var pdfRow = await Rag.WithDb(Api, db => db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == pdfId));
        Assert.Equal(mine, pdfRow.FactoryId);
        var sharedDoc = await Ingest(platform, $"Library page {tag}", factoryId: null);

        // Deleting: another company's document isn't even found; the shared library is the platform's.
        using (var res = await otherAdmin.DeleteAsync($"/api/rag/documents/{pdfId}"))
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        using (var res = await manager.DeleteAsync($"/api/rag/documents/{pdfId}"))
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        using (var res = await admin.DeleteAsync($"/api/rag/documents/{sharedDoc}"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Contains("shared_library", await res.Content.ReadAsStringAsync());
        }
        Assert.DoesNotContain(Api.RagDeletes, d => d.DocumentId == pdfId || d.DocumentId == sharedDoc);

        // Their own PDF: Ask's copy, the row with its chunks, and the file all go; the audit log keeps who.
        using (var res = await admin.DeleteAsync($"/api/rag/documents/{pdfId}"))
            Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Contains((Store(mine), pdfId, false), Api.RagDeletes);
        await Rag.WithDb(Api, async db =>
        {
            Assert.False(await db.ManualDocuments.AnyAsync(d => d.Id == pdfId));
            Assert.False(await db.DocumentChunks.AnyAsync(c => c.DocumentId == pdfId));
            var audit = await db.AuditLog.AsNoTracking().SingleAsync(a => a.Action == "knowledge.document.deleted" && a.EntityId == pdfId);
            Assert.Equal(mine, audit.FactoryId);
            Assert.Contains($"Policy {tag}", audit.Reason);
            return true;
        });
        Assert.False(File.Exists(Path.Combine(Api.KnowledgeStoragePath, pdfRow.FileKey!)));
        using (var res = await admin.DeleteAsync($"/api/rag/documents/{pdfId}"))
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);

        // The platform removes a shared document, and every company's cached answers go with it.
        using (var res = await platform.DeleteAsync($"/api/rag/documents/{sharedDoc}"))
            Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Contains((Shared, sharedDoc, true), Api.RagDeletes);
        // ...and any company's document too.
        using (var res = await platform.DeleteAsync($"/api/rag/documents/{text}"))
            Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Contains((Store(mine), text, false), Api.RagDeletes);
    }

    [DockerFact]
    public async Task Nothing_is_deleted_while_asks_copy_cannot_be_removed()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KCD");
        using var admin = await TestAccess.ClientIn(Api, SystemRoles.FactoryAdmin, mine);
        var docId = await Ingest(admin, $"Kept SOP {Guid.NewGuid():N}", factoryId: null);
        Api.RagDeleteFailing = true;
        try
        {
            using var res = await admin.DeleteAsync($"/api/rag/documents/{docId}");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
            Assert.Contains("rag_unavailable", await res.Content.ReadAsStringAsync());
        }
        finally
        {
            Api.RagDeleteFailing = false;
        }
        Assert.True(await Rag.WithDb(Api, db => db.ManualDocuments.AnyAsync(d => d.Id == docId)));
    }

    [DockerFact]
    public async Task A_document_deleted_while_it_is_copied_to_ask_does_not_stay_in_ask()
    {
        var (mine, _) = await TestAccess.NewFactory(Api, "KCR");
        using var admin = await TestAccess.ClientIn(Api, SystemRoles.FactoryAdmin, mine);
        var docId = await Ingest(admin, $"Racing SOP {Guid.NewGuid():N}", factoryId: null);
        // The row disappears while the RAG service is still taking the upload.
        Api.OnRagDocumentUpload = id =>
        {
            if (id != docId) return;
            using var scope = Api.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<BunonBrain.Infrastructure.Persistence.BunonBrainDbContext>()
                .Database.ExecuteSqlRaw("DELETE FROM manual_documents WHERE \"Id\" = {0}", id);
        };
        try
        {
            for (var i = 0; i < 20 && !Api.RagDocuments.Any(d => d.DocumentId == docId); i++)
            {
                using var scope = Api.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<BunonBrain.Infrastructure.Persistence.BunonBrainDbContext>();
                await scope.ServiceProvider.GetRequiredService<KnowledgeAskSync>().SyncDueAsync(db, default);
            }
        }
        finally
        {
            Api.OnRagDocumentUpload = null;
        }
        Assert.Contains(Api.RagDocuments, d => d.DocumentId == docId);
        Assert.Contains((Store(mine), docId, false), Api.RagDeletes);
    }

    [DockerFact]
    public async Task Only_a_platform_administrator_can_add_to_the_shared_library()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "KL");
        await Rag.WithDb(Api, async db =>
        {
            AccessContext Person(params Guid[] factories) =>
                new(Guid.NewGuid(), "p@tests.local", new[] { SystemRoles.FactoryManager }, new[] { Permissions.KnowledgeView }, factories, Array.Empty<string>());

            // One company: that company, for questions and documents alike.
            Assert.Equal(factory, await KnowledgeScope.ResolveAsync(db, Person(factory), null, forDocument: true, default));
            // No company: a question reads the shared library only, a document has nowhere to go.
            Assert.Null(await KnowledgeScope.ResolveAsync(db, Person(), null, forDocument: false, default));
            var none = await Assert.ThrowsAsync<KnowledgeScopeException>(() => KnowledgeScope.ResolveAsync(db, Person(), null, forDocument: true, default));
            Assert.Equal("factory_required", none.Code);
            // Several companies: must choose.
            var (second, _) = await TestAccess.NewFactory(Api, "KM2");
            var several = await Assert.ThrowsAsync<KnowledgeScopeException>(() => KnowledgeScope.ResolveAsync(db, Person(factory, second), null, forDocument: false, default));
            Assert.Equal(400, several.Status);
            // A company that doesn't exist, even for a platform administrator.
            var admin = new AccessContext(Guid.NewGuid(), "a@tests.local", new[] { SystemRoles.SuperAdmin }, Array.Empty<string>(), Array.Empty<Guid>(), Array.Empty<string>());
            Assert.Null(await KnowledgeScope.ResolveAsync(db, admin, null, forDocument: true, default));
            var missing = await Assert.ThrowsAsync<KnowledgeScopeException>(() => KnowledgeScope.ResolveAsync(db, admin, Guid.NewGuid(), forDocument: true, default));
            Assert.Equal(404, missing.Status);
            return true;
        });
    }

    [DockerFact]
    public async Task The_migration_renames_reference_documents_that_still_say_demo()
    {
        var id = $"demo-old-wording-{Guid.NewGuid():N}";
        await Rag.WithDb(Api, async db =>
        {
            db.ManualDocuments.Add(new ManualDocument
            {
                Id = id, TitleEn = "Demo · Needle-breakage SOP (lockstitch machines)", TitleBn = "",
                BodyEn = "# Needle-breakage SOP (DEMO, not a vendor manual)\n\nThis demo SOP lists causes.\n\n## AQL (DEMO)\nTags: demo, sewing.",
                BodyBn = "", Tags = new() { "demo", "sewing" }, IsDemo = true,
                Chunks = { new DocumentChunk { Id = id + "::chunk-1", Title = "Demo · Needle-breakage SOP (lockstitch machines)", Text = "This demo SOP lists causes.", Tags = new() { "demo" } } },
            });
            await db.SaveChangesAsync();
            // The data step of the real migration, run again against this old row.
            var sql = new BunonBrain.Infrastructure.Migrations.AddKnowledgeCompanyStores().UpOperations
                .OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Single().Sql;
            await db.Database.ExecuteSqlRawAsync(sql);
            return true;
        });

        var (doc, chunk) = await Rag.WithDb(Api, async db => (
            await db.ManualDocuments.AsNoTracking().FirstAsync(d => d.Id == id),
            await db.Set<DocumentChunk>().AsNoTracking().FirstAsync(c => c.DocumentId == id)));
        Assert.Equal("Needle-breakage SOP (lockstitch machines)", doc.TitleEn);
        Assert.Equal("# Needle-breakage SOP (BunonBrain reference, not a vendor manual)\n\nThis reference SOP lists causes.\n\n## AQL (BunonBrain reference)\nTags: reference, sewing.", doc.BodyEn);
        Assert.Equal(new[] { "reference", "sewing" }, doc.Tags);
        Assert.Equal("Needle-breakage SOP (lockstitch machines)", chunk.Title);
        Assert.Equal("This reference SOP lists causes.", chunk.Text);
        Assert.Equal(new[] { "reference" }, chunk.Tags);
        Assert.Equal(KnowledgeAskStatus.Pending, doc.AskStatus);

        await Rag.WithDb(Api, db => db.ManualDocuments.Where(d => d.Id == id).ExecuteDeleteAsync());
    }

    [Fact]
    public void Retries_back_off_to_an_hour_and_a_refused_document_waits_a_week()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), KnowledgeAskSync.RetryDelay(null, 1));
        Assert.Equal(TimeSpan.FromMinutes(4), KnowledgeAskSync.RetryDelay(503, 3));
        Assert.Equal(TimeSpan.FromMinutes(60), KnowledgeAskSync.RetryDelay(503, 12));
        Assert.Equal(TimeSpan.FromDays(7), KnowledgeAskSync.RetryDelay(413, 1));
    }
}
