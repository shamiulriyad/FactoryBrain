using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;

namespace BunonBrain.Application.Abstractions.Interfaces;

// ── Mailbox reading (IMAP behind an interface, so tests use a fake) ─────────

public sealed record MailboxConnection(string Host, int Port, bool UseSsl, string Username, string Password, string Folder);

public sealed record FetchedAttachment(string FileName, string ContentType, byte[] Content);

public sealed record FetchedMessage(long Uid, string? MessageId, string? FromAddress, string? FromName, string? To, string Subject,
    DateTimeOffset ReceivedAt, string? BodyText, IReadOnlyList<FetchedAttachment> Attachments);

public sealed record MailboxFetch(long UidValidity, IReadOnlyList<FetchedMessage> Messages);

/// <summary>Reads new messages of one mailbox folder: UIDs above <paramref name="afterUid"/>, at most <paramref name="max"/>, oldest first.</summary>
public interface IMailboxReader
{
    Task<MailboxFetch> FetchAsync(MailboxConnection connection, long? afterUid, int max, CancellationToken ct);
    /// <summary>Connects and opens the folder; returns null when it works, else a message safe to show.</summary>
    Task<string?> TestAsync(MailboxConnection connection, CancellationToken ct);
}

// ── API shapes ──────────────────────────────────────────────────────────────

public sealed record MailboxDto(Guid Id, Guid FactoryId, string Name, string Host, int Port, bool UseSsl, string Username, string Folder, bool IsActive,
    DateTimeOffset? LastPolledAt, string? LastError, long? LastUid, int Messages, int NewMessages, uint Version);

public sealed record MailboxWrite(Guid? FactoryId, string? Name, string? Host, int? Port, bool? UseSsl, string? Username, string? Password, string? Folder,
    bool? IsActive, uint? ExpectedVersion);

public sealed record InboxAttachmentDto(Guid Id, string FileName, string ContentType, long SizeBytes, string? SuggestedTypeCode, string? SuggestedTypeName,
    Guid? DocumentId, string? DocumentReference);

public sealed record InboxMessageItem(Guid Id, Guid FactoryId, Guid MailboxId, string MailboxName, string? FromAddress, string? FromName, string Subject,
    DateTimeOffset ReceivedAt, string? SuggestedTypeCode, string? SuggestedTypeName, string? SuggestedCategory, string Status, int Attachments);

public sealed record InboxMessageDetail(InboxMessageItem Message, string? ToAddresses, string? BodyText, IReadOnlyList<InboxAttachmentDto> Attachments,
    string? HandledByEmail, DateTimeOffset? HandledAt);

public sealed record InboxQuery(Guid? FactoryId, string? Status, string? Category, string? Q, int Page, int PageSize, DateOnly? From = null, DateOnly? To = null);

public sealed record InboxPage(IReadOnlyList<InboxMessageItem> Items, int Page, int PageSize, int Total);

public sealed record InboxSyncResult(Guid MailboxId, int Read, int Stored, int Duplicates, string? Error);

public sealed record InboxDocumentRequest(Guid? AttachmentId, string? TypeCode, bool? AllowAi);

public sealed record InboxFile(Stream Content, string ContentType, string FileName);

/// <summary>What the reply should be written in (SAME = the email's language, ENGLISH, BANGLA) and the person's own instructions.</summary>
public sealed record InboxReplyRequest(string? Language, string? Instructions);

/// <summary>An AI-drafted reply for a person to check, edit and send from their own mail account. Never sent or stored by BunonBrain.</summary>
public sealed record InboxReplyDraft(string? To, string Subject, string Body, IReadOnlyList<string> CheckBeforeSending, string Provider, string Model, bool AiGenerated);

/// <summary>Factory mailboxes, the messages read from them and turning attachments into draft documents.</summary>
public interface IInboxService
{
    Task<AccessResult<IReadOnlyList<MailboxDto>>> MailboxesAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<MailboxDto>> CreateMailboxAsync(AccessContext caller, MailboxWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MailboxDto>> UpdateMailboxAsync(AccessContext caller, Guid id, MailboxWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<string?>> TestMailboxAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<InboxSyncResult>> SyncMailboxAsync(AccessContext caller, Guid id, CancellationToken ct);
    /// <summary>The background read of one mailbox (no caller: the worker reads every active mailbox).</summary>
    Task<InboxSyncResult> PollAsync(Guid mailboxId, CancellationToken ct);

    Task<AccessResult<InboxPage>> MessagesAsync(AccessContext caller, InboxQuery query, CancellationToken ct);
    Task<AccessResult<InboxMessageDetail>> MessageAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<InboxFile>> AttachmentAsync(AccessContext caller, Guid attachmentId, CancellationToken ct);
    /// <summary>Makes a draft document from an attachment (or an empty one for the suggested type) with the caller's own document rights.</summary>
    Task<AccessResult<InboxMessageDetail>> CreateDocumentAsync(AccessContext caller, Guid messageId, InboxDocumentRequest body, string? traceId, CancellationToken ct);
    Task<AccessResult<InboxMessageDetail>> SetStatusAsync(AccessContext caller, Guid messageId, string status, string? traceId, CancellationToken ct);
    /// <summary>An AI draft of a reply to the message, for a person to edit and send themselves; nothing is sent or stored (only an audit entry).</summary>
    Task<AccessResult<InboxReplyDraft>> DraftReplyAsync(AccessContext caller, Guid messageId, InboxReplyRequest body, string? traceId, CancellationToken ct);
}
