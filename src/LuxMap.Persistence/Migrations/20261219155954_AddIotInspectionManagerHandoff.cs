using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIotInspectionManagerHandoff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "admin_report_note",
                table: "iot_inspection_report",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "admin_reported_at",
                table: "iot_inspection_report",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "admin_reported_by",
                table: "iot_inspection_report",
                type: "text",
                nullable: true);
            // Preserve actual legacy handoffs. Never attribute the old automatic forwarding to a Manager.
            migrationBuilder.Sql("""
                UPDATE iot_inspection_report r SET admin_reported_at = r.reported_at
                WHERE r.diagnosis = 'iot_measurement_fault'
                  AND (r.completed_at IS NOT NULL OR EXISTS (
                    SELECT 1 FROM iot_inspection_mail m WHERE m.report_id = r.report_id));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "admin_report_note",
                table: "iot_inspection_report");

            migrationBuilder.DropColumn(
                name: "admin_reported_at",
                table: "iot_inspection_report");

            migrationBuilder.DropColumn(
                name: "admin_reported_by",
                table: "iot_inspection_report");
        }
    }
}
