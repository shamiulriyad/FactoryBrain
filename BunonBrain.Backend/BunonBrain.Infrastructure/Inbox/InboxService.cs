using BunonBrain.Application.History;
using System.Security.Cryptography;
using BunonBrain.Application.Abstractions;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Documents;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BunonBrain.Infrastructure.Inbox;

/// <summary>
/// Factory mailboxes read over IMAP and the messages read from them. Mail is
/// only read: nothing is sent, marked, moved or deleted on the server. A
/// person turns an attachment into a draft document through the document
/// engine, with their own document rights, or dismisses the message.
/// Everything is limited to the caller's factories (404 outside them).
/// </summary>
public sealed class InboxService : IInboxService
{
    public const string StatusNew = "NEW";
    public const string StatusDocument = "DOCUMENT_CREATED";
    public const string StatusDismissed = "DISMISSED";

    private readonly BunonBrainDbContext _db;
    private readonly IMailboxReader _reader;
    private readonly AiSecretProtector _secrets;
    private readonly DocumentFileStore _files;
    private readonly DocumentOptions _docOptions;
    private readonly IDocumentService _documents;
    private readonly InboxOptions _options;
    private readonly DocumentAiClient _ai;
    private readonly ILogger<InboxService> _log;

    public InboxService(BunonBrainDbContext db, IMailboxReader reader, AiSecretProtector secrets, DocumentFileStore files, DocumentOptions docOptions,
        IDocumentService documents, InboxOptions options, DocumentAiClient ai, ILogger<InboxService> log)
    {
        _db = db; _reader = reader; _secrets = secrets; _files = files; _docOptions = docOptions; _documents = documents; _options = options; _ai = ai; _log = log;
    }

    private static string Purpose(Guid mailboxId) => $"inbox-mailbox:{mailboxId:N}";

    private static bool Reaches(AccessContext c, Guid factoryId) => c.CanAccessFactory(factoryId);

    private IQueryable<InboxMessage> Visible(AccessContext c, Guid? factoryId)
    {
        var q = _db.InboxMessages.AsNoTracking();
        if (factoryId is { } f) q = q.Where(m => m.FactoryId == f);
        if (c.IsPlatform) return q;
        var ids = c.FactoryIds.ToList();
        return q.Where(m => ids.Contains(m.FactoryId));
    }

    private static AuditLogEntry Audit(AccessContext? c, string action, string entityType, Guid id, string? from, string? to, string reason, string? traceId, Guid factoryId) => new()
    {
        OccurredAt = DateTime.UtcNow, ActorUserId = c?.UserId, ActorEmail = c?.Email ?? "system:inbox", ActorRole = c?.PrimaryRole ?? "System",
        Action = action, EntityType = entityType, EntityId = id.ToString(), FromState = from, ToState = to,
        Reason = reason.Length > 1000 ? reason[..1000] : reason, TraceId = traceId, FactoryId = factoryId,
    };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    // ── Mailboxes ───────────────────────────────────────────────────────────

    private async Task<MailboxDto> ToDtoAsync(InboxMailbox m, CancellationToken ct)
    {
        var total = await _db.InboxMessages.CountAsync(x => x.MailboxId == m.Id, ct);
        var fresh = await _db.InboxMessages.CountAsync(x => x.MailboxId == m.Id && x.Status == StatusNew, ct);
        return new MailboxDto(m.Id, m.FactoryId, m.Name, m.Host, m.Port, m.UseSsl, m.Username, m.Folder, m.IsActive, m.LastPolledAt, m.LastError, m.LastUid, total, fresh, m.Version);
    }

