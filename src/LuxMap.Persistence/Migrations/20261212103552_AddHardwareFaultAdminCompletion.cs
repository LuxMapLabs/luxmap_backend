using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHardwareFaultAdminCompletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "admin_completed_at",
                table: "fault",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "admin_completed_by",
                table: "fault",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "admin_completion_note",
                table: "fault",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "admin_reported_at",
                table: "fault",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "admin_reported_by",
                table: "fault",
                type: "text",
                nullable: true);

            migrationBuilder.Sql("""
                WITH reports AS (
                    SELECT fault_id, MIN(reported_at) AS reported_at
                    FROM fault_admin_delivery
                    GROUP BY fault_id
                )
                UPDATE fault f
                SET admin_reported_at = r.reported_at,
                    admin_reported_by = (
                        SELECT a.actor_user_id
                        FROM audit_event a
                        WHERE a.entity_id = r.fault_id AND a.entity_type = 'fault'
                          AND a.occurred_at = r.reported_at AND a.after_state ? 'reported_to_admin_at'
                        LIMIT 1
                    )
                FROM reports r
                WHERE f.fault_id = r.fault_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "admin_completed_at",
                table: "fault");

            migrationBuilder.DropColumn(
                name: "admin_completed_by",
                table: "fault");

            migrationBuilder.DropColumn(
                name: "admin_completion_note",
                table: "fault");

            migrationBuilder.DropColumn(
                name: "admin_reported_at",
                table: "fault");

            migrationBuilder.DropColumn(
                name: "admin_reported_by",
                table: "fault");
        }
    }
}
