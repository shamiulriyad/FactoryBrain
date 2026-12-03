using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Infrastructure.Inbox;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// The email inbox on PostgreSQL with a fake IMAP reader: messages and their
/// document attachments are stored once (by UID and Message-ID), kept inside
/// their factory, turned into draft documents with the reader's own document
/// rights, and dismissed. The mailbox password is stored encrypted.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbInboxTests
{
    private readonly PostgresStack _stack;
    public DbInboxTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private sealed class FakeReader : IMailboxReader
    {
        public List<FetchedMessage> Messages { get; } = new();
        public long UidValidity { get; set; } = 7;
        public Task<MailboxFetch> FetchAsync(MailboxConnection c, long? afterUid, int max, CancellationToken ct) =>
            Task.FromResult(new MailboxFetch(UidValidity, Messages.Where(m => afterUid is null || m.Uid > afterUid).Take(max).ToList()));
        public Task<string?> TestAsync(MailboxConnection c, CancellationToken ct) => Task.FromResult(c.Password == "secret-app-password" ? null : "bad password");
    }

    private async Task<InboxSyncResult> Poll(Guid mailbox, FakeReader reader)
    {
        using var scope = Api.Services.CreateScope();
        var svc = ActivatorUtilities.CreateInstance<InboxService>(scope.ServiceProvider, (IMailboxReader)reader);
        return await svc.PollAsync(mailbox, default);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode expected)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"expected {(int)expected}, got {(int)r.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [DockerFact]
    public async Task Mail_is_stored_once_kept_in_its_factory_and_turned_into_draft_documents()
    {
        var (f1, _) = await TestAccess.NewFactory(Api, "I");
        var (f2, _) = await TestAccess.NewFactory(Api, "I");
        using var admin1 = await TestAccess.ClientIn(Api, R.FactoryAdmin, f1);
        using var merch1 = await TestAccess.ClientIn(Api, R.Merchandiser, f1);
        using var merch2 = await TestAccess.ClientIn(Api, R.Merchandiser, f2);

        // An administrator connects a mailbox; the password is stored encrypted and never returned.
        var box = await Json(await admin1.PostAsJsonAsync("/api/inbox/mailboxes", new
        {
            name = "Merchandising", host = "imap.example.com", port = 993, useSsl = true, username = "merch@factory.example", password = "secret-app-password",
        }), HttpStatusCode.Created);
        var boxId = Guid.Parse(box.GetProperty("id").GetString()!);
        Assert.False(box.TryGetProperty("password", out _));
        var stored = await Rag.WithDb(Api, db => db.InboxMailboxes.AsNoTracking().Where(m => m.Id == boxId).Select(m => m.PasswordProtected).SingleAsync());
        Assert.DoesNotContain("secret-app-password", Encoding.UTF8.GetString(stored));
        // Merchandisers read the inbox but don't manage mailboxes.
        Assert.Equal(HttpStatusCode.Forbidden, (await merch1.GetAsync("/api/inbox/mailboxes")).StatusCode);

        // Two messages arrive: a buyer PO with a document attachment (an executable alongside is dropped), and a plain note.
        var reader = new FakeReader();
        var subject = $"Purchase order {Guid.NewGuid():N}"[..30];
        reader.Messages.Add(new FetchedMessage(101, $"<{Guid.NewGuid():N}@buyer.example>", "orders@buyer.example", "Nordic Wear", "merch@factory.example", subject,
            DateTimeOffset.UtcNow.AddMinutes(-5), "Please find our purchase order attached.",
            new[] { new FetchedAttachment("PO-4500.txt", "text/plain", TestDocuments.Text("PURCHASE ORDER\nPO No: 4500\nBuyer: Nordic Wear\nQuantity: 1200")),
                    new FetchedAttachment("setup.exe", "application/octet-stream", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }) }));
        reader.Messages.Add(new FetchedMessage(102, $"<{Guid.NewGuid():N}@buyer.example>", "qa@buyer.example", "QA", "merch@factory.example", "Lunch on Friday",
            DateTimeOffset.UtcNow, "See you then.", Array.Empty<FetchedAttachment>()));
        var first = await Poll(boxId, reader);
        Assert.Equal((2, 2, 0), (first.Read, first.Stored, first.Duplicates));
        Assert.Null(first.Error);
        // Reading again stores nothing twice (by UID, and by Message-ID after the folder is rebuilt).
        Assert.Equal(0, (await Poll(boxId, reader)).Stored);
        reader.UidValidity = 8;
        var rebuilt = await Poll(boxId, reader);
        Assert.Equal((0, 2), (rebuilt.Stored, rebuilt.Duplicates));

        // The inbox lists the factory's messages; the PO is recognised as a purchase order.
        var list = await Json(await merch1.GetAsync("/api/inbox/messages?pageSize=100"), HttpStatusCode.OK);
        var po = list.GetProperty("items").EnumerateArray().Single(m => m.GetProperty("subject").GetString() == subject);
        Assert.Equal("merch.po", po.GetProperty("suggestedTypeCode").GetString());
        var poId = po.GetProperty("id").GetString()!;
        var detail = await Json(await merch1.GetAsync($"/api/inbox/messages/{poId}"), HttpStatusCode.OK);
        var attachment = Assert.Single(detail.GetProperty("attachments").EnumerateArray());
        Assert.Equal("PO-4500.txt", attachment.GetProperty("fileName").GetString());

        // Another factory sees none of it.
        Assert.Equal(HttpStatusCode.NotFound, (await merch2.GetAsync($"/api/inbox/messages/{poId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await merch2.GetAsync($"/api/inbox/attachments/{attachment.GetProperty("id").GetString()}")).StatusCode);
        var other = await Json(await merch2.GetAsync("/api/inbox/messages?pageSize=100"), HttpStatusCode.OK);
        Assert.DoesNotContain(other.GetProperty("items").EnumerateArray(), m => m.GetProperty("id").GetString() == poId);

        // The attachment becomes a draft buyer PO document with the file attached; the message is handled.
        var made = await Json(await merch1.PostAsJsonAsync($"/api/inbox/messages/{poId}/documents",
            new { attachmentId = attachment.GetProperty("id").GetString(), typeCode = "merch.po", allowAi = false }), HttpStatusCode.OK);
        Assert.Equal("DOCUMENT_CREATED", made.GetProperty("message").GetProperty("status").GetString());
        var docId = Guid.Parse(made.GetProperty("attachments")[0].GetProperty("documentId").GetString()!);
        await Rag.WithDb(Api, async db =>
        {
            var doc = await db.FactoryDocuments.AsNoTracking().SingleAsync(d => d.Id == docId);
            Assert.Equal(("merch.po", "DRAFT", f1), (doc.TypeCode, doc.Status, doc.FactoryId));
            Assert.True(await db.FactoryDocumentFiles.AnyAsync(x => x.DocumentId == docId));
            Assert.True(await db.AuditLog.AnyAsync(a => a.EntityId == poId && a.Action == "inbox.document_created" && a.FactoryId == f1));
            return 0;
        });
        Assert.Equal(HttpStatusCode.Conflict, (await merch1.PostAsJsonAsync($"/api/inbox/messages/{poId}/documents",
            new { attachmentId = attachment.GetProperty("id").GetString(), typeCode = "merch.po" })).StatusCode);
        // Document rights still apply: a merchandiser can't make a store document from the mail.
        var note = list.GetProperty("items").EnumerateArray().Single(m => m.GetProperty("subject").GetString() == "Lunch on Friday").GetProperty("id").GetString();
        Assert.True((await merch1.PostAsJsonAsync($"/api/inbox/messages/{note}/documents", new { typeCode = "store.grn" })).StatusCode
            is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

        // The note is dismissed.
        var dismissed = await Json(await merch1.PostAsync($"/api/inbox/messages/{note}/dismiss", null), HttpStatusCode.OK);
        Assert.Equal("DISMISSED", dismissed.GetProperty("message").GetProperty("status").GetString());
    }

    [Fact]
    public void A_message_is_matched_to_the_document_type_its_words_name()
    {
        Assert.Equal("merch.po", InboxText.SuggestType("New purchase order", new[] { "po.pdf" }, "Please confirm the PO no 4500."));
        Assert.Equal("procurement.pi", InboxText.SuggestType("Proforma invoice for your PO", new[] { "PI-77.pdf" }, null));
        Assert.Equal("commercial.export_lc", InboxText.SuggestType("Export LC opened", new[] { "lc.pdf" }, "letter of credit no 123"));
        Assert.Null(InboxText.SuggestType("Lunch on Friday", Array.Empty<string>(), "See you then."));
        Assert.Equal("Hello world", InboxText.FromHtml("<html><style>p{}</style><p>Hello&nbsp;<b>world</b></p></html>"));
    }

    [DockerFact]
    public async Task An_ai_reply_draft_is_made_for_a_person_to_edit_and_nothing_is_sent()
    {
        // The host with a (fake) AI provider configured.
        var api = _stack.Mocked;
        var (f1, _) = await TestAccess.NewFactory(api, "R");
        var (f2, _) = await TestAccess.NewFactory(api, "R");
        using var admin = await TestAccess.ClientIn(api, R.FactoryAdmin, f1);
        using var merch = await TestAccess.ClientIn(api, R.Merchandiser, f1);
        using var other = await TestAccess.ClientIn(api, R.Merchandiser, f2);

        var box = await Json(await admin.PostAsJsonAsync("/api/inbox/mailboxes", new
        {
            name = "Merchandising", host = "imap.example.com", port = 993, useSsl = true, username = "merch@factory.example", password = "secret-app-password",
        }), HttpStatusCode.Created);
        var boxId = Guid.Parse(box.GetProperty("id").GetString()!);
        var reader = new FakeReader();
        reader.Messages.Add(new FetchedMessage(201, $"<{Guid.NewGuid():N}@buyer.example>", "orders@buyer.example", "Nordic Wear", "merch@factory.example",
            "Purchase order 4500", DateTimeOffset.UtcNow, "Please confirm the delivery date for PO 4500.", Array.Empty<FetchedAttachment>()));
        using (var scope = api.Services.CreateScope())
            await ActivatorUtilities.CreateInstance<InboxService>(scope.ServiceProvider, (IMailboxReader)reader).PollAsync(boxId, default);
        var list = await Json(await merch.GetAsync($"/api/inbox/messages?factoryId={f1}"), HttpStatusCode.OK);
        var id = list.GetProperty("items")[0].GetProperty("id").GetString()!;
        var chatsBefore = api.Http.Handled.Count(c => c.Uri.AbsolutePath == "/v1/chat/completions");

        // The draft: subject, body with placeholders, a checklist that starts with filling them, addressed to the sender.
        var draft = await Json(await merch.PostAsJsonAsync($"/api/inbox/messages/{id}/reply-draft", new { language = "ENGLISH", instructions = "Ask for two days" }), HttpStatusCode.OK);
        Assert.Equal("orders@buyer.example", draft.GetProperty("to").GetString());
        Assert.Contains("[needs input: date]", draft.GetProperty("body").GetString());
        Assert.StartsWith("Fill every [needs input", draft.GetProperty("checkBeforeSending")[0].GetString());
        Assert.True(draft.GetProperty("aiGenerated").GetBoolean());
        Assert.Equal(chatsBefore + 1, api.Http.Handled.Count(c => c.Uri.AbsolutePath == "/v1/chat/completions"));

        // The prompt carried the email and the instructions, and the rules against inventing facts.
        var prompt = api.Http.Handled.Last(c => c.Uri.AbsolutePath == "/v1/chat/completions").Body;
        Assert.Contains("Please confirm the delivery date for PO 4500.", prompt);
        Assert.Contains("Ask for two days", prompt);
        Assert.Contains("Never invent prices", prompt);

        // Nothing is stored on the message; an audit entry says a draft was made (without its text).
        var audit = await Rag.WithDb(api, db => db.AuditLog.AsNoTracking().Where(a => a.Action == "inbox.reply_drafted" && a.EntityId == id).ToListAsync());
        Assert.Single(audit);
        Assert.DoesNotContain("Dear Nordic Wear", audit[0].Reason ?? "");

        // Another factory's reader can't draft it; a bad language is refused.
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/inbox/messages/{id}/reply-draft", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await merch.PostAsJsonAsync($"/api/inbox/messages/{id}/reply-draft", new { language = "FRENCH" })).StatusCode);
    }

    [DockerFact]
    public async Task Without_an_ai_provider_the_reply_draft_says_so()
    {
        var (f, _) = await TestAccess.NewFactory(Api, "N");
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, f);
        var box = await Json(await admin.PostAsJsonAsync("/api/inbox/mailboxes", new
        {
            name = "Commercial", host = "imap.example.com", port = 993, useSsl = true, username = "com@factory.example", password = "secret-app-password",
        }), HttpStatusCode.Created);
        var reader = new FakeReader();
        reader.Messages.Add(new FetchedMessage(301, $"<{Guid.NewGuid():N}@bank.example>", "lc@bank.example", "Bank", "com@factory.example", "LC advice",
            DateTimeOffset.UtcNow, "Your LC is advised.", Array.Empty<FetchedAttachment>()));
        await Poll(Guid.Parse(box.GetProperty("id").GetString()!), reader);
        var id = (await Json(await admin.GetAsync($"/api/inbox/messages?factoryId={f}"), HttpStatusCode.OK)).GetProperty("items")[0].GetProperty("id").GetString()!;
        var r = await Json(await admin.PostAsJsonAsync($"/api/inbox/messages/{id}/reply-draft", new { }), HttpStatusCode.BadRequest);
        Assert.Equal("provider_not_configured", r.GetProperty("code").GetString());
    }
}
