using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgePdfFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AskFigures",
                table: "manual_documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AskScannedPages",
                table: "manual_documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AskTables",
                table: "manual_documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "FileBytes",
                table: "manual_documents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileKey",
                table: "manual_documents",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileName",
                table: "manual_documents",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AskFigures",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskScannedPages",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "AskTables",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "FileBytes",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "FileKey",
                table: "manual_documents");

            migrationBuilder.DropColumn(
                name: "FileName",
                table: "manual_documents");
        }
    }
}
