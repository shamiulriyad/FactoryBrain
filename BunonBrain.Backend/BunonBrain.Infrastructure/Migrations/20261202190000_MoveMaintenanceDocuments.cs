using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BunonBrain.Infrastructure.Migrations
{
    /// <summary>
    /// Data only (no schema change): machine maintenance records move from the
    /// IT / Device Administrator's "devices" category to the new "maintenance"
    /// category of the Maintenance Officer, and their type code from
    /// <c>devices.maintenance</c> to <c>maintenance.record</c>. Document
    /// references (DOC-DEV-…) and content stay as they are.
    /// </summary>
    [DbContext(typeof(BunonBrainDbContext))]
    [Migration("20261202190000_MoveMaintenanceDocuments")]
    public partial class MoveMaintenanceDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE factory_documents SET "TypeCode" = 'maintenance.record', "Category" = 'maintenance'
                WHERE "TypeCode" = 'devices.maintenance';
                UPDATE document_type_settings SET "TypeCode" = 'maintenance.record' WHERE "TypeCode" = 'devices.maintenance';
                UPDATE document_schedule_runs SET "TypeCode" = 'maintenance.record' WHERE "TypeCode" = 'devices.maintenance';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE factory_documents SET "TypeCode" = 'devices.maintenance', "Category" = 'devices'
                WHERE "TypeCode" = 'maintenance.record';
                UPDATE document_type_settings SET "TypeCode" = 'devices.maintenance' WHERE "TypeCode" = 'maintenance.record';
                UPDATE document_schedule_runs SET "TypeCode" = 'devices.maintenance' WHERE "TypeCode" = 'maintenance.record';
                """);
        }
    }
}
