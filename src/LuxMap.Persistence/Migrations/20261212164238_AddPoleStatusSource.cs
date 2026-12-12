using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPoleStatusSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "status_source_channel",
                table: "pole_current_status",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status_work_order_id",
                table: "pole_current_status",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "status_source_recorded_at",
                table: "pole_current_status",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_current_status_repair_source",
                table: "pole_current_status",
                sql: "(status_source_channel IS NOT DISTINCT FROM 'repair') = (status_work_order_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_current_status_status_source_channel",
                table: "pole_current_status",
                sql: "\"status_source_channel\" IS NULL OR \"status_source_channel\" IN ('cv', 'iot', 'field_report', 'repair')");

            // These links were written only by the sweep publisher. A missing link proves nothing by itself.
            migrationBuilder.Sql("""
                UPDATE pole_current_status
                SET status_source_channel = 'cv', status_source_recorded_at = updated_at
                WHERE last_sweep_id IS NOT NULL OR last_run_id IS NOT NULL
                """);

            // Match both clocks and the audit's applied outcome for this pole. A newer maintenance entry or
            // another pole covered by the same repair is insufficient to attribute this classification.
            migrationBuilder.Sql("""
                UPDATE pole_current_status AS status
                SET status_source_channel = 'repair', status_work_order_id = repair.work_order_id,
                    status_source_recorded_at = status.updated_at
                FROM work_order AS repair
                JOIN audit_event AS audit ON audit.entity_id = repair.work_order_id
                    AND audit.commune_id = repair.commune_id AND audit.occurred_at = repair.closed_at
                    AND audit.entity_type = 'work_order' AND audit.action = 'verified'
                WHERE status.status_source_channel IS NULL AND status.fixture_status = 'normal'
                    AND status.status_confidence IS NULL
                    AND repair.task_kind = 'repair' AND repair.wo_status = 'verified'
                    AND status.updated_at = repair.closed_at
                    AND status.last_evaluated_at = repair.completed_at
                    AND audit.after_state -> 'pole_status' @> jsonb_build_array(
                        jsonb_build_object('pole_id', status.pole_id, 'applied', true, 'reason', 'applied'))
                """);

            // The decision row records provenance and whether the photo established a fresh classification.
            // Exclude classification_preserved: the label of that photo does not establish the previous result.
            migrationBuilder.Sql("""
                UPDATE pole_current_status AS status
                SET status_source_channel = CASE
                    WHEN photo.final_cv_state IS NOT NULL AND photo.final_cv_state IS DISTINCT FROM photo.cv_state
                    THEN 'field_report' ELSE 'cv' END,
                    status_source_recorded_at = status.updated_at
                FROM work_order_pole_photo AS photo
                WHERE status.status_source_channel IS NULL
                    AND photo.pole_id = status.pole_id AND photo.commune_id = status.commune_id
                    AND photo.decision = 'confirm' AND photo.status_applied AND photo.status_reason = 'applied'
                    AND photo.decided_at = status.updated_at AND photo.captured_at = status.last_evaluated_at
                """);

            // Work orders for GPS updates can also carry an engineer's lamp observation (PG-20).
            migrationBuilder.Sql("""
                UPDATE pole_current_status AS status
                SET status_source_channel = 'field_report', status_source_recorded_at = status.updated_at
                FROM work_order_pole_target AS target
                JOIN work_order AS report ON report.work_order_id = target.work_order_id
                    AND report.commune_id = target.commune_id
                JOIN audit_event AS audit ON audit.entity_id = report.work_order_id
                    AND audit.commune_id = report.commune_id AND audit.occurred_at = report.closed_at
                    AND audit.entity_type = 'work_order' AND audit.action = 'verified'
                WHERE status.status_source_channel IS NULL
                    AND target.pole_id = status.pole_id AND target.commune_id = status.commune_id
                    AND report.task_kind = 'pole_gps_update' AND report.wo_status = 'verified'
                    AND target.reported_lamp_state IS NOT NULL
                    AND status.updated_at = report.closed_at AND status.last_evaluated_at = target.reported_captured_at
                    AND audit.after_state -> 'pole_status' @> jsonb_build_array(
                        jsonb_build_object('pole_id', status.pole_id, 'applied', true, 'reason', 'applied'))
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_current_status_repair_source",
                table: "pole_current_status");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_current_status_status_source_channel",
                table: "pole_current_status");

            migrationBuilder.DropColumn(
                name: "status_source_channel",
                table: "pole_current_status");

            migrationBuilder.DropColumn(
                name: "status_work_order_id",
                table: "pole_current_status");

            migrationBuilder.DropColumn(
                name: "status_source_recorded_at",
                table: "pole_current_status");
        }
    }
}
