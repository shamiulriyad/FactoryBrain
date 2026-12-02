using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PartitionApprovalsInsightsAlertsByFactory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "FactoryId",
                table: "insights",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FactoryId",
                table: "floor_alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FactoryId",
                table: "approvals",
                type: "uuid",
                nullable: true);

            // Existing rows get the factory of what they are about. The column stays optional:
            // a row without a factory is platform-level (only a platform administrator sees it).
            migrationBuilder.Sql("""
                -- Approvals: a plan's activation, a live plan's change, a line-balance proposal (their line's factory),
                -- a QC follow-up (the inspection's factory).
                UPDATE approvals a SET "FactoryId" = l."FactoryId"
                FROM production_plans p JOIN production_lines l ON l."Id" = p."LineId"
                WHERE p."ActivationApprovalId" = a."Id" AND a."FactoryId" IS NULL;
                UPDATE approvals a SET "FactoryId" = l."FactoryId"
                FROM production_plan_changes c JOIN production_plans p ON p."Id" = c."PlanId" JOIN production_lines l ON l."Id" = p."LineId"
                WHERE c."ApprovalId" = a."Id" AND a."FactoryId" IS NULL;
                UPDATE approvals a SET "FactoryId" = l."FactoryId"
                FROM production_balance_proposals b JOIN production_lines l ON l."Id" = b."LineId"
                WHERE b."ApprovalId" = a."Id" AND a."FactoryId" IS NULL;
                UPDATE approvals a SET "FactoryId" = q."FactoryId"
                FROM qc_inspections q
                WHERE q."FollowUpApprovalId" = a."Id" AND a."FactoryId" IS NULL;
                -- Insights follow their approval; alerts their approval, else their insight.
                UPDATE insights i SET "FactoryId" = a."FactoryId"
                FROM approvals a WHERE a."InsightId" = i."Id" AND a."FactoryId" IS NOT NULL AND i."FactoryId" IS NULL;
                UPDATE floor_alerts f SET "FactoryId" = a."FactoryId"
                FROM approvals a WHERE f."ApprovalId" = a."Id" AND a."FactoryId" IS NOT NULL AND f."FactoryId" IS NULL;
                UPDATE floor_alerts f SET "FactoryId" = i."FactoryId"
                FROM insights i WHERE f."InsightId" = i."Id" AND i."FactoryId" IS NOT NULL AND f."FactoryId" IS NULL;
                """);
            // Everything older belonged to the single plant before factories: the default factory MAIN (when it exists).
            migrationBuilder.Sql("""
                UPDATE approvals SET "FactoryId" = (SELECT "Id" FROM factories WHERE "Code" = 'MAIN') WHERE "FactoryId" IS NULL;
                UPDATE insights SET "FactoryId" = (SELECT "Id" FROM factories WHERE "Code" = 'MAIN') WHERE "FactoryId" IS NULL;
                UPDATE floor_alerts SET "FactoryId" = (SELECT "Id" FROM factories WHERE "Code" = 'MAIN') WHERE "FactoryId" IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_insights_FactoryId_CreatedAt",
                table: "insights",
                columns: new[] { "FactoryId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_floor_alerts_FactoryId_CreatedAt",
                table: "floor_alerts",
                columns: new[] { "FactoryId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_approvals_FactoryId_Stage",
                table: "approvals",
                columns: new[] { "FactoryId", "Stage" });

            migrationBuilder.AddForeignKey(
                name: "FK_approvals_factories_FactoryId",
                table: "approvals",
                column: "FactoryId",
                principalTable: "factories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_floor_alerts_factories_FactoryId",
                table: "floor_alerts",
                column: "FactoryId",
                principalTable: "factories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_insights_factories_FactoryId",
                table: "insights",
                column: "FactoryId",
                principalTable: "factories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_approvals_factories_FactoryId",
                table: "approvals");

            migrationBuilder.DropForeignKey(
                name: "FK_floor_alerts_factories_FactoryId",
                table: "floor_alerts");

            migrationBuilder.DropForeignKey(
                name: "FK_insights_factories_FactoryId",
                table: "insights");

            migrationBuilder.DropIndex(
                name: "IX_insights_FactoryId_CreatedAt",
                table: "insights");

            migrationBuilder.DropIndex(
                name: "IX_floor_alerts_FactoryId_CreatedAt",
                table: "floor_alerts");

            migrationBuilder.DropIndex(
                name: "IX_approvals_FactoryId_Stage",
                table: "approvals");

            migrationBuilder.DropColumn(
                name: "FactoryId",
                table: "insights");

            migrationBuilder.DropColumn(
                name: "FactoryId",
                table: "floor_alerts");

            migrationBuilder.DropColumn(
                name: "FactoryId",
                table: "approvals");
        }
    }
}
