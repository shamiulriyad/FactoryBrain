using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExcelAi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "excel_ai_rulesets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    ParamsJson = table.Column<string>(type: "jsonb", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ChangeNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApprovedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_rulesets", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_rulesets_params", "jsonb_typeof(\"ParamsJson\") = 'object'");
                    table.CheckConstraint("CK_excel_ai_rulesets_separate_approver", "\"ApprovedByUserId\" IS NULL OR \"ApprovedByUserId\" <> \"CreatedByUserId\"");
                    table.CheckConstraint("CK_excel_ai_rulesets_status", "\"Status\" IN ('PENDING_APPROVAL','ACTIVE','RETIRED','REJECTED')");
                    table.CheckConstraint("CK_excel_ai_rulesets_version", "\"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_excel_ai_rulesets_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastActiveAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_sessions", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_sessions_status", "\"Status\" IN ('ACTIVE','DELETED')");
                    table.ForeignKey(
                        name: "FK_excel_ai_sessions_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_settings",
                columns: table => new
                {
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaxFileMb = table.Column<int>(type: "integer", nullable: false),
                    SupervisorMaxFileMb = table.Column<int>(type: "integer", nullable: false),
                    MaxSheets = table.Column<int>(type: "integer", nullable: false),
                    MaxRows = table.Column<int>(type: "integer", nullable: false),
                    MaxColumns = table.Column<int>(type: "integer", nullable: false),
                    MaxFilesPerSession = table.Column<int>(type: "integer", nullable: false),
                    DailyUploadsPerUser = table.Column<int>(type: "integer", nullable: false),
                    RetentionDays = table.Column<int>(type: "integer", nullable: false),
                    MaxSteps = table.Column<int>(type: "integer", nullable: false),
                    MaxToolCalls = table.Column<int>(type: "integer", nullable: false),
                    DailyTokenBudget = table.Column<int>(type: "integer", nullable: false),
                    DisabledRolesJson = table.Column<string>(type: "jsonb", nullable: false),
                    ViewerEphemeralUpload = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_settings", x => x.FactoryId);
                    table.CheckConstraint("CK_excel_ai_settings_positive", "\"MaxFileMb\" > 0 AND \"SupervisorMaxFileMb\" > 0 AND \"MaxSheets\" > 0 AND \"MaxRows\" > 0 AND \"MaxColumns\" > 0 AND \"MaxFilesPerSession\" > 0 AND \"DailyUploadsPerUser\" > 0 AND \"RetentionDays\" > 0 AND \"MaxSteps\" > 0 AND \"MaxToolCalls\" > 0 AND \"DailyTokenBudget\" > 0");
                    table.CheckConstraint("CK_excel_ai_settings_roles", "jsonb_typeof(\"DisabledRolesJson\") = 'array'");
                    table.ForeignKey(
                        name: "FK_excel_ai_settings_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_templates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DefinitionJson = table.Column<string>(type: "jsonb", nullable: false),
                    ScheduleJson = table.Column<string>(type: "jsonb", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_templates", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_templates_definition", "jsonb_typeof(\"DefinitionJson\") = 'object'");
                    table.CheckConstraint("CK_excel_ai_templates_schedule", "\"ScheduleJson\" IS NULL OR jsonb_typeof(\"ScheduleJson\") = 'object'");
                    table.ForeignKey(
                        name: "FK_excel_ai_templates_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_datasets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    FileHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    DataKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    SheetsJson = table.Column<string>(type: "jsonb", nullable: false),
                    ProfileJson = table.Column<string>(type: "jsonb", nullable: false),
                    MappingJson = table.Column<string>(type: "jsonb", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RejectCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_datasets", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_datasets_deleted", "\"Status\" <> 'DELETED' OR (\"StorageKey\" IS NULL AND \"DataKey\" IS NULL AND \"DeletedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_excel_ai_datasets_mapping", "jsonb_typeof(\"MappingJson\") = 'object'");
                    table.CheckConstraint("CK_excel_ai_datasets_origin", "\"Origin\" IN ('EXTERNAL','INTERNAL_SNAPSHOT')");
                    table.CheckConstraint("CK_excel_ai_datasets_profile", "jsonb_typeof(\"ProfileJson\") = 'object'");
                    table.CheckConstraint("CK_excel_ai_datasets_sheets", "jsonb_typeof(\"SheetsJson\") = 'array'");
                    table.CheckConstraint("CK_excel_ai_datasets_size", "\"SizeBytes\" >= 0");
                    table.CheckConstraint("CK_excel_ai_datasets_snapshot", "(\"Origin\" = 'INTERNAL_SNAPSHOT' AND ((\"SnapshotJson\" IS NOT NULL AND jsonb_typeof(\"SnapshotJson\") = 'object') OR \"Status\" = 'DELETED')) OR (\"Origin\" = 'EXTERNAL' AND \"SnapshotJson\" IS NULL)");
                    table.CheckConstraint("CK_excel_ai_datasets_status", "\"Status\" IN ('AWAITING_UPLOAD','PARSING','MAPPING_NEEDED','READY','REJECTED','DELETED')");
                    table.ForeignKey(
                        name: "FK_excel_ai_datasets_excel_ai_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "excel_ai_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_excel_ai_datasets_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    ContentJson = table.Column<string>(type: "jsonb", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_messages", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_messages_content", "jsonb_typeof(\"ContentJson\") = 'object'");
                    table.CheckConstraint("CK_excel_ai_messages_role", "\"Role\" IN ('USER','ASSISTANT')");
                    table.ForeignKey(
                        name: "FK_excel_ai_messages_excel_ai_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "excel_ai_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_excel_ai_messages_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModelProvider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ModelName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    PromptVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RulesetId = table.Column<Guid>(type: "uuid", nullable: true),
                    RulesetVersion = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StepCount = table.Column<int>(type: "integer", nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: true),
                    OutputTokens = table.Column<int>(type: "integer", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_runs", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_runs_status", "\"Status\" IN ('QUEUED','RUNNING','SUCCEEDED','FAILED','CANCELLED')");
                    table.CheckConstraint("CK_excel_ai_runs_steps", "\"StepCount\" >= 0");
                    table.ForeignKey(
                        name: "FK_excel_ai_runs_excel_ai_rulesets_RulesetId",
                        column: x => x.RulesetId,
                        principalTable: "excel_ai_rulesets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_excel_ai_runs_excel_ai_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "excel_ai_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_excel_ai_runs_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_actions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: true),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TargetModule = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TargetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_actions", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_actions_payload", "jsonb_typeof(\"PayloadJson\") = 'object'");
                    table.CheckConstraint("CK_excel_ai_actions_status", "\"Status\" IN ('DONE','PENDING_APPROVAL','APPROVED','REJECTED','FAILED')");
                    table.CheckConstraint("CK_excel_ai_actions_type", "\"Type\" IN ('EXPORT','SIMULATE','APPLY_DRAFT')");
                    table.ForeignKey(
                        name: "FK_excel_ai_actions_excel_ai_runs_RunId",
                        column: x => x.RunId,
                        principalTable: "excel_ai_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_excel_ai_actions_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_decisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    BlockJson = table.Column<string>(type: "jsonb", nullable: false),
                    UserResponse = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    Rating = table.Column<int>(type: "integer", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_decisions", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_decisions_rating", "\"Rating\" IS NULL OR \"Rating\" IN (-1, 1)");
                    table.CheckConstraint("CK_excel_ai_decisions_response", "\"UserResponse\" IS NULL OR \"UserResponse\" IN ('ACCEPTED','MODIFIED','REJECTED')");
                    table.ForeignKey(
                        name: "FK_excel_ai_decisions_excel_ai_runs_RunId",
                        column: x => x.RunId,
                        principalTable: "excel_ai_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_excel_ai_decisions_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excel_ai_run_steps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Idx = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    ToolName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    InputRedactedJson = table.Column<string>(type: "jsonb", nullable: false),
                    OutputJson = table.Column<string>(type: "jsonb", nullable: true),
                    DurationMs = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excel_ai_run_steps", x => x.Id);
                    table.CheckConstraint("CK_excel_ai_run_steps_idx", "\"Idx\" >= 0");
                    table.CheckConstraint("CK_excel_ai_run_steps_input", "jsonb_typeof(\"InputRedactedJson\") = 'object'");
                    table.CheckConstraint("CK_excel_ai_run_steps_status", "\"Status\" IN ('OK','ERROR','DENIED')");
                    table.CheckConstraint("CK_excel_ai_run_steps_type", "\"Type\" IN ('PLAN','TOOL','VALIDATE','ANSWER','CLARIFY','ERROR')");
                    table.ForeignKey(
                        name: "FK_excel_ai_run_steps_excel_ai_runs_RunId",
                        column: x => x.RunId,
                        principalTable: "excel_ai_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_actions_factory_user_created",
                table: "excel_ai_actions",
                columns: new[] { "FactoryId", "CreatedByUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_actions_idempotency",
                table: "excel_ai_actions",
                columns: new[] { "FactoryId", "CreatedByUserId", "IdempotencyKey" },
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_actions_run",
                table: "excel_ai_actions",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_datasets_expires",
                table: "excel_ai_datasets",
                column: "ExpiresAt",
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_datasets_factory_owner_created",
                table: "excel_ai_datasets",
                columns: new[] { "FactoryId", "OwnerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_datasets_session",
                table: "excel_ai_datasets",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_decisions_factory_created",
                table: "excel_ai_decisions",
                columns: new[] { "FactoryId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_decisions_run",
                table: "excel_ai_decisions",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_messages_factory",
                table: "excel_ai_messages",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_messages_run",
                table: "excel_ai_messages",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_messages_session_created",
                table: "excel_ai_messages",
                columns: new[] { "SessionId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_rulesets_factory_name_version",
                table: "excel_ai_rulesets",
                columns: new[] { "FactoryId", "Name", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_rulesets_one_active",
                table: "excel_ai_rulesets",
                columns: new[] { "FactoryId", "Name" },
                unique: true,
                filter: "\"Status\" = 'ACTIVE'");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_run_steps_run_idx",
                table: "excel_ai_run_steps",
                columns: new[] { "RunId", "Idx" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_runs_RulesetId",
                table: "excel_ai_runs",
                column: "RulesetId");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_runs_factory_user_started",
                table: "excel_ai_runs",
                columns: new[] { "FactoryId", "UserId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_runs_open",
                table: "excel_ai_runs",
                column: "Status",
                filter: "\"Status\" IN ('QUEUED','RUNNING')");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_runs_session",
                table: "excel_ai_runs",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_sessions_factory_last_active",
                table: "excel_ai_sessions",
                columns: new[] { "FactoryId", "LastActiveAt" });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_sessions_factory_user_created",
                table: "excel_ai_sessions",
                columns: new[] { "FactoryId", "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_excel_ai_templates_factory_owner_created",
                table: "excel_ai_templates",
                columns: new[] { "FactoryId", "OwnerUserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "excel_ai_actions");

            migrationBuilder.DropTable(
                name: "excel_ai_datasets");

            migrationBuilder.DropTable(
                name: "excel_ai_decisions");

            migrationBuilder.DropTable(
                name: "excel_ai_messages");

            migrationBuilder.DropTable(
                name: "excel_ai_run_steps");

            migrationBuilder.DropTable(
                name: "excel_ai_settings");

            migrationBuilder.DropTable(
                name: "excel_ai_templates");

            migrationBuilder.DropTable(
                name: "excel_ai_runs");

            migrationBuilder.DropTable(
                name: "excel_ai_rulesets");

            migrationBuilder.DropTable(
                name: "excel_ai_sessions");
        }
    }
}