    public async Task<AccessResult<IReadOnlyList<MailboxDto>>> MailboxesAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        if (factoryId is { } f && !Reaches(caller, f)) return AccessResult<IReadOnlyList<MailboxDto>>.NotFound("factory_not_found", "No such factory in your scope.");
        var q = _db.InboxMailboxes.AsNoTracking();
        if (factoryId is { } fid) q = q.Where(m => m.FactoryId == fid);
        if (!caller.IsPlatform) { var ids = caller.FactoryIds.ToList(); q = q.Where(m => ids.Contains(m.FactoryId)); }
        var list = new List<MailboxDto>();
        foreach (var m in await q.OrderBy(m => m.Name).ToListAsync(ct)) list.Add(await ToDtoAsync(m, ct));
        return AccessResult<IReadOnlyList<MailboxDto>>.Ok(list);
    }

    private static string? Validate(MailboxWrite b, bool creating)
    {
        if (creating || b.Name is not null) if (Clean(b.Name) is not { Length: <= 80 }) return "A name of up to 80 characters is required.";
        if (creating || b.Host is not null) if (Clean(b.Host) is not { Length: <= 200 } h || h.Contains(' ')) return "The IMAP host (e.g. imap.gmail.com) is required.";
        if (b.Port is { } p && p is < 1 or > 65535) return "The port must be 1–65535 (IMAP over SSL is usually 993).";
        if (creating || b.Username is not null) if (Clean(b.Username) is not { Length: <= 200 }) return "The username (usually the email address) is required.";
        if (creating && string.IsNullOrEmpty(b.Password)) return "The password (an app password for Gmail or Outlook) is required.";
        if (b.Password is { Length: > 500 }) return "The password is too long.";
        if (b.Folder is not null && Clean(b.Folder) is not { Length: <= 120 }) return "The folder name is limited to 120 characters.";
        return null;
    }

    public async Task<AccessResult<MailboxDto>> CreateMailboxAsync(AccessContext caller, MailboxWrite body, string? traceId, CancellationToken ct)
    {
        if (Validate(body, creating: true) is { } bad) return AccessResult<MailboxDto>.Invalid("invalid_mailbox", bad);
        var factoryId = body.FactoryId ?? (!caller.IsPlatform && caller.FactoryIds.Count == 1 ? caller.FactoryIds.First() : null);
        if (factoryId is null) return AccessResult<MailboxDto>.Invalid("factory_required", "Choose the factory of the mailbox.");
        if (!Reaches(caller, factoryId.Value) || !await _db.Factories.AnyAsync(f => f.Id == factoryId && f.IsActive, ct))
            return AccessResult<MailboxDto>.NotFound("factory_not_found", "No such factory in your scope.");
        var m = new InboxMailbox
        {
            FactoryId = factoryId.Value, Name = Clean(body.Name)!, Host = Clean(body.Host)!.ToLowerInvariant(), Port = body.Port ?? 993, UseSsl = body.UseSsl ?? true,
            Username = Clean(body.Username)!, Folder = Clean(body.Folder) ?? "INBOX", IsActive = body.IsActive ?? true, CreatedByEmail = caller.Email,
        };
        try { m.PasswordProtected = _secrets.Protect(body.Password!, Purpose(m.Id)); }
        catch (AiEncryptionKeyMissingException)
        {
            return AccessResult<MailboxDto>.Invalid("encryption_key_missing", $"Mailbox passwords can't be stored: {AiSecretProtector.EnvKey} is not configured on the API server.");
        }
        _db.InboxMailboxes.Add(m);
        _db.AuditLog.Add(Audit(caller, "inbox.mailbox_created", "inbox_mailbox", m.Id, null, "active", $"{m.Name} · {m.Username}@{m.Host}:{m.Port} · {m.Folder}", traceId, m.FactoryId));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return AccessResult<MailboxDto>.Conflict("duplicate_mailbox", "This factory already has a mailbox with that name.");
        }
        return AccessResult<MailboxDto>.Created(await ToDtoAsync(m, ct));
    }

    public async Task<AccessResult<MailboxDto>> UpdateMailboxAsync(AccessContext caller, Guid id, MailboxWrite body, string? traceId, CancellationToken ct)
    {
        var m = await _db.InboxMailboxes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null || !Reaches(caller, m.FactoryId)) return AccessResult<MailboxDto>.NotFound("mailbox_not_found", "No such mailbox.");
        if (Validate(body, creating: false) is { } bad) return AccessResult<MailboxDto>.Invalid("invalid_mailbox", bad);
        if (body.ExpectedVersion is { } v && v != m.Version) return AccessResult<MailboxDto>.Conflict("version_conflict", "The mailbox changed since you loaded it. Reload and try again.");
        var hostChanged = body.Host is not null && !string.Equals(Clean(body.Host), m.Host, StringComparison.OrdinalIgnoreCase)
                          || body.Username is not null && Clean(body.Username) != m.Username || body.Folder is not null && Clean(body.Folder) != m.Folder;
        if (body.Name is not null) m.Name = Clean(body.Name)!;
        if (body.Host is not null) m.Host = Clean(body.Host)!.ToLowerInvariant();
        if (body.Port is { } p) m.Port = p;
        if (body.UseSsl is { } s) m.UseSsl = s;
        if (body.Username is not null) m.Username = Clean(body.Username)!;
        if (body.Folder is not null) m.Folder = Clean(body.Folder)!;
        if (body.IsActive is { } a) m.IsActive = a;
        if (!string.IsNullOrEmpty(body.Password))
        {
            try { m.PasswordProtected = _secrets.Protect(body.Password, Purpose(m.Id)); }
            catch (AiEncryptionKeyMissingException)
            {
                return AccessResult<MailboxDto>.Invalid("encryption_key_missing", $"Mailbox passwords can't be stored: {AiSecretProtector.EnvKey} is not configured on the API server.");
            }
        }
        // Another account or folder: reading starts again from its newest messages.
        if (hostChanged) { m.LastUid = null; m.UidValidity = null; }
        m.UpdatedAt = DateTimeOffset.UtcNow;
        m.LastError = null;
        _db.AuditLog.Add(Audit(caller, "inbox.mailbox_updated", "inbox_mailbox", m.Id, null, m.IsActive ? "active" : "inactive",
            $"{m.Name} · {m.Username}@{m.Host}:{m.Port} · {m.Folder}{(string.IsNullOrEmpty(body.Password) ? "" : " · password changed")}", traceId, m.FactoryId));
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return AccessResult<MailboxDto>.Conflict("version_conflict", "The mailbox changed since you loaded it. Reload and try again."); }
        return AccessResult<MailboxDto>.Ok(await ToDtoAsync(m, ct));
    }

    private MailboxConnection? Connection(InboxMailbox m) =>
        _secrets.TryUnprotect(m.PasswordProtected, Purpose(m.Id), out var password) && password is not null
            ? new MailboxConnection(m.Host, m.Port, m.UseSsl, m.Username, password, m.Folder) : null;

    public async Task<AccessResult<string?>> TestMailboxAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var m = await _db.InboxMailboxes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null || !Reaches(caller, m.FactoryId)) return AccessResult<string?>.NotFound("mailbox_not_found", "No such mailbox.");
        if (Connection(m) is not { } conn) return AccessResult<string?>.Ok("The stored password can't be read (the server's secret key changed): enter it again.");
        return AccessResult<string?>.Ok(await _reader.TestAsync(conn, ct));
    }

    public async Task<AccessResult<InboxSyncResult>> SyncMailboxAsync(AccessContext caller, Guid id, CancellationToken ct)
    {
        var m = await _db.InboxMailboxes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null || !Reaches(caller, m.FactoryId)) return AccessResult<InboxSyncResult>.NotFound("mailbox_not_found", "No such mailbox.");
        return AccessResult<InboxSyncResult>.Ok(await PollAsync(id, ct));
    }

    /// <summary>
    /// Reads the mailbox's new messages and stores them with their supported attachments
    /// (the document file types, within the document size limit). A message already stored
    /// (same UID, or same Message-ID) is skipped; progress is saved message by message.
    /// </summary>
    public async Task<InboxSyncResult> PollAsync(Guid mailboxId, CancellationToken ct)
    {
        var m = await _db.InboxMailboxes.FirstOrDefaultAsync(x => x.Id == mailboxId, ct);
        if (m is null) return new InboxSyncResult(mailboxId, 0, 0, 0, "No such mailbox.");
        var conn = Connection(m);
        if (conn is null) return await FailAsync(m, "The stored password can't be read (the server's secret key changed): enter it again.", ct);

        MailboxFetch fetch;
        try { fetch = await _reader.FetchAsync(conn, m.UidValidity is null ? null : m.LastUid, _options.MaxPerPoll, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Inbox {MailboxId}: reading failed.", m.Id);
            return await FailAsync(m, $"Reading failed: {ex.GetType().Name}: {Cut(ex.Message, 300)}", ct);
        }
        // The folder was rebuilt: its UIDs started again, so read its newest messages afresh
        // (Message-IDs keep the ones already stored from being stored twice).
        if (m.UidValidity is { } known && known != fetch.UidValidity)
        {
            m.LastUid = null;
            try { fetch = await _reader.FetchAsync(conn, null, _options.MaxPerPoll, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { return await FailAsync(m, $"Reading failed: {ex.GetType().Name}: {Cut(ex.Message, 300)}", ct); }
        }
        m.UidValidity = fetch.UidValidity;

        int stored = 0, duplicates = 0;
        foreach (var f in fetch.Messages.OrderBy(x => x.Uid))
        {
            ct.ThrowIfCancellationRequested();
            var messageId = Cut(Clean(f.MessageId), 500);
            var exists = await _db.InboxMessages.AnyAsync(x => x.MailboxId == m.Id
                && ((x.UidValidity == fetch.UidValidity && x.Uid == f.Uid) || (messageId != null && x.MessageIdHeader == messageId)), ct);
            if (exists) { duplicates++; m.LastUid = Math.Max(m.LastUid ?? 0, f.Uid); continue; }

            var message = new InboxMessage
            {
                FactoryId = m.FactoryId, MailboxId = m.Id, UidValidity = fetch.UidValidity, Uid = f.Uid, MessageIdHeader = messageId,
                FromAddress = Cut(Clean(f.FromAddress), 320), FromName = Cut(Clean(f.FromName), 200), ToAddresses = Cut(Clean(f.To), 2000),
                Subject = Cut(Clean(f.Subject), 500) ?? "(no subject)", ReceivedAt = f.ReceivedAt, BodyText = Cut(f.BodyText, _options.MaxBodyChars),
            };
            var saved = new List<string>();
            foreach (var a in f.Attachments)
            {
                if (!DocumentFileReader.TryInspect(a.Content, a.FileName, _docOptions.MaxFileBytes, out var info, out _)) continue; // not a document file
                var key = await _files.SaveAsync(a.Content, info!.Extension, ct);
                saved.Add(key);
                message.Attachments.Add(new InboxAttachment
                {
                    MessageId = message.Id, FactoryId = m.FactoryId, FileName = Cut(Path.GetFileName(a.FileName), 255) ?? $"attachment.{info.Extension}",
                    ContentType = info.ContentType, SizeBytes = a.Content.LongLength, Sha256 = Convert.ToHexString(SHA256.HashData(a.Content)).ToLowerInvariant(), StorageKey = key,
                    SuggestedTypeCode = InboxText.SuggestType(f.Subject, new[] { a.FileName }, null),
                });
            }
            message.SuggestedTypeCode = InboxText.SuggestType(f.Subject, f.Attachments.Select(a => a.FileName), f.BodyText);
            _db.InboxMessages.Add(message);
            m.LastUid = Math.Max(m.LastUid ?? 0, f.Uid);
            try
            {
                await _db.SaveChangesAsync(ct);
                stored++;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Read at the same time by the worker and a "read now": the other copy is kept.
                _db.Entry(message).State = EntityState.Detached;
                foreach (var a in message.Attachments) _db.Entry(a).State = EntityState.Detached;
                foreach (var k in saved) await _files.DeleteAsync(k, CancellationToken.None);
                duplicates++;
            }
        }
        m.LastPolledAt = DateTimeOffset.UtcNow;
        m.LastError = null;
        await _db.SaveChangesAsync(ct);
        return new InboxSyncResult(m.Id, fetch.Messages.Count, stored, duplicates, null);
    }

    private async Task<InboxSyncResult> FailAsync(InboxMailbox m, string error, CancellationToken ct)
    {
        m.LastPolledAt = DateTimeOffset.UtcNow;
        m.LastError = Cut(error, 500);
        await _db.SaveChangesAsync(ct);
        return new InboxSyncResult(m.Id, 0, 0, 0, m.LastError);
    }

    // ── Messages ────────────────────────────────────────────────────────────

    private static (string? Name, string? Category) TypeOf(string? code) =>
        DocumentCatalog.Get(code) is { } t ? (t.Name, t.Category) : (null, null);

    private async Task<List<InboxMessageItem>> ItemsAsync(IReadOnlyList<InboxMessage> rows, CancellationToken ct)
    {
        var boxIds = rows.Select(r => r.MailboxId).Distinct().ToList();
        var names = await _db.InboxMailboxes.AsNoTracking().Where(b => boxIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var ids = rows.Select(r => r.Id).ToList();
        var counts = await _db.InboxAttachments.AsNoTracking().Where(a => ids.Contains(a.MessageId)).GroupBy(a => a.MessageId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return rows.Select(r =>
        {
            var (name, cat) = TypeOf(r.SuggestedTypeCode);
            return new InboxMessageItem(r.Id, r.FactoryId, r.MailboxId, names.GetValueOrDefault(r.MailboxId, "?"), r.FromAddress, r.FromName, r.Subject, r.ReceivedAt,
                r.SuggestedTypeCode, name, cat, r.Status, counts.GetValueOrDefault(r.Id));
        }).ToList();
    }

    public async Task<AccessResult<InboxPage>> MessagesAsync(AccessContext caller, InboxQuery q, CancellationToken ct)
    {
        if (q.FactoryId is { } f && !Reaches(caller, f)) return AccessResult<InboxPage>.NotFound("factory_not_found", "No such factory in your scope.");
        if (q.Status is not null and not (StatusNew or StatusDocument or StatusDismissed))
            return AccessResult<InboxPage>.Invalid("invalid_status", "status must be NEW, DOCUMENT_CREATED or DISMISSED.");
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        var query = Visible(caller, q.FactoryId);
        if (q.Status is { } st) query = query.Where(m => m.Status == st);
        if (Clean(q.Category) is { } cat)
        {
            var codes = DocumentCatalog.All.Where(t => t.Category == cat).Select(t => t.Code).ToList();
            query = query.Where(m => m.SuggestedTypeCode != null && codes.Contains(m.SuggestedTypeCode));
        }
        if (Clean(q.Q) is { } text)
        {
            var pattern = "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(m => EF.Functions.ILike(m.Subject, pattern, "\\") || (m.FromAddress != null && EF.Functions.ILike(m.FromAddress, pattern, "\\"))
                                     || (m.FromName != null && EF.Functions.ILike(m.FromName, pattern, "\\")));
        }
        var days = HistoryWindow.Of(q.From, q.To);
        if (days.From is { } since) query = query.Where(m => m.ReceivedAt >= since);
        if (days.Before is { } before) query = query.Where(m => m.ReceivedAt < before);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(m => m.ReceivedAt).ThenBy(m => m.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return AccessResult<InboxPage>.Ok(new InboxPage(await ItemsAsync(rows, ct), page, size, total));
    }

    private async Task<InboxMessageDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var m = await _db.InboxMessages.AsNoTracking().Include(x => x.Attachments).FirstAsync(x => x.Id == id, ct);
        var docIds = m.Attachments.Where(a => a.DocumentId != null).Select(a => a.DocumentId!.Value).ToList();
        var refs = await _db.FactoryDocuments.AsNoTracking().Where(d => docIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Reference, ct);
        var item = (await ItemsAsync(new[] { m }, ct))[0];
        return new InboxMessageDetail(item, m.ToAddresses, m.BodyText,
            m.Attachments.OrderBy(a => a.FileName, StringComparer.Ordinal).Select(a =>
                new InboxAttachmentDto(a.Id, a.FileName, a.ContentType, a.SizeBytes, a.SuggestedTypeCode, TypeOf(a.SuggestedTypeCode).Name,
                    a.DocumentId, a.DocumentId is { } d ? refs.GetValueOrDefault(d) : null)).ToList(),
            m.HandledByEmail, m.HandledAt);
    }

    public async Task<AccessResult<InboxMessageDetail>> MessageAsync(AccessContext caller, Guid id, CancellationToken ct) =>
        await Visible(caller, null).AnyAsync(m => m.Id == id, ct)
            ? AccessResult<InboxMessageDetail>.Ok(await DetailAsync(id, ct))
            : AccessResult<InboxMessageDetail>.NotFound("message_not_found", "No such message.");

    public async Task<AccessResult<InboxFile>> AttachmentAsync(AccessContext caller, Guid attachmentId, CancellationToken ct)
    {
        var a = await _db.InboxAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == attachmentId, ct);
        if (a is null || !Reaches(caller, a.FactoryId)) return AccessResult<InboxFile>.NotFound("attachment_not_found", "No such attachment.");
        var stream = await _files.OpenReadAsync(a.StorageKey, ct);
        return stream is null ? AccessResult<InboxFile>.NotFound("file_missing", "The stored file is missing.")
            : AccessResult<InboxFile>.Ok(new InboxFile(stream, a.ContentType, a.FileName));
    }

    public async Task<AccessResult<InboxMessageDetail>> CreateDocumentAsync(AccessContext caller, Guid messageId, InboxDocumentRequest body, string? traceId, CancellationToken ct)
    {
        var m = await _db.InboxMessages.Include(x => x.Attachments).FirstOrDefaultAsync(x => x.Id == messageId, ct);
        if (m is null || !Reaches(caller, m.FactoryId)) return AccessResult<InboxMessageDetail>.NotFound("message_not_found", "No such message.");
        InboxAttachment? att = null;
        if (body.AttachmentId is { } aid)
        {
            att = m.Attachments.FirstOrDefault(a => a.Id == aid);
            if (att is null) return AccessResult<InboxMessageDetail>.NotFound("attachment_not_found", "No such attachment on this message.");
            if (att.DocumentId is not null) return AccessResult<InboxMessageDetail>.Conflict("document_exists", "A document was already made from this attachment.");
        }
        var allowAi = body.AllowAi ?? true;
        byte[]? content = null;
        if (att is not null)
        {
            await using var stream = await _files.OpenReadAsync(att.StorageKey, ct);
            if (stream is null) return AccessResult<InboxMessageDetail>.NotFound("file_missing", "The stored attachment is missing.");
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            content = ms.ToArray();
        }

        // The type: the one chosen, else what the attachment's content says, else the keyword suggestion.
        var typeCode = Clean(body.TypeCode);
        if (typeCode is null && content is not null)
        {
            var cls = await _documents.ClassifyAsync(caller, m.FactoryId, new DocUploadInput(content, att!.FileName), allowAi, ct);
            if (cls.Outcome == AccessOutcome.Ok) typeCode = cls.Value!.TypeCode;
        }
        typeCode ??= att?.SuggestedTypeCode ?? m.SuggestedTypeCode;
        if (DocumentCatalog.Get(typeCode) is not { Generated: false } type)
            return AccessResult<InboxMessageDetail>.Invalid("type_required", "Choose the document type to create (a form type).");

        var created = await _documents.CreateAsync(caller,
            new DocCreateRequest(m.FactoryId, type.Code, content is null ? "form" : "upload", null, null, null, Cut($"{type.Name} · {m.Subject}", 200), null, null, null), traceId, ct);
        if (created.Outcome is not (AccessOutcome.Created or AccessOutcome.Ok))
            return new AccessResult<InboxMessageDetail>(created.Outcome, default, created.Code, created.Message);
        var docId = created.Value!.Document.Id;
        if (content is not null)
        {
            var file = await _documents.UploadAsync(caller, docId, new DocUploadInput(content, att!.FileName), traceId, ct);
            if (file.Outcome is AccessOutcome.Ok or AccessOutcome.Created)
                await _documents.ExtractAsync(caller, docId, file.Value!.Id, allowAi, traceId, ct); // suggestions only; a person reviews them
            att.DocumentId = docId;
        }
        var from = m.Status;
        m.Status = StatusDocument;
        m.HandledByEmail = caller.Email;
        m.HandledAt = DateTimeOffset.UtcNow;
        _db.AuditLog.Add(Audit(caller, "inbox.document_created", "inbox_message", m.Id, from, m.Status,
            $"{created.Value.Document.Reference} ({type.Code}){(att is null ? "" : $" from {att.FileName}")} · {m.Subject}", traceId, m.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<InboxMessageDetail>.Ok(await DetailAsync(m.Id, ct));
    }

    public async Task<AccessResult<InboxMessageDetail>> SetStatusAsync(AccessContext caller, Guid messageId, string status, string? traceId, CancellationToken ct)
    {
        if (status is not (StatusNew or StatusDismissed)) return AccessResult<InboxMessageDetail>.Invalid("invalid_status", "A message can be dismissed or reopened.");
        var m = await _db.InboxMessages.FirstOrDefaultAsync(x => x.Id == messageId, ct);
        if (m is null || !Reaches(caller, m.FactoryId)) return AccessResult<InboxMessageDetail>.NotFound("message_not_found", "No such message.");
        if (m.Status == status) return AccessResult<InboxMessageDetail>.Ok(await DetailAsync(m.Id, ct));
        var from = m.Status;
        m.Status = status;
        m.HandledByEmail = caller.Email;
        m.HandledAt = DateTimeOffset.UtcNow;
        _db.AuditLog.Add(Audit(caller, status == StatusDismissed ? "inbox.dismissed" : "inbox.reopened", "inbox_message", m.Id, from, status, m.Subject, traceId, m.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<InboxMessageDetail>.Ok(await DetailAsync(m.Id, ct));
    }

    // ── Reply draft ─────────────────────────────────────────────────────────

    public const string ReplyPrompt =
        "You draft a reply to a business email received by a garment factory, for a person to check, edit and send from their own mail account. " +
        "Write as the factory (\"we\"). Use only the facts in the email, the attachment names, the factory documents listed and the person's instructions. " +
        "Never invent prices, quantities, dates, order or LC numbers, commitments or approvals: where the reply needs a fact you don't have, write [needs input: what is needed]. " +
        "Don't accept, confirm or promise anything the instructions don't say. Be short, polite and professional. End with a closing and [Your name]. " +
        "Answer JSON {\"subject\":\"...\",\"body\":\"...\",\"checkBeforeSending\":[\"...\"]}; checkBeforeSending lists at most 5 things the person must verify or fill in.";

    private static readonly Dictionary<string, string> ReplyLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SAME"] = "the same language as the email",
        ["ENGLISH"] = "English",
        ["BANGLA"] = "Bangla (Bengali script)",
    };

    public async Task<AccessResult<InboxReplyDraft>> DraftReplyAsync(AccessContext caller, Guid messageId, InboxReplyRequest body, string? traceId, CancellationToken ct)
    {
        var m = await _db.InboxMessages.AsNoTracking().Include(x => x.Attachments).FirstOrDefaultAsync(x => x.Id == messageId, ct);
        if (m is null || !Reaches(caller, m.FactoryId)) return AccessResult<InboxReplyDraft>.NotFound("message_not_found", "No such message.");
        var lang = Clean(body.Language) ?? "SAME";
        if (!ReplyLanguages.TryGetValue(lang, out var language)) return AccessResult<InboxReplyDraft>.Invalid("invalid_language", "language must be SAME, ENGLISH or BANGLA.");
        var instructions = Clean(body.Instructions);
        if (instructions is { Length: > 1000 }) return AccessResult<InboxReplyDraft>.Invalid("instructions_too_long", "Instructions are limited to 1000 characters.");
        var status = _ai.Status();
        if (!status.Configured) return AccessResult<InboxReplyDraft>.Invalid(DocumentExtractionException.NotConfigured, status.Reason ?? "AI is not configured (Settings → AI).");

        var factory = await _db.Factories.AsNoTracking().Where(f => f.Id == m.FactoryId).Select(f => f.Name).FirstAsync(ct);
        var docIds = m.Attachments.Where(a => a.DocumentId != null).Select(a => a.DocumentId!.Value).ToList();
        var docs = await _db.FactoryDocuments.AsNoTracking().Where(d => docIds.Contains(d.Id))
            .Select(d => new { d.Reference, d.TypeCode, d.Status, d.Title }).ToListAsync(ct);
        var facts = new System.Text.Json.Nodes.JsonObject
        {
            ["factory"] = factory, ["from"] = m.FromName is null ? m.FromAddress : $"{m.FromName} <{m.FromAddress}>", ["subject"] = m.Subject,
            ["received"] = m.ReceivedAt.ToString("yyyy-MM-dd HH:mm 'UTC'"), ["attachments"] = new System.Text.Json.Nodes.JsonArray(m.Attachments.Select(a => (System.Text.Json.Nodes.JsonNode?)a.FileName).ToArray()),
            ["documentsMadeFromThisEmail"] = new System.Text.Json.Nodes.JsonArray(docs.Select(d => (System.Text.Json.Nodes.JsonNode?)$"{d.Reference} · {DocumentCatalog.Get(d.TypeCode)?.Name ?? d.TypeCode} · {d.Status}").ToArray()),
            ["writeIn"] = language, ["instructions"] = instructions ?? "(none: acknowledge the email and ask for anything missing)",
            ["email"] = Cut(m.BodyText ?? "(no text)", Math.Max(1000, _docOptions.AiMaxChars - 2000)),
        };
        var user = facts.ToJsonString();
        try
        {
            var r = await _ai.CallAsync("inbox.reply_draft", ReplyPrompt, user, null, 900, new AiCallContext(m.FactoryId, "inbox_message", m.Id.ToString(), caller.UserId), ct);
            var text = DocJson.Str(r.Json["body"]);
            if (text is null) return AccessResult<InboxReplyDraft>.Conflict(DocumentExtractionException.InvalidOutput, "The AI returned no reply text.");
            var subject = DocJson.Str(r.Json["subject"]) ?? (m.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? m.Subject : "Re: " + m.Subject);
            var checks = (r.Json["checkBeforeSending"] as System.Text.Json.Nodes.JsonArray ?? new())
                .Select(DocJson.Str).Where(x => x is not null).Select(x => Cut(x, 300)!).Take(5).ToList();
            // Placeholders are never left for the person to miss.
            if (text.Contains("[needs input", StringComparison.OrdinalIgnoreCase) || text.Contains("[Your name]", StringComparison.Ordinal))
                checks.Insert(0, "Fill every [needs input: …] and [Your name] before sending.");
            _db.AuditLog.Add(Audit(caller, "inbox.reply_drafted", "inbox_message", m.Id, null, null, $"AI reply draft ({r.Provider} {r.Model}) · {m.Subject}", traceId, m.FactoryId));
            await _db.SaveChangesAsync(ct);
            return AccessResult<InboxReplyDraft>.Ok(new InboxReplyDraft(m.FromAddress, Cut(subject, 300)!, Cut(text, 8000)!, checks, r.Provider, r.Model, true));
        }
        catch (DocumentExtractionException ex) { return AccessResult<InboxReplyDraft>.Conflict(ex.Code, ex.Message); }
    }
}
