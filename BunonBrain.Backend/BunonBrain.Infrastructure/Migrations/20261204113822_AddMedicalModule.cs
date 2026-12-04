using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMedicalModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "medical_ref_seq");

            migrationBuilder.CreateTable(
                name: "med_appointments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    PreferredDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ScheduledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DurationMinutes = table.Column<int>(type: "integer", nullable: false),
                    ClinicianUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClinicianEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    RequestedBySelf = table.Column<bool>(type: "boolean", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RequestedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RescheduleCount = table.Column<int>(type: "integer", nullable: false),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: true),
                    FollowUpId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReminderSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_appointments", x => x.Id);
                    table.CheckConstraint("CK_med_appointments_duration", "\"DurationMinutes\" BETWEEN 5 AND 240");
                    table.CheckConstraint("CK_med_appointments_kind", "\"Kind\" IN ('CONSULTATION','FOLLOW_UP','CHECKUP','ASSISTANCE')");
                    table.CheckConstraint("CK_med_appointments_scheduled", "\"Status\" IN ('REQUESTED','CANCELLED') OR \"ScheduledAt\" IS NOT NULL");
                    table.CheckConstraint("CK_med_appointments_status", "\"Status\" IN ('REQUESTED','SCHEDULED','CHECKED_IN','COMPLETED','CANCELLED','NO_SHOW')");
                    table.ForeignKey(
                        name: "FK_med_appointments_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_appointments_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_audit_log",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ActorRole = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EntityId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: true),
                    FromState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ToState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_audit_log", x => x.Id);
                    table.ForeignKey(
                        name: "FK_med_audit_log_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_awareness_content",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TitleBn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TitleEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    BodyBn = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    BodyEn = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_awareness_content", x => x.Id);
                    table.CheckConstraint("CK_med_awareness_content_category", "\"Category\" IN ('HYGIENE','NUTRITION','HEAT_STRESS','POSTURE','RESPIRATORY','WOMENS_HEALTH','MENTAL_WELLBEING','FIRST_AID','OTHER')");
                    table.ForeignKey(
                        name: "FK_med_awareness_content_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_checkup_campaigns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_checkup_campaigns", x => x.Id);
                    table.CheckConstraint("CK_med_checkup_campaigns_dates", "\"EndDate\" >= \"StartDate\"");
                    table.CheckConstraint("CK_med_checkup_campaigns_kind", "\"Kind\" IN ('GENERAL','BP_SCREENING','EYE','ANAEMIA','WOMEN_HEALTH','DENTAL','HEARING','OTHER')");
                    table.CheckConstraint("CK_med_checkup_campaigns_status", "\"Status\" IN ('PLANNED','IN_PROGRESS','COMPLETED','CANCELLED')");
                    table.ForeignKey(
                        name: "FK_med_checkup_campaigns_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_complaints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsAnonymous = table.Column<bool>(type: "boolean", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Priority = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EscalationLevel = table.Column<int>(type: "integer", nullable: false),
                    AssignedToUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AssignedToEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Resolution = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FeedbackRating = table.Column<int>(type: "integer", nullable: true),
                    Feedback = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SubmittedVia = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    SubmittedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_complaints", x => x.Id);
                    table.CheckConstraint("CK_med_complaints_anonymous", "NOT \"IsAnonymous\" OR (\"WorkerId\" IS NULL AND \"SubmittedByUserId\" IS NULL)");
                    table.CheckConstraint("CK_med_complaints_kind", "\"Kind\" IN ('SERVICE_COMPLAINT','MEDICAL_ASSISTANCE','WELFARE_ASSISTANCE','FEEDBACK')");
                    table.CheckConstraint("CK_med_complaints_priority", "\"Priority\" IN ('NORMAL','HIGH')");
                    table.CheckConstraint("CK_med_complaints_rating", "\"FeedbackRating\" IS NULL OR \"FeedbackRating\" BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_med_complaints_status", "\"Status\" IN ('SUBMITTED','ASSIGNED','INVESTIGATING','RESOLVED','CLOSED')");
                    table.CheckConstraint("CK_med_complaints_via", "\"SubmittedVia\" IN ('SELF','STAFF')");
                    table.ForeignKey(
                        name: "FK_med_complaints_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_complaints_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_consents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Granted = table.Column<bool>(type: "boolean", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecordedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WithdrawnByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_consents", x => x.Id);
                    table.CheckConstraint("CK_med_consents_kind", "\"Kind\" IN ('TREATMENT','DATA_SHARING','REFERRAL_SHARING','CHECKUP')");
                    table.ForeignKey(
                        name: "FK_med_consents_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_consents_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_documents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: true),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    CurrentRevision = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_documents", x => x.Id);
                    table.CheckConstraint("CK_med_documents_decided", "\"Status\" NOT IN ('APPROVED','REJECTED') OR (\"DecidedByEmail\" IS NOT NULL AND \"DecidedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_med_documents_status", "\"Status\" IN ('DRAFT','SUBMITTED','APPROVED','REJECTED')");
                    table.ForeignKey(
                        name: "FK_med_documents_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_documents_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_emergencies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: true),
                    PersonDescription = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LineId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    EmergencyType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Severity = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReportedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReportedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReportedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ReporterPhone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ResponderUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResponderEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    AcknowledgedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OnSceneAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FirstAidGiven = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ClosureNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferralId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_emergencies", x => x.Id);
                    table.CheckConstraint("CK_med_emergencies_person", "\"WorkerId\" IS NOT NULL OR \"PersonDescription\" IS NOT NULL");
                    table.CheckConstraint("CK_med_emergencies_severity", "\"Severity\" IS NULL OR \"Severity\" IN ('MINOR','MODERATE','SEVERE','CRITICAL')");
                    table.CheckConstraint("CK_med_emergencies_status", "\"Status\" IN ('REPORTED','ACKNOWLEDGED','RESPONDING','ON_SCENE','TREATED_ON_SITE','TRANSFERRED','CLOSED','CANCELLED')");
                    table.CheckConstraint("CK_med_emergencies_type", "\"EmergencyType\" IN ('INJURY','FAINTING','BURN','CHEMICAL','BREATHING','CHEST_PAIN','ELECTRIC_SHOCK','BLEEDING','HEAT_STROKE','OTHER')");
                    table.ForeignKey(
                        name: "FK_med_emergencies_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_emergencies_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_follow_ups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    AppointmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompletedVisitId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_follow_ups", x => x.Id);
                    table.CheckConstraint("CK_med_follow_ups_source", "\"SourceType\" IN ('VISIT','CHECKUP','EMERGENCY','REFERRAL','OCCUPATIONAL','OTHER')");
                    table.CheckConstraint("CK_med_follow_ups_status", "\"Status\" IN ('PENDING','SCHEDULED','DONE','MISSED','CANCELLED')");
                    table.ForeignKey(
                        name: "FK_med_follow_ups_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_follow_ups_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_hospitals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Kind = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    EmergencyPhone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    DistanceKm = table.Column<decimal>(type: "numeric(6,1)", precision: 6, scale: 1, nullable: true),
                    Services = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_hospitals", x => x.Id);
                    table.CheckConstraint("CK_med_hospitals_kind", "\"Kind\" IN ('GOVERNMENT','PRIVATE','NGO','SPECIALIST')");
                    table.ForeignKey(
                        name: "FK_med_hospitals_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_medicines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    GenericName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    BrandName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Strength = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Form = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    MinimumStock = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_medicines", x => x.Id);
                    table.CheckConstraint("CK_med_medicines_form", "\"Form\" IN ('TABLET','CAPSULE','SYRUP','SUSPENSION','INJECTION','OINTMENT','CREAM','DROPS','INHALER','SACHET','SOLUTION','DRESSING','OTHER')");
                    table.CheckConstraint("CK_med_medicines_minimum", "\"MinimumStock\" >= 0");
                    table.ForeignKey(
                        name: "FK_med_medicines_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_occupational_incidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LineId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    BodyPart = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Severity = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    LostDays = table.Column<int>(type: "integer", nullable: true),
                    ExposureLevel = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    ExposureUnit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    RootCause = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EmergencyId = table.Column<Guid>(type: "uuid", nullable: true),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReportedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_occupational_incidents", x => x.Id);
                    table.CheckConstraint("CK_med_occupational_incidents_kind", "\"Kind\" IN ('INJURY','ACCIDENT','HEAT_EXPOSURE','CHEMICAL_EXPOSURE','NOISE_EXPOSURE','DUST_EXPOSURE','REPETITIVE_STRAIN','NEAR_MISS')");
                    table.CheckConstraint("CK_med_occupational_incidents_lost_days", "\"LostDays\" IS NULL OR \"LostDays\" >= 0");
                    table.CheckConstraint("CK_med_occupational_incidents_severity", "\"Severity\" IN ('MINOR','MODERATE','SEVERE')");
                    table.CheckConstraint("CK_med_occupational_incidents_status", "\"Status\" IN ('REPORTED','INVESTIGATING','ACTION_PLANNED','CLOSED')");
                    table.ForeignKey(
                        name: "FK_med_occupational_incidents_departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_occupational_incidents_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_occupational_incidents_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_profiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    BloodGroup = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    Allergies = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ChronicConditions = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CurrentMedications = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PastHistory = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Disabilities = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_profiles", x => x.Id);
                    table.CheckConstraint("CK_med_profiles_blood_group", "\"BloodGroup\" IS NULL OR \"BloodGroup\" IN ('A+','A-','B+','B-','AB+','AB-','O+','O-')");
                    table.ForeignKey(
                        name: "FK_med_profiles_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_profiles_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_visits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ArrivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ChiefComplaint = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ClinicalNotes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Diagnosis = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TreatmentPlan = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    AppointmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmergencyId = table.Column<Guid>(type: "uuid", nullable: true),
                    FollowUpId = table.Column<Guid>(type: "uuid", nullable: true),
                    RegisteredByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RegisteredByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ClinicianUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClinicianEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ConsultationStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_visits", x => x.Id);
                    table.CheckConstraint("CK_med_visits_completed", "\"Status\" <> 'COMPLETED' OR (\"Diagnosis\" IS NOT NULL AND \"Outcome\" IS NOT NULL AND \"ClinicianEmail\" IS NOT NULL)");
                    table.CheckConstraint("CK_med_visits_outcome", "\"Outcome\" IS NULL OR \"Outcome\" IN ('RETURNED_TO_WORK','REST_AT_CENTRE','SENT_HOME','REFERRED','OTHER')");
                    table.CheckConstraint("CK_med_visits_status", "\"Status\" IN ('REGISTERED','ASSESSED','IN_CONSULTATION','COMPLETED','CANCELLED')");
                    table.CheckConstraint("CK_med_visits_type", "\"VisitType\" IN ('WALK_IN','APPOINTMENT','EMERGENCY','FOLLOW_UP','CHECKUP')");
                    table.ForeignKey(
                        name: "FK_med_visits_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_visits_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_awareness_campaigns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SessionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Location = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Facilitator = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    TargetDepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_awareness_campaigns", x => x.Id);
                    table.CheckConstraint("CK_med_awareness_campaigns_category", "\"Category\" IN ('HYGIENE','NUTRITION','HEAT_STRESS','POSTURE','RESPIRATORY','WOMENS_HEALTH','MENTAL_WELLBEING','FIRST_AID','OTHER')");
                    table.CheckConstraint("CK_med_awareness_campaigns_status", "\"Status\" IN ('PLANNED','HELD','CANCELLED')");
                    table.ForeignKey(
                        name: "FK_med_awareness_campaigns_departments_TargetDepartmentId",
                        column: x => x.TargetDepartmentId,
                        principalTable: "departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_awareness_campaigns_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_awareness_campaigns_med_awareness_content_ContentId",
                        column: x => x.ContentId,
                        principalTable: "med_awareness_content",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_checkup_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampaignId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduledOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    SystolicBp = table.Column<int>(type: "integer", nullable: true),
                    DiastolicBp = table.Column<int>(type: "integer", nullable: true),
                    PulseBpm = table.Column<int>(type: "integer", nullable: true),
                    TemperatureC = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    HeightCm = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: true),
                    WeightKg = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: true),
                    Bmi = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    VisionLeft = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    VisionRight = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    HemoglobinGdl = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    BloodSugarMmol = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    ExaminationFindings = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    MeasuredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    MeasuredByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Result = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ReviewNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    FollowUpId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_checkup_records", x => x.Id);
                    table.CheckConstraint("CK_med_checkup_records_result", "\"Result\" IS NULL OR \"Result\" IN ('NORMAL','NEEDS_FOLLOW_UP','REFER')");
                    table.CheckConstraint("CK_med_checkup_records_reviewed", "\"Status\" <> 'REVIEWED' OR (\"Result\" IS NOT NULL AND \"ReviewedByEmail\" IS NOT NULL)");
                    table.CheckConstraint("CK_med_checkup_records_status", "\"Status\" IN ('SCHEDULED','MEASURED','REVIEWED','ABSENT')");
                    table.ForeignKey(
                        name: "FK_med_checkup_records_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_checkup_records_med_checkup_campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "med_checkup_campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_checkup_records_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_complaint_updates",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ComplaintId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    FromStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ToStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ActorEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_complaint_updates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_med_complaint_updates_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_complaint_updates_med_complaints_ComplaintId",
                        column: x => x.ComplaintId,
                        principalTable: "med_complaints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_document_revisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    ContentJson = table.Column<string>(type: "text", nullable: true),
                    StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_document_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_med_document_revisions_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_document_revisions_med_documents_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "med_documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_emergency_events",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    EmergencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    FromStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ToStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_emergency_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_med_emergency_events_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_emergency_events_med_emergencies_EmergencyId",
                        column: x => x.EmergencyId,
                        principalTable: "med_emergencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_settings",
                columns: table => new
                {
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClinicOpensAt = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    ClinicClosesAt = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    AppointmentMinutes = table.Column<int>(type: "integer", nullable: false),
                    ExpiryAlertDays = table.Column<int>(type: "integer", nullable: false),
                    AmbulancePhone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    MedicalCentrePhone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    NearestHospitalId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmergencyFallback = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_settings", x => x.FactoryId);
                    table.CheckConstraint("CK_med_settings_expiry_days", "\"ExpiryAlertDays\" BETWEEN 1 AND 365");
                    table.CheckConstraint("CK_med_settings_minutes", "\"AppointmentMinutes\" BETWEEN 5 AND 120");
                    table.ForeignKey(
                        name: "FK_med_settings_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_settings_med_hospitals_NearestHospitalId",
                        column: x => x.NearestHospitalId,
                        principalTable: "med_hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_medicine_batches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    MedicineId = table.Column<Guid>(type: "uuid", nullable: false),
                    BatchNumber = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ExpiryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Supplier = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    UnitCost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    ReceivedQuantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    QuantityOnHand = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ReceivedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_medicine_batches", x => x.Id);
                    table.CheckConstraint("CK_med_medicine_batches_quantities", "\"ReceivedQuantity\" > 0 AND \"QuantityOnHand\" >= 0");
                    table.ForeignKey(
                        name: "FK_med_medicine_batches_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_medicine_batches_med_medicines_MedicineId",
                        column: x => x.MedicineId,
                        principalTable: "med_medicines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_corrective_actions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IncidentId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Owner = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    DoneAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DoneByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_corrective_actions", x => x.Id);
                    table.CheckConstraint("CK_med_corrective_actions_status", "\"Status\" IN ('OPEN','DONE')");
                    table.ForeignKey(
                        name: "FK_med_corrective_actions_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_corrective_actions_med_occupational_incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalTable: "med_occupational_incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_assessments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    TemperatureC = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    PulseBpm = table.Column<int>(type: "integer", nullable: true),
                    SystolicBp = table.Column<int>(type: "integer", nullable: true),
                    DiastolicBp = table.Column<int>(type: "integer", nullable: true),
                    RespiratoryRate = table.Column<int>(type: "integer", nullable: true),
                    SpO2 = table.Column<int>(type: "integer", nullable: true),
                    WeightKg = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: true),
                    HeightCm = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: true),
                    PainScore = table.Column<int>(type: "integer", nullable: true),
                    Triage = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecordedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_assessments", x => x.Id);
                    table.CheckConstraint("CK_med_assessments_ranges", "(\"TemperatureC\" IS NULL OR \"TemperatureC\" BETWEEN 30 AND 45) AND (\"PulseBpm\" IS NULL OR \"PulseBpm\" BETWEEN 20 AND 250) AND (\"SystolicBp\" IS NULL OR \"SystolicBp\" BETWEEN 50 AND 260) AND (\"DiastolicBp\" IS NULL OR \"DiastolicBp\" BETWEEN 30 AND 160) AND (\"SpO2\" IS NULL OR \"SpO2\" BETWEEN 50 AND 100) AND (\"PainScore\" IS NULL OR \"PainScore\" BETWEEN 0 AND 10)");
                    table.CheckConstraint("CK_med_assessments_triage", "\"Triage\" IN ('ROUTINE','URGENT','EMERGENCY')");
                    table.ForeignKey(
                        name: "FK_med_assessments_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_assessments_med_visits_VisitId",
                        column: x => x.VisitId,
                        principalTable: "med_visits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_assessments_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_prescriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PrescriberUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    PrescriberEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    FinalizedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_prescriptions", x => x.Id);
                    table.CheckConstraint("CK_med_prescriptions_signed", "\"Status\" IN ('DRAFT','CANCELLED') OR (\"PrescriberEmail\" IS NOT NULL AND \"FinalizedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_med_prescriptions_status", "\"Status\" IN ('DRAFT','FINALIZED','PARTIALLY_DISPENSED','DISPENSED','CANCELLED')");
                    table.ForeignKey(
                        name: "FK_med_prescriptions_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_prescriptions_med_visits_VisitId",
                        column: x => x.VisitId,
                        principalTable: "med_visits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_prescriptions_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_referrals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Reference = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    HospitalId = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmergencyId = table.Column<Guid>(type: "uuid", nullable: true),
                    Urgency = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ClinicalSummary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Transport = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Escort = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    AppointmentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    HospitalVisitDate = table.Column<DateOnly>(type: "date", nullable: true),
                    HospitalFindings = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    FollowUpId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferredByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferredByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CoordinatorEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_referrals", x => x.Id);
                    table.CheckConstraint("CK_med_referrals_status", "\"Status\" IN ('REQUESTED','ARRANGED','AT_HOSPITAL','ADMITTED','RETURNED','CLOSED','CANCELLED')");
                    table.CheckConstraint("CK_med_referrals_urgency", "\"Urgency\" IN ('ROUTINE','URGENT','EMERGENCY')");
                    table.ForeignKey(
                        name: "FK_med_referrals_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_referrals_med_emergencies_EmergencyId",
                        column: x => x.EmergencyId,
                        principalTable: "med_emergencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_referrals_med_hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "med_hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_referrals_med_visits_VisitId",
                        column: x => x.VisitId,
                        principalTable: "med_visits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_referrals_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_awareness_participation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampaignId = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Attended = table.Column<bool>(type: "boolean", nullable: false),
                    Rating = table.Column<int>(type: "integer", nullable: true),
                    Feedback = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_awareness_participation", x => x.Id);
                    table.CheckConstraint("CK_med_awareness_participation_rating", "\"Rating\" IS NULL OR \"Rating\" BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_med_awareness_participation_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_awareness_participation_med_awareness_campaigns_Campaig~",
                        column: x => x.CampaignId,
                        principalTable: "med_awareness_campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_awareness_participation_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_stock_transactions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    MedicineId = table.Column<Guid>(type: "uuid", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    BatchBalanceAfter = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DispensationId = table.Column<Guid>(type: "uuid", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_stock_transactions", x => x.Id);
                    table.CheckConstraint("CK_med_stock_transactions_balance", "\"BatchBalanceAfter\" >= 0");
                    table.CheckConstraint("CK_med_stock_transactions_kind", "\"Kind\" IN ('RECEIPT','DISPENSE','ADJUST_IN','ADJUST_OUT','EXPIRED_WRITE_OFF')");
                    table.CheckConstraint("CK_med_stock_transactions_sign", "(\"Kind\" IN ('RECEIPT','ADJUST_IN') AND \"Quantity\" > 0) OR (\"Kind\" IN ('DISPENSE','ADJUST_OUT','EXPIRED_WRITE_OFF') AND \"Quantity\" < 0)");
                    table.ForeignKey(
                        name: "FK_med_stock_transactions_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_stock_transactions_med_medicine_batches_BatchId",
                        column: x => x.BatchId,
                        principalTable: "med_medicine_batches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_stock_transactions_med_medicines_MedicineId",
                        column: x => x.MedicineId,
                        principalTable: "med_medicines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "med_prescription_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PrescriptionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    MedicineId = table.Column<Guid>(type: "uuid", nullable: true),
                    MedicineName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Dose = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Frequency = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    DurationDays = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Instructions = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DispensedQuantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_prescription_items", x => x.Id);
                    table.CheckConstraint("CK_med_prescription_items_dispensed", "\"DispensedQuantity\" >= 0 AND \"DispensedQuantity\" <= \"Quantity\"");
                    table.CheckConstraint("CK_med_prescription_items_quantity", "\"Quantity\" > 0 AND \"DurationDays\" BETWEEN 1 AND 365");
                    table.ForeignKey(
                        name: "FK_med_prescription_items_med_medicines_MedicineId",
                        column: x => x.MedicineId,
                        principalTable: "med_medicines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_prescription_items_med_prescriptions_PrescriptionId",
                        column: x => x.PrescriptionId,
                        principalTable: "med_prescriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "med_dispensations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrescriptionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrescriptionItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    MedicineId = table.Column<Guid>(type: "uuid", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    DispensedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DispensedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DispensedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_med_dispensations", x => x.Id);
                    table.CheckConstraint("CK_med_dispensations_quantity", "\"Quantity\" > 0");
                    table.ForeignKey(
                        name: "FK_med_dispensations_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_dispensations_med_medicine_batches_BatchId",
                        column: x => x.BatchId,
                        principalTable: "med_medicine_batches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_dispensations_med_medicines_MedicineId",
                        column: x => x.MedicineId,
                        principalTable: "med_medicines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_dispensations_med_prescription_items_PrescriptionItemId",
                        column: x => x.PrescriptionItemId,
                        principalTable: "med_prescription_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_dispensations_med_prescriptions_PrescriptionId",
                        column: x => x.PrescriptionId,
                        principalTable: "med_prescriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_med_dispensations_workers_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "workers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_med_appointments_FactoryId_ScheduledAt",
                table: "med_appointments",
                columns: new[] { "FactoryId", "ScheduledAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_appointments_FactoryId_Status",
                table: "med_appointments",
                columns: new[] { "FactoryId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_med_appointments_WorkerId",
                table: "med_appointments",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_assessments_FactoryId",
                table: "med_assessments",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_assessments_VisitId_RecordedAt",
                table: "med_assessments",
                columns: new[] { "VisitId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_assessments_WorkerId",
                table: "med_assessments",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_audit_log_EntityType_EntityId",
                table: "med_audit_log",
                columns: new[] { "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_med_audit_log_FactoryId_OccurredAt",
                table: "med_audit_log",
                columns: new[] { "FactoryId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_audit_log_WorkerId_OccurredAt",
                table: "med_audit_log",
                columns: new[] { "WorkerId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_awareness_campaigns_ContentId",
                table: "med_awareness_campaigns",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_med_awareness_campaigns_FactoryId_SessionDate",
                table: "med_awareness_campaigns",
                columns: new[] { "FactoryId", "SessionDate" });

            migrationBuilder.CreateIndex(
                name: "IX_med_awareness_campaigns_TargetDepartmentId",
                table: "med_awareness_campaigns",
                column: "TargetDepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_med_awareness_content_FactoryId_Category",
                table: "med_awareness_content",
                columns: new[] { "FactoryId", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_med_awareness_participation_CampaignId_WorkerId",
                table: "med_awareness_participation",
                columns: new[] { "CampaignId", "WorkerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_awareness_participation_FactoryId",
                table: "med_awareness_participation",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_awareness_participation_WorkerId",
                table: "med_awareness_participation",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_checkup_campaigns_FactoryId_StartDate",
                table: "med_checkup_campaigns",
                columns: new[] { "FactoryId", "StartDate" });

            migrationBuilder.CreateIndex(
                name: "IX_med_checkup_records_CampaignId_WorkerId",
                table: "med_checkup_records",
                columns: new[] { "CampaignId", "WorkerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_checkup_records_FactoryId_ScheduledOn",
                table: "med_checkup_records",
                columns: new[] { "FactoryId", "ScheduledOn" });

            migrationBuilder.CreateIndex(
                name: "IX_med_checkup_records_WorkerId",
                table: "med_checkup_records",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_complaint_updates_ComplaintId_At",
                table: "med_complaint_updates",
                columns: new[] { "ComplaintId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_med_complaint_updates_FactoryId",
                table: "med_complaint_updates",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_complaints_FactoryId_Status_CreatedAt",
                table: "med_complaints",
                columns: new[] { "FactoryId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_complaints_Reference",
                table: "med_complaints",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_complaints_WorkerId",
                table: "med_complaints",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_consents_FactoryId",
                table: "med_consents",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_consents_WorkerId_Kind",
                table: "med_consents",
                columns: new[] { "WorkerId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_med_corrective_actions_FactoryId",
                table: "med_corrective_actions",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_corrective_actions_IncidentId",
                table: "med_corrective_actions",
                column: "IncidentId");

            migrationBuilder.CreateIndex(
                name: "IX_med_dispensations_BatchId",
                table: "med_dispensations",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_med_dispensations_FactoryId_DispensedAt",
                table: "med_dispensations",
                columns: new[] { "FactoryId", "DispensedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_dispensations_MedicineId",
                table: "med_dispensations",
                column: "MedicineId");

            migrationBuilder.CreateIndex(
                name: "IX_med_dispensations_PrescriptionId",
                table: "med_dispensations",
                column: "PrescriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_med_dispensations_PrescriptionItemId",
                table: "med_dispensations",
                column: "PrescriptionItemId");

            migrationBuilder.CreateIndex(
                name: "IX_med_dispensations_WorkerId",
                table: "med_dispensations",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_document_revisions_DocumentId_Number",
                table: "med_document_revisions",
                columns: new[] { "DocumentId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_document_revisions_FactoryId",
                table: "med_document_revisions",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_documents_FactoryId_Kind_CreatedAt",
                table: "med_documents",
                columns: new[] { "FactoryId", "Kind", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_documents_Reference",
                table: "med_documents",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_documents_SourceType_SourceId",
                table: "med_documents",
                columns: new[] { "SourceType", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_med_documents_WorkerId",
                table: "med_documents",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_emergencies_FactoryId_Status_ReportedAt",
                table: "med_emergencies",
                columns: new[] { "FactoryId", "Status", "ReportedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_emergencies_Reference",
                table: "med_emergencies",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_emergencies_WorkerId",
                table: "med_emergencies",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_emergency_events_EmergencyId_At",
                table: "med_emergency_events",
                columns: new[] { "EmergencyId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_med_emergency_events_FactoryId",
                table: "med_emergency_events",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_follow_ups_FactoryId_Status_DueDate",
                table: "med_follow_ups",
                columns: new[] { "FactoryId", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_med_follow_ups_WorkerId",
                table: "med_follow_ups",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_hospitals_FactoryId_Name",
                table: "med_hospitals",
                columns: new[] { "FactoryId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_medicine_batches_FactoryId_ExpiryDate",
                table: "med_medicine_batches",
                columns: new[] { "FactoryId", "ExpiryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_med_medicine_batches_MedicineId_BatchNumber",
                table: "med_medicine_batches",
                columns: new[] { "MedicineId", "BatchNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_medicines_FactoryId_Code",
                table: "med_medicines",
                columns: new[] { "FactoryId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_occupational_incidents_DepartmentId",
                table: "med_occupational_incidents",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_med_occupational_incidents_FactoryId_OccurredAt",
                table: "med_occupational_incidents",
                columns: new[] { "FactoryId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_occupational_incidents_Reference",
                table: "med_occupational_incidents",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_occupational_incidents_WorkerId",
                table: "med_occupational_incidents",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_prescription_items_MedicineId",
                table: "med_prescription_items",
                column: "MedicineId");

            migrationBuilder.CreateIndex(
                name: "IX_med_prescription_items_PrescriptionId_Position",
                table: "med_prescription_items",
                columns: new[] { "PrescriptionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_prescriptions_FactoryId_Status_CreatedAt",
                table: "med_prescriptions",
                columns: new[] { "FactoryId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_prescriptions_Reference",
                table: "med_prescriptions",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_prescriptions_VisitId",
                table: "med_prescriptions",
                column: "VisitId");

            migrationBuilder.CreateIndex(
                name: "IX_med_prescriptions_WorkerId",
                table: "med_prescriptions",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_profiles_FactoryId",
                table: "med_profiles",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_med_profiles_WorkerId",
                table: "med_profiles",
                column: "WorkerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_referrals_EmergencyId",
                table: "med_referrals",
                column: "EmergencyId");

            migrationBuilder.CreateIndex(
                name: "IX_med_referrals_FactoryId_Status_CreatedAt",
                table: "med_referrals",
                columns: new[] { "FactoryId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_referrals_HospitalId",
                table: "med_referrals",
                column: "HospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_med_referrals_Reference",
                table: "med_referrals",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_referrals_VisitId",
                table: "med_referrals",
                column: "VisitId");

            migrationBuilder.CreateIndex(
                name: "IX_med_referrals_WorkerId",
                table: "med_referrals",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_med_settings_NearestHospitalId",
                table: "med_settings",
                column: "NearestHospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_med_stock_transactions_BatchId",
                table: "med_stock_transactions",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_med_stock_transactions_FactoryId_At",
                table: "med_stock_transactions",
                columns: new[] { "FactoryId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_med_stock_transactions_MedicineId_At",
                table: "med_stock_transactions",
                columns: new[] { "MedicineId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_med_visits_FactoryId_ArrivedAt",
                table: "med_visits",
                columns: new[] { "FactoryId", "ArrivedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_med_visits_FactoryId_Status",
                table: "med_visits",
                columns: new[] { "FactoryId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_med_visits_Reference",
                table: "med_visits",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_med_visits_WorkerId_ArrivedAt",
                table: "med_visits",
                columns: new[] { "WorkerId", "ArrivedAt" });

            // Clinical history, the stock ledger, dispensing, complaint timelines, document
            // revisions and the medical access log are append-only: corrections are new rows.
            migrationBuilder.Sql(@"
                CREATE OR REPLACE FUNCTION medical_history_reject_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'medical history table % is append-only (% refused)', TG_TABLE_NAME, TG_OP
                        USING ERRCODE = 'check_violation';
                END $$;
                CREATE TRIGGER med_assessments_no_update_delete BEFORE UPDATE OR DELETE ON med_assessments
                    FOR EACH ROW EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_assessments_no_truncate BEFORE TRUNCATE ON med_assessments
                    FOR EACH STATEMENT EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_emergency_events_no_update_delete BEFORE UPDATE OR DELETE ON med_emergency_events
                    FOR EACH ROW EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_emergency_events_no_truncate BEFORE TRUNCATE ON med_emergency_events
                    FOR EACH STATEMENT EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_stock_transactions_no_update_delete BEFORE UPDATE OR DELETE ON med_stock_transactions
                    FOR EACH ROW EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_stock_transactions_no_truncate BEFORE TRUNCATE ON med_stock_transactions
                    FOR EACH STATEMENT EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_dispensations_no_update_delete BEFORE UPDATE OR DELETE ON med_dispensations
                    FOR EACH ROW EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_dispensations_no_truncate BEFORE TRUNCATE ON med_dispensations
                    FOR EACH STATEMENT EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_complaint_updates_no_update_delete BEFORE UPDATE OR DELETE ON med_complaint_updates
                    FOR EACH ROW EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_complaint_updates_no_truncate BEFORE TRUNCATE ON med_complaint_updates
                    FOR EACH STATEMENT EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_document_revisions_no_update_delete BEFORE UPDATE OR DELETE ON med_document_revisions
                    FOR EACH ROW EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_document_revisions_no_truncate BEFORE TRUNCATE ON med_document_revisions
                    FOR EACH STATEMENT EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_audit_log_no_update_delete BEFORE UPDATE OR DELETE ON med_audit_log
                    FOR EACH ROW EXECUTE FUNCTION medical_history_reject_mutation();
                CREATE TRIGGER med_audit_log_no_truncate BEFORE TRUNCATE ON med_audit_log
                    FOR EACH STATEMENT EXECUTE FUNCTION medical_history_reject_mutation();
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP TRIGGER IF EXISTS med_assessments_no_update_delete ON med_assessments;
                DROP TRIGGER IF EXISTS med_assessments_no_truncate ON med_assessments;
                DROP TRIGGER IF EXISTS med_emergency_events_no_update_delete ON med_emergency_events;
                DROP TRIGGER IF EXISTS med_emergency_events_no_truncate ON med_emergency_events;
                DROP TRIGGER IF EXISTS med_stock_transactions_no_update_delete ON med_stock_transactions;
                DROP TRIGGER IF EXISTS med_stock_transactions_no_truncate ON med_stock_transactions;
                DROP TRIGGER IF EXISTS med_dispensations_no_update_delete ON med_dispensations;
                DROP TRIGGER IF EXISTS med_dispensations_no_truncate ON med_dispensations;
                DROP TRIGGER IF EXISTS med_complaint_updates_no_update_delete ON med_complaint_updates;
                DROP TRIGGER IF EXISTS med_complaint_updates_no_truncate ON med_complaint_updates;
                DROP TRIGGER IF EXISTS med_document_revisions_no_update_delete ON med_document_revisions;
                DROP TRIGGER IF EXISTS med_document_revisions_no_truncate ON med_document_revisions;
                DROP TRIGGER IF EXISTS med_audit_log_no_update_delete ON med_audit_log;
                DROP TRIGGER IF EXISTS med_audit_log_no_truncate ON med_audit_log;
            ");

            migrationBuilder.DropTable(
                name: "med_appointments");

            migrationBuilder.DropTable(
                name: "med_assessments");

            migrationBuilder.DropTable(
                name: "med_audit_log");

            migrationBuilder.DropTable(
                name: "med_awareness_participation");

            migrationBuilder.DropTable(
                name: "med_checkup_records");

            migrationBuilder.DropTable(
                name: "med_complaint_updates");

            migrationBuilder.DropTable(
                name: "med_consents");

            migrationBuilder.DropTable(
                name: "med_corrective_actions");

            migrationBuilder.DropTable(
                name: "med_dispensations");

            migrationBuilder.DropTable(
                name: "med_document_revisions");

            migrationBuilder.DropTable(
                name: "med_emergency_events");

            migrationBuilder.DropTable(
                name: "med_follow_ups");

            migrationBuilder.DropTable(
                name: "med_profiles");

            migrationBuilder.DropTable(
                name: "med_referrals");

            migrationBuilder.DropTable(
                name: "med_settings");

            migrationBuilder.DropTable(
                name: "med_stock_transactions");

            migrationBuilder.DropTable(
                name: "med_awareness_campaigns");

            migrationBuilder.DropTable(
                name: "med_checkup_campaigns");

            migrationBuilder.DropTable(
                name: "med_complaints");

            migrationBuilder.DropTable(
                name: "med_occupational_incidents");

            migrationBuilder.DropTable(
                name: "med_prescription_items");

            migrationBuilder.DropTable(
                name: "med_documents");

            migrationBuilder.DropTable(
                name: "med_emergencies");

            migrationBuilder.DropTable(
                name: "med_hospitals");

            migrationBuilder.DropTable(
                name: "med_medicine_batches");

            migrationBuilder.DropTable(
                name: "med_awareness_content");

            migrationBuilder.DropTable(
                name: "med_prescriptions");

            migrationBuilder.DropTable(
                name: "med_medicines");

            migrationBuilder.DropTable(
                name: "med_visits");

            migrationBuilder.DropSequence(
                name: "medical_ref_seq");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS medical_history_reject_mutation();");
        }
    }
}
