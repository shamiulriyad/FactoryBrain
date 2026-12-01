using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PartitionProductionStylesByFactory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_production_styles_Code",
                table: "production_styles");

            // Added empty, filled from the orders that use each style, then required.
            migrationBuilder.AddColumn<Guid>(
                name: "FactoryId",
                table: "production_styles",
                type: "uuid",
                nullable: true);

            // 1. The factory whose orders use the style most (ties: the earliest order).
            migrationBuilder.Sql(""""
                UPDATE production_styles s SET "FactoryId" = pick."FactoryId"
                FROM (
                    SELECT DISTINCT ON ("StyleId") "StyleId", "FactoryId"
                    FROM (
                        SELECT "StyleId", "FactoryId", count(*) AS n, min("CreatedAt") AS first
                        FROM production_orders WHERE "FactoryId" IS NOT NULL
                        GROUP BY "StyleId", "FactoryId"
                    ) usage
                    ORDER BY "StyleId", n DESC, first
                ) pick
                WHERE s."Id" = pick."StyleId" AND s."FactoryId" IS NULL;
                """");
            // 2. Unused styles belonged to the single plant before factories: the default factory MAIN.
            migrationBuilder.Sql("""
                INSERT INTO factories ("Id", "Code", "Name", "Location", "IsActive", "CreatedAt", "UpdatedAt")
                SELECT gen_random_uuid(), 'MAIN', 'Main Factory', NULL, TRUE, now(), now()
                WHERE EXISTS (SELECT 1 FROM production_styles WHERE "FactoryId" IS NULL)
                  AND NOT EXISTS (SELECT 1 FROM factories WHERE "Code" = 'MAIN');
                UPDATE production_styles SET "FactoryId" = (SELECT "Id" FROM factories WHERE "Code" = 'MAIN')
                WHERE "FactoryId" IS NULL;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "FactoryId",
                table: "production_styles",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_production_styles_FactoryId_Code",
                table: "production_styles",
                columns: new[] { "FactoryId", "Code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_production_styles_factories_FactoryId",
                table: "production_styles",
                column: "FactoryId",
                principalTable: "factories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_production_styles_factories_FactoryId",
                table: "production_styles");

            migrationBuilder.DropIndex(
                name: "IX_production_styles_FactoryId_Code",
                table: "production_styles");

            migrationBuilder.DropColumn(
                name: "FactoryId",
                table: "production_styles");

            migrationBuilder.CreateIndex(
                name: "IX_production_styles_Code",
                table: "production_styles",
                column: "Code",
                unique: true);
        }
    }
}
