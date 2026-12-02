namespace BunonBrain.Domain.Entities;

// Email inbox: factory mailboxes read over IMAP. Messages and their
// attachments are stored as they arrived; a person turns an attachment into
// a draft document (the document engine reads it) or dismisses the message.
// Nothing is ever sent.

/// <summary>A factory mailbox read over IMAP (read-only).</summary>
public class InboxMailbox
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public string Name { get; set; } = default!;
    public string Host { get; set; } = default!;
    public int Port { get; set; } = 993;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = default!;
    /// <summary>The password, encrypted with the server's secret key; never returned by the API.</summary>
    public byte[] PasswordProtected { get; set; } = Array.Empty<byte>();
    public string Folder { get; set; } = "INBOX";
    public bool IsActive { get; set; } = true;
    /// <summary>IMAP UIDVALIDITY seen last; when it changes the folder was rebuilt and reading starts over (duplicates are still refused).</summary>
    public long? UidValidity { get; set; }
    /// <summary>Highest IMAP UID read so far.</summary>
    public long? LastUid { get; set; }
    public DateTimeOffset? LastPolledAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedByEmail { get; set; } = default!;
    public uint Version { get; set; }
}

/// <summary>One email read from a mailbox.</summary>
public class InboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid MailboxId { get; set; }
    /// <summary>The folder's UIDVALIDITY when the message was read (UIDs restart when it changes).</summary>
    public long UidValidity { get; set; }
    public long Uid { get; set; }
    /// <summary>The Message-ID header (deduplicates a message read again after a UIDVALIDITY change).</summary>
    public string? MessageIdHeader { get; set; }
    public string? FromAddress { get; set; }
    public string? FromName { get; set; }
    public string? ToAddresses { get; set; }
    public string Subject { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; }
    /// <summary>The plain-text body, cut to a safe length.</summary>
    public string? BodyText { get; set; }
    /// <summary>Document type the message most likely concerns (keyword match), or null.</summary>
    public string? SuggestedTypeCode { get; set; }
    /// <summary><c>NEW</c>, <c>DOCUMENT_CREATED</c> or <c>DISMISSED</c>.</summary>
    public string Status { get; set; } = "NEW";
    public string? HandledByEmail { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<InboxAttachment> Attachments { get; set; } = new();
}

/// <summary>An attachment kept in the private document file store.</summary>
public class InboxAttachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MessageId { get; set; }
    public Guid FactoryId { get; set; }
    public string FileName { get; set; } = default!;
    public string ContentType { get; set; } = default!;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = default!;
    public string StorageKey { get; set; } = default!;
    public string? SuggestedTypeCode { get; set; }
    /// <summary>The draft document made from it, when one was.</summary>
    public Guid? DocumentId { get; set; }
}
