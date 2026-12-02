using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BunonBrain.Infrastructure.Persistence.Configurations;

public class InboxMailboxConfiguration : IEntityTypeConfiguration<InboxMailbox>
{
    public void Configure(EntityTypeBuilder<InboxMailbox> b)
    {
        b.ToTable("inbox_mailboxes", t => t.HasCheckConstraint("CK_inbox_mailboxes_port", "\"Port\" BETWEEN 1 AND 65535"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.Property(x => x.Host).HasMaxLength(200).IsRequired();
        b.Property(x => x.Username).HasMaxLength(200).IsRequired();
        b.Property(x => x.PasswordProtected).IsRequired();
        b.Property(x => x.Folder).HasMaxLength(120).IsRequired();
        b.Property(x => x.LastError).HasMaxLength(500);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.Name }).IsUnique();
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> b)
    {
        b.ToTable("inbox_messages", t => t.HasCheckConstraint("CK_inbox_messages_status", "\"Status\" IN ('NEW','DOCUMENT_CREATED','DISMISSED')"));
        b.HasKey(x => x.Id);
        b.Property(x => x.MessageIdHeader).HasMaxLength(500);
        b.Property(x => x.FromAddress).HasMaxLength(320);
        b.Property(x => x.FromName).HasMaxLength(200);
        b.Property(x => x.ToAddresses).HasMaxLength(2000);
        b.Property(x => x.Subject).HasMaxLength(500).IsRequired();
        b.Property(x => x.SuggestedTypeCode).HasMaxLength(64);
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.HandledByEmail).HasMaxLength(256);
        // A message is stored once per mailbox: by UID, and by Message-ID when the folder was rebuilt.
        b.HasIndex(x => new { x.MailboxId, x.UidValidity, x.Uid }).IsUnique();
        b.HasIndex(x => new { x.MailboxId, x.MessageIdHeader }).IsUnique().HasFilter("\"MessageIdHeader\" IS NOT NULL");
        b.HasIndex(x => new { x.FactoryId, x.Status, x.ReceivedAt });
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InboxMailbox>().WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Attachments).WithOne().HasForeignKey(a => a.MessageId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class InboxAttachmentConfiguration : IEntityTypeConfiguration<InboxAttachment>
{
    public void Configure(EntityTypeBuilder<InboxAttachment> b)
    {
        b.ToTable("inbox_attachments");
        b.HasKey(x => x.Id);
        b.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        b.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
        b.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
        b.Property(x => x.StorageKey).HasMaxLength(300).IsRequired();
        b.Property(x => x.SuggestedTypeCode).HasMaxLength(64);
        b.HasIndex(x => x.MessageId);
        b.HasIndex(x => x.DocumentId);
    }
}
