using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BunonBrain.Infrastructure.Persistence.Configurations;

// Excel AI Analysis tables. New tables only: nothing here changes a shared table.

public class ExcelAiSessionConfiguration : IEntityTypeConfiguration<ExcelAiSession>
{
    public void Configure(EntityTypeBuilder<ExcelAiSession> b)
    {
        b.ToTable("excel_ai_sessions", t => t.HasCheckConstraint("CK_excel_ai_sessions_status", "\"Status\" IN ('ACTIVE','DELETED')"));
        b.HasKey(x => x.Id);
        b.Property(x => x.UserEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Title).HasMaxLength(120).IsRequired();
        b.Property(x => x.Status).HasMaxLength(12).IsRequired();
        b.Property(x => x.DeletedByEmail).HasMaxLength(256);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.UserId, x.CreatedAt }, "IX_excel_ai_sessions_factory_user_created");
        b.HasIndex(x => new { x.FactoryId, x.LastActiveAt }, "IX_excel_ai_sessions_factory_last_active");
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiMessageConfiguration : IEntityTypeConfiguration<ExcelAiMessage>
{
    public void Configure(EntityTypeBuilder<ExcelAiMessage> b)
    {
        b.ToTable("excel_ai_messages", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_messages_role", "\"Role\" IN ('USER','ASSISTANT')");
            t.HasCheckConstraint("CK_excel_ai_messages_content", "jsonb_typeof(\"ContentJson\") = 'object'");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Role).HasMaxLength(12).IsRequired();
        b.Property(x => x.ContentJson).HasColumnType("jsonb").IsRequired();
        b.HasIndex(x => new { x.SessionId, x.CreatedAt }, "IX_excel_ai_messages_session_created");
        b.HasIndex(x => x.FactoryId, "IX_excel_ai_messages_factory");
        b.HasIndex(x => x.RunId, "IX_excel_ai_messages_run");
        b.HasOne<ExcelAiSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiDatasetConfiguration : IEntityTypeConfiguration<ExcelAiDataset>
{
    public void Configure(EntityTypeBuilder<ExcelAiDataset> b)
    {
        b.ToTable("excel_ai_datasets", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_datasets_origin", "\"Origin\" IN ('EXTERNAL','INTERNAL_SNAPSHOT')");
            t.HasCheckConstraint("CK_excel_ai_datasets_status", "\"Status\" IN ('AWAITING_UPLOAD','PARSING','MAPPING_NEEDED','READY','REJECTED','DELETED')");
            t.HasCheckConstraint("CK_excel_ai_datasets_size", "\"SizeBytes\" >= 0");
            t.HasCheckConstraint("CK_excel_ai_datasets_sheets", "jsonb_typeof(\"SheetsJson\") = 'array'");
            t.HasCheckConstraint("CK_excel_ai_datasets_profile", "jsonb_typeof(\"ProfileJson\") = 'object'");
            t.HasCheckConstraint("CK_excel_ai_datasets_mapping", "jsonb_typeof(\"MappingJson\") = 'object'");
            // A snapshot carries its query and result until it is deleted; an uploaded file never does.
            t.HasCheckConstraint("CK_excel_ai_datasets_snapshot",
                "(\"Origin\" = 'INTERNAL_SNAPSHOT' AND ((\"SnapshotJson\" IS NOT NULL AND jsonb_typeof(\"SnapshotJson\") = 'object') OR \"Status\" = 'DELETED')) OR (\"Origin\" = 'EXTERNAL' AND \"SnapshotJson\" IS NULL)");
            // Deleted means gone: no stored file or parsed rows remain.
            t.HasCheckConstraint("CK_excel_ai_datasets_deleted", "\"Status\" <> 'DELETED' OR (\"StorageKey\" IS NULL AND \"DataKey\" IS NULL AND \"DeletedAt\" IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Origin).HasMaxLength(20).IsRequired();
        b.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        b.Property(x => x.FileHash).HasMaxLength(64);
        b.Property(x => x.StorageKey).HasMaxLength(300);
        b.Property(x => x.DataKey).HasMaxLength(300);
        b.Property(x => x.SheetsJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.ProfileJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.MappingJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.RejectCode).HasMaxLength(64);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.OwnerUserId, x.CreatedAt }, "IX_excel_ai_datasets_factory_owner_created");
        b.HasIndex(x => x.SessionId, "IX_excel_ai_datasets_session");
        // The retention worker looks for expired files that still exist.
        b.HasIndex(x => x.ExpiresAt, "IX_excel_ai_datasets_expires").HasFilter("\"DeletedAt\" IS NULL");
        b.HasOne<ExcelAiSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiRunConfiguration : IEntityTypeConfiguration<ExcelAiRun>
{
    public void Configure(EntityTypeBuilder<ExcelAiRun> b)
    {
        b.ToTable("excel_ai_runs", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_runs_status", "\"Status\" IN ('QUEUED','RUNNING','SUCCEEDED','FAILED','CANCELLED')");
            t.HasCheckConstraint("CK_excel_ai_runs_steps", "\"StepCount\" >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.ModelProvider).HasMaxLength(40);
        b.Property(x => x.ModelName).HasMaxLength(120);
        b.Property(x => x.PromptVersion).HasMaxLength(40).IsRequired();
        b.Property(x => x.Status).HasMaxLength(12).IsRequired();
        b.Property(x => x.ErrorCode).HasMaxLength(64);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.UserId, x.StartedAt }, "IX_excel_ai_runs_factory_user_started");
        b.HasIndex(x => x.SessionId, "IX_excel_ai_runs_session");
        b.HasIndex(x => x.Status, "IX_excel_ai_runs_open").HasFilter("\"Status\" IN ('QUEUED','RUNNING')");
        b.HasOne<ExcelAiSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ExcelAiRuleset>().WithMany().HasForeignKey(x => x.RulesetId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiRunStepConfiguration : IEntityTypeConfiguration<ExcelAiRunStep>
{
    public void Configure(EntityTypeBuilder<ExcelAiRunStep> b)
    {
        b.ToTable("excel_ai_run_steps", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_run_steps_type", "\"Type\" IN ('PLAN','TOOL','VALIDATE','ANSWER','CLARIFY','ERROR')");
            t.HasCheckConstraint("CK_excel_ai_run_steps_status", "\"Status\" IN ('OK','ERROR','DENIED')");
            t.HasCheckConstraint("CK_excel_ai_run_steps_idx", "\"Idx\" >= 0");
            t.HasCheckConstraint("CK_excel_ai_run_steps_input", "jsonb_typeof(\"InputRedactedJson\") = 'object'");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Type).HasMaxLength(12).IsRequired();
        b.Property(x => x.ToolName).HasMaxLength(64);
        b.Property(x => x.InputRedactedJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.OutputJson).HasColumnType("jsonb");
        b.Property(x => x.Status).HasMaxLength(8).IsRequired();
        b.HasIndex(x => new { x.RunId, x.Idx }, "IX_excel_ai_run_steps_run_idx").IsUnique();
        b.HasOne<ExcelAiRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ExcelAiDecisionConfiguration : IEntityTypeConfiguration<ExcelAiDecision>
{
    public void Configure(EntityTypeBuilder<ExcelAiDecision> b)
    {
        b.ToTable("excel_ai_decisions", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_decisions_response", "\"UserResponse\" IS NULL OR \"UserResponse\" IN ('ACCEPTED','MODIFIED','REJECTED')");
            t.HasCheckConstraint("CK_excel_ai_decisions_rating", "\"Rating\" IS NULL OR \"Rating\" IN (-1, 1)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.BlockJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.UserResponse).HasMaxLength(12);
        b.Property(x => x.Reason).HasMaxLength(1000);
        b.Property(x => x.ActorEmail).HasMaxLength(256);
        b.HasIndex(x => x.RunId, "IX_excel_ai_decisions_run");
        b.HasIndex(x => new { x.FactoryId, x.CreatedAt }, "IX_excel_ai_decisions_factory_created");
        b.HasOne<ExcelAiRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiActionConfiguration : IEntityTypeConfiguration<ExcelAiAction>
{
    public void Configure(EntityTypeBuilder<ExcelAiAction> b)
    {
        b.ToTable("excel_ai_actions", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_actions_type", "\"Type\" IN ('EXPORT','SIMULATE','APPLY_DRAFT')");
            t.HasCheckConstraint("CK_excel_ai_actions_status", "\"Status\" IN ('DONE','PENDING_APPROVAL','APPROVED','REJECTED','FAILED')");
            t.HasCheckConstraint("CK_excel_ai_actions_payload", "jsonb_typeof(\"PayloadJson\") = 'object'");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Type).HasMaxLength(16).IsRequired();
        b.Property(x => x.TargetModule).HasMaxLength(64);
        b.Property(x => x.TargetId).HasMaxLength(64);
        b.Property(x => x.IdempotencyKey).HasMaxLength(100);
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.PayloadJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.DecidedByEmail).HasMaxLength(256);
        b.Property(x => x.Version).IsRowVersion();
        // A repeated click with the same key finds the first action instead of creating another.
        b.HasIndex(x => new { x.FactoryId, x.CreatedByUserId, x.IdempotencyKey }, "IX_excel_ai_actions_idempotency")
            .IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
        b.HasIndex(x => new { x.FactoryId, x.CreatedByUserId, x.CreatedAt }, "IX_excel_ai_actions_factory_user_created");
        b.HasIndex(x => x.RunId, "IX_excel_ai_actions_run");
        b.HasOne<ExcelAiRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiRulesetConfiguration : IEntityTypeConfiguration<ExcelAiRuleset>
{
    public void Configure(EntityTypeBuilder<ExcelAiRuleset> b)
    {
        b.ToTable("excel_ai_rulesets", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_rulesets_status", "\"Status\" IN ('PENDING_APPROVAL','ACTIVE','RETIRED','REJECTED')");
            t.HasCheckConstraint("CK_excel_ai_rulesets_version", "\"Version\" >= 1");
            t.HasCheckConstraint("CK_excel_ai_rulesets_params", "jsonb_typeof(\"ParamsJson\") = 'object'");
            // One prepares, another approves.
            t.HasCheckConstraint("CK_excel_ai_rulesets_separate_approver", "\"ApprovedByUserId\" IS NULL OR \"ApprovedByUserId\" <> \"CreatedByUserId\"");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.Property(x => x.ParamsJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.ChangeNote).HasMaxLength(500);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.ApprovedByEmail).HasMaxLength(256);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.Name, x.Version }, "IX_excel_ai_rulesets_factory_name_version").IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.Name }, "IX_excel_ai_rulesets_one_active").IsUnique().HasFilter("\"Status\" = 'ACTIVE'");
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiTemplateConfiguration : IEntityTypeConfiguration<ExcelAiTemplate>
{
    public void Configure(EntityTypeBuilder<ExcelAiTemplate> b)
    {
        b.ToTable("excel_ai_templates", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_templates_definition", "jsonb_typeof(\"DefinitionJson\") = 'object'");
            t.HasCheckConstraint("CK_excel_ai_templates_schedule", "\"ScheduleJson\" IS NULL OR jsonb_typeof(\"ScheduleJson\") = 'object'");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.OwnerEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.Property(x => x.DefinitionJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.ScheduleJson).HasColumnType("jsonb");
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.OwnerUserId, x.CreatedAt }, "IX_excel_ai_templates_factory_owner_created");
        b.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExcelAiSettingsConfiguration : IEntityTypeConfiguration<ExcelAiSettingsRecord>
{
    public void Configure(EntityTypeBuilder<ExcelAiSettingsRecord> b)
    {
        b.ToTable("excel_ai_settings", t =>
        {
            t.HasCheckConstraint("CK_excel_ai_settings_positive",
                "\"MaxFileMb\" > 0 AND \"SupervisorMaxFileMb\" > 0 AND \"MaxSheets\" > 0 AND \"MaxRows\" > 0 AND \"MaxColumns\" > 0 " +
                "AND \"MaxFilesPerSession\" > 0 AND \"DailyUploadsPerUser\" > 0 AND \"RetentionDays\" > 0 AND \"MaxSteps\" > 0 " +
                "AND \"MaxToolCalls\" > 0 AND \"DailyTokenBudget\" > 0");
            t.HasCheckConstraint("CK_excel_ai_settings_roles", "jsonb_typeof(\"DisabledRolesJson\") = 'array'");
        });
        b.HasKey(x => x.FactoryId);
        b.Property(x => x.DisabledRolesJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.UpdatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasOne<Factory>().WithOne().HasForeignKey<ExcelAiSettingsRecord>(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}
