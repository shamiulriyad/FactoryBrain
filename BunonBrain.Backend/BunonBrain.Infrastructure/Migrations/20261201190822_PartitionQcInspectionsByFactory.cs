using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PartitionQcInspectionsByFactory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Added empty, filled from each inspection's line, then required.
            migrationBuilder.AddColumn<Guid>(
                name: "FactoryId",
                table: "qc_inspections",
                type: "uuid",
                nullable: true);

            // 1. The factory of a registered line.
            migrationBuilder.Sql("""
                UPDATE qc_inspections q SET "FactoryId" = l."FactoryId"
                FROM production_lines l
                WHERE q."LineId" = l."Id" AND l."FactoryId" IS NOT NULL AND q."FactoryId" IS NULL;
                """);
            // 2. Inspections without a registered line belonged to the single plant before
            //    factories: the default factory MAIN (created only when needed).
            migrationBuilder.Sql("""
                INSERT INTO factories ("Id", "Code", "Name", "Location", "IsActive", "CreatedAt", "UpdatedAt")
                SELECT gen_random_uuid(), 'MAIN', 'Main Factory', NULL, TRUE, now(), now()
                WHERE EXISTS (SELECT 1 FROM qc_inspections WHERE "FactoryId" IS NULL)
                  AND NOT EXISTS (SELECT 1 FROM factories WHERE "Code" = 'MAIN');
                UPDATE qc_inspections SET "FactoryId" = (SELECT "Id" FROM factories WHERE "Code" = 'MAIN')
                WHERE "FactoryId" IS NULL;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "FactoryId",
                table: "qc_inspections",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_qc_inspections_FactoryId_CreatedAt",
                table: "qc_inspections",
                columns: new[] { "FactoryId", "CreatedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_qc_inspections_factories_FactoryId",
                table: "qc_inspections",
                column: "FactoryId",
                principalTable: "factories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_qc_inspections_factories_FactoryId",
                table: "qc_inspections");

            migrationBuilder.DropIndex(
                name: "IX_qc_inspections_FactoryId_CreatedAt",
                table: "qc_inspections");

            migrationBuilder.DropColumn(
                name: "FactoryId",
                table: "qc_inspections");
        }
    }
}
