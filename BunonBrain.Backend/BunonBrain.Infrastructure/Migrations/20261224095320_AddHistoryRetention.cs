using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHistoryRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "machine_telemetry_daily",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FactoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    MachineId = table.Column<Guid>(type: "uuid", nullable: true),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    SourceType = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Messages = table.Column<long>(type: "bigint", nullable: false),
                    ErrorMessages = table.Column<long>(type: "bigint", nullable: false),
                    PowerCount = table.Column<long>(type: "bigint", nullable: false),
                    PowerSum = table.Column<double>(type: "double precision", nullable: true),
                    PowerMin = table.Column<double>(type: "double precision", nullable: true),
                    PowerMax = table.Column<double>(type: "double precision", nullable: true),
                    CurrentCount = table.Column<long>(type: "bigint", nullable: false),
                    CurrentSum = table.Column<double>(type: "double precision", nullable: true),
                    CurrentMin = table.Column<double>(type: "double precision", nullable: true),
                    CurrentMax = table.Column<double>(type: "double precision", nullable: true),
                    TemperatureCount = table.Column<long>(type: "bigint", nullable: false),
                    TemperatureSum = table.Column<double>(type: "double precision", nullable: true),
                    TemperatureMin = table.Column<double>(type: "double precision", nullable: true),
                    TemperatureMax = table.Column<double>(type: "double precision", nullable: true),
                    VibrationCount = table.Column<long>(type: "bigint", nullable: false),
                    VibrationSum = table.Column<double>(type: "double precision", nullable: true),
                    VibrationMin = table.Column<double>(type: "double precision", nullable: true),
                    VibrationMax = table.Column<double>(type: "double precision", nullable: true),
                    FirstAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    LastAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_machine_telemetry_daily", x => x.Id);
                    table.CheckConstraint("CK_machine_telemetry_daily_source", "\"SourceType\" IN ('REAL','SIMULATED')");
                    table.ForeignKey(
                        name: "FK_machine_telemetry_daily_devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_machine_telemetry_daily_factories_FactoryId",
                        column: x => x.FactoryId,
                        principalTable: "factories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_notifications_UserId_CreatedAt",
                table: "user_notifications",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_rfid_read_events_FactoryId_OccurredAt",
                table: "rfid_read_events",
                columns: new[] { "FactoryId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_production_exceptions_FactoryId_DetectedAt",
                table: "production_exceptions",
                columns: new[] { "FactoryId", "DetectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_inquiries_CreatedAt",
                table: "inquiries",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_FactoryId_OccurredAt",
                table: "audit_log",
                columns: new[] { "FactoryId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_attendance_corrections_FactoryId_RequestedAt",
                table: "attendance_corrections",
                columns: new[] { "FactoryId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_approvals_FactoryId_CreatedAt",
                table: "approvals",
                columns: new[] { "FactoryId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_machine_telemetry_daily_FactoryId",
                table: "machine_telemetry_daily",
                column: "FactoryId");

            migrationBuilder.CreateIndex(
                name: "IX_machine_telemetry_daily_MachineId_Day",
                table: "machine_telemetry_daily",
                columns: new[] { "MachineId", "Day" });

            migrationBuilder.CreateIndex(
                name: "UX_machine_telemetry_daily",
                table: "machine_telemetry_daily",
                columns: new[] { "DeviceId", "MachineId", "Day", "SourceType" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "machine_telemetry_daily");

            migrationBuilder.DropIndex(
                name: "IX_user_notifications_UserId_CreatedAt",
                table: "user_notifications");

            migrationBuilder.DropIndex(
                name: "IX_rfid_read_events_FactoryId_OccurredAt",
                table: "rfid_read_events");

            migrationBuilder.DropIndex(
                name: "IX_production_exceptions_FactoryId_DetectedAt",
                table: "production_exceptions");

            migrationBuilder.DropIndex(
                name: "IX_inquiries_CreatedAt",
                table: "inquiries");

            migrationBuilder.DropIndex(
                name: "IX_audit_log_FactoryId_OccurredAt",
                table: "audit_log");

            migrationBuilder.DropIndex(
                name: "IX_attendance_corrections_FactoryId_RequestedAt",
                table: "attendance_corrections");

            migrationBuilder.DropIndex(
                name: "IX_approvals_FactoryId_CreatedAt",
                table: "approvals");
        }
    }
}
