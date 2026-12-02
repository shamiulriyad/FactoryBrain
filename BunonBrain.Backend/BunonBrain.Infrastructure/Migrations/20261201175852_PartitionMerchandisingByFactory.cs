using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PartitionMerchandisingByFactory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_merch_orders_BuyerKey_BuyerOrderNumber",
                table: "merch_orders");

            migrationBuilder.DropIndex(
                name: "IX_merch_orders_Status_DeliveryDate",
                table: "merch_orders");

            // Added empty, filled from what each order is linked to, then required.
            migrationBuilder.AddColumn<Guid>(
                name: "FactoryId",
                table: "merch_orders",
                type: "uuid",
                nullable: true);

            // 1. The factory of the linked production order.
            migrationBuilder.Sql("""
                UPDATE merch_orders m SET "FactoryId" = p."FactoryId"
                FROM production_orders p
                WHERE m."ProductionOrderId" = p."Id" AND p."FactoryId" IS NOT NULL AND m."FactoryId" IS NULL;
                """);
            // 2. Anything else belonged to the single plant before factories: the default factory MAIN
            //    (created here only when such orders exist and it doesn't yet).
            migrationBuilder.Sql("""
                INSERT INTO factories ("Id", "Code", "Name", "Location", "IsActive", "CreatedAt", "UpdatedAt")
                SELECT gen_random_uuid(), 'MAIN', 'Main Factory', NULL, TRUE, now(), now()
                WHERE EXISTS (SELECT 1 FROM merch_orders WHERE "FactoryId" IS NULL)
                  AND NOT EXISTS (SELECT 1 FROM factories WHERE "Code" = 'MAIN');
                UPDATE merch_orders SET "FactoryId" = (SELECT "Id" FROM factories WHERE "Code" = 'MAIN')
                WHERE "FactoryId" IS NULL;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "FactoryId",
                table: "merch_orders",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_merch_orders_FactoryId_BuyerKey_BuyerOrderNumber",
                table: "merch_orders",
                columns: new[] { "FactoryId", "BuyerKey", "BuyerOrderNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_merch_orders_FactoryId_Status_DeliveryDate",
                table: "merch_orders",
                columns: new[] { "FactoryId", "Status", "DeliveryDate" });

            migrationBuilder.AddForeignKey(
                name: "FK_merch_orders_factories_FactoryId",
                table: "merch_orders",
                column: "FactoryId",
                principalTable: "factories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_merch_orders_factories_FactoryId",
                table: "merch_orders");

            migrationBuilder.DropIndex(
                name: "IX_merch_orders_FactoryId_BuyerKey_BuyerOrderNumber",
                table: "merch_orders");

            migrationBuilder.DropIndex(
                name: "IX_merch_orders_FactoryId_Status_DeliveryDate",
                table: "merch_orders");

            migrationBuilder.DropColumn(
                name: "FactoryId",
                table: "merch_orders");

            migrationBuilder.CreateIndex(
                name: "IX_merch_orders_BuyerKey_BuyerOrderNumber",
                table: "merch_orders",
                columns: new[] { "BuyerKey", "BuyerOrderNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_merch_orders_Status_DeliveryDate",
                table: "merch_orders",
                columns: new[] { "Status", "DeliveryDate" });
        }
    }
}
