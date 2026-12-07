using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AllowLampStateOnEveryGpsPole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target",
                sql: "reported_lamp_state IS NULL OR reported_lat IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // PG-18 refused a lamp state on a pole that had a position; one reported since PG-23 is site data, so stop instead of losing it.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM work_order_pole_target WHERE reported_lamp_state IS NOT NULL AND NOT was_unlocated) THEN
                        RAISE EXCEPTION 'AllowLampStateOnEveryGpsPole cannot be rolled back: lamp states reported for poles that had a position';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target",
                sql: "reported_lamp_state IS NULL OR (reported_lat IS NOT NULL AND was_unlocated)");
        }
    }
}
