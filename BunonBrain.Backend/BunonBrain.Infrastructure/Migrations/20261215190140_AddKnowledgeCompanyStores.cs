using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgeCompanyStores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AskAttempts",
                table: "manual_documents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "AskChunks",
                table: "manual_documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AskError",
                table: "manual_documents",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AskNextAttemptAt",
                table: "manual_documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AskStatus",
                table: "manual_documents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "pending");

            migrationBuilder.AddColumn<DateTime>(
                name: "AskSyncedAt",
                table: "manual_documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FactoryId",
                table: "manual_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_manual_documents_AskStatus",
                table: "manual_documents",
                column: "AskStatus");

            migrationBuilder.CreateIndex(
                name: "IX_manual_documents_FactoryId",
                table: "manual_documents",
                column: "FactoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_manual_documents_factories_FactoryId",
                table: "manual_documents",
                column: "FactoryId",
                principalTable: "factories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // Data: the reference documents shipped with the app are part of
            // the real product's shared library, not a separate demo. Their
            // "Demo · " title prefix, "(DEMO)" headings and "demo" tag go; the
            // text still says they are condensed references, not vendor manuals.
            // Matches DbInitializer's seeds. Every document (AskStatus defaults
            // to 'pending') is then copied to the RAG service by KnowledgeAskSyncWorker.
            migrationBuilder.Sql("""
                UPDATE manual_documents SET
                    "TitleEn" = CASE WHEN "TitleEn" LIKE 'Demo · %' THEN substr("TitleEn", 8) ELSE "TitleEn" END,
                    "BodyEn" = replace(replace(replace(replace(replace(replace(replace("BodyEn", '(DEMO, not a vendor manual)', '(BunonBrain reference, not a vendor manual)'), ' (DEMO)', ' (BunonBrain reference)'), 'This demo SOP lists', 'This reference SOP lists'), 'This is a demo, condensed reference', 'This is a condensed reference'), 'Demo, condensed reference', 'Condensed reference'), 'Demo checklist inspired by', 'Checklist inspired by'), 'Tags: demo, ', 'Tags: reference, '),
                    "Tags" = array_replace("Tags", 'demo', 'reference')
                WHERE "Id" LIKE 'demo-%';
                UPDATE document_chunks SET
                    "Title" = CASE WHEN "Title" LIKE 'Demo · %' THEN substr("Title", 8) ELSE "Title" END,
                    "Text" = replace(replace(replace(replace(replace(replace(replace("Text", '(DEMO, not a vendor manual)', '(BunonBrain reference, not a vendor manual)'), ' (DEMO)', ' (BunonBrain reference)'), 'This demo SOP lists', 'This reference SOP lists'), 'This is a demo, condensed reference', 'This is a condensed reference'), 'Demo, condensed reference', 'Condensed reference'), 'Demo checklist inspired by', 'Checklist inspired by'), 'Tags: demo, ', 'Tags: reference, '),
                    "Tags" = array_replace("Tags", 'demo', 'reference')
                WHERE "DocumentId" LIKE 'demo-%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The title/text rename in Up is not undone: it is wording only.
            migrationBuilder.DropForeignKey(
                name: "FK_manual_documents_factories_FactoryId",
                table: "manual_documents");

            migrationBuilder.DropIndex(
                name: "IX_manual_documents_AskStatus",
                table: "manual_documents");

            migrationBuilder.DropIndex(
                name: "IX_manual_documents_FactoryId",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskAttempts",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskChunks",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskError",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskNextAttemptAt",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskStatus",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskSyncedAt",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "FactoryId",
                table: "manual_documents");
        }
    }
}
