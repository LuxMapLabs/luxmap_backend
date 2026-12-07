using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AllowLampOnlyGpsPoleReport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target");

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_report_complete",
                table: "work_order_pole_target");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target",
                sql: "reported_lamp_state IS NULL OR reported_captured_at IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_report_complete",
                table: "work_order_pole_target",
                sql: "(reported_lat IS NULL AND reported_lng IS NULL AND reported_accuracy_m IS NULL AND reported_captured_at IS NULL)\nOR (reported_lat IS NOT NULL AND reported_lng IS NOT NULL AND reported_captured_at IS NOT NULL)\nOR (reported_lat IS NULL AND reported_lng IS NULL AND reported_accuracy_m IS NULL AND reported_captured_at IS NOT NULL\n    AND reported_lamp_state IS NOT NULL AND NOT was_unlocated)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A lamp-only report is what an engineer saw on site; the old checks cannot hold it, so stop instead of losing it.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM work_order_pole_target WHERE reported_captured_at IS NOT NULL AND reported_lat IS NULL) THEN
                        RAISE EXCEPTION 'AllowLampOnlyGpsPoleReport cannot be rolled back: lamp-only reports exist';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target");

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_report_complete",
                table: "work_order_pole_target");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target",
                sql: "reported_lamp_state IS NULL OR reported_lat IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_report_complete",
                table: "work_order_pole_target",
                sql: "(reported_lat IS NULL AND reported_lng IS NULL AND reported_accuracy_m IS NULL AND reported_captured_at IS NULL)\nOR (reported_lat IS NOT NULL AND reported_lng IS NOT NULL AND reported_captured_at IS NOT NULL)");
        }
    }
}
