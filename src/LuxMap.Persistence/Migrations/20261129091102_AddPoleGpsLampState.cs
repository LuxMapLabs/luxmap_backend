using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPoleGpsLampState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "reported_lamp_state",
                table: "work_order_pole_target",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "was_unlocated",
                table: "work_order_pole_target",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // PG-18, orders still open: a pole without a position now had none when its order was created. One that has a position may
            // have gained it since; that cannot be told apart, so it keeps the default (no lamp state accepted). Closed orders too.
            migrationBuilder.Sql("""
                UPDATE work_order_pole_target t SET was_unlocated = true
                FROM pole p
                WHERE p.pole_id = t.pole_id AND p.geom IS NULL AND t.released_at IS NULL;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target",
                sql: "reported_lamp_state IS NULL OR (reported_lat IS NOT NULL AND was_unlocated)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_pole_target_reported_lamp_state",
                table: "work_order_pole_target",
                sql: "\"reported_lamp_state\" IS NULL OR \"reported_lamp_state\" IN ('on', 'off')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // What an engineer saw on site cannot be recovered once dropped; stop instead of losing it.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM work_order_pole_target WHERE reported_lamp_state IS NOT NULL) THEN
                        RAISE EXCEPTION 'AddPoleGpsLampState cannot be rolled back: reported lamp states exist';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_lamp_state_allowed",
                table: "work_order_pole_target");

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_pole_target_reported_lamp_state",
                table: "work_order_pole_target");

            migrationBuilder.DropColumn(
                name: "reported_lamp_state",
                table: "work_order_pole_target");

            migrationBuilder.DropColumn(
                name: "was_unlocated",
                table: "work_order_pole_target");
        }
    }
}
