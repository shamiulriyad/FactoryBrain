using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BunonBrain.Infrastructure.Data.Configurations;

public class KnowledgeUsageEntryConfiguration : IEntityTypeConfiguration<KnowledgeUsageEntry>
{
    public void Configure(EntityTypeBuilder<KnowledgeUsageEntry> b)
    {
        b.ToTable("knowledge_usage_entries");
        b.HasKey(x => x.Id);
        b.Property(x => x.DocumentId).HasMaxLength(128).IsRequired();
        // One entry per document: a retried copy to Ask never counts twice.
        b.HasIndex(x => x.DocumentId).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.Month });
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class KnowledgeUsageLimitConfiguration : IEntityTypeConfiguration<KnowledgeUsageLimit>
{
    public void Configure(EntityTypeBuilder<KnowledgeUsageLimit> b)
    {
        b.ToTable("knowledge_usage_limits");
        b.HasKey(x => x.FactoryId);
        b.Property(x => x.UpdatedBy).HasMaxLength(256).IsRequired();
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Cascade);
    }
}
