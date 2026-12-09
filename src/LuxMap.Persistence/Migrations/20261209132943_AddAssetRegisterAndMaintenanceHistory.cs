using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssetRegisterAndMaintenanceHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_event_entity_type",
                table: "audit_event");

            migrationBuilder.CreateSequence(
                name: "asset_maintenance_id_seq");

            migrationBuilder.AddColumn<DateOnly>(
                name: "install_date",
                table: "pole",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "managing_unit",
                table: "pole",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "install_date",
                table: "iot_node",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "maintenance_interval_months",
                table: "iot_node",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "install_date",
                table: "electrical_cabinet",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "maintenance_interval_months",
                table: "electrical_cabinet",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "managing_unit",
                table: "electrical_cabinet",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "rated_capacity_kva",
                table: "electrical_cabinet",
                type: "double precision",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_maintenance",
                columns: table => new
                {
                    maintenance_id = table.Column<string>(type: "text", nullable: false, defaultValueSql: "luxmap_format_id('AMT', nextval('asset_maintenance_id_seq'), 6)"),
                    asset_kind = table.Column<string>(type: "text", nullable: false),
                    cabinet_id = table.Column<string>(type: "text", nullable: true),
                    node_id = table.Column<string>(type: "text", nullable: true),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    performed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    performed_by = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "text", nullable: false),
                    work_order_id = table.Column<string>(type: "text", nullable: true),
                    data_source = table.Column<string>(type: "text", nullable: false),
                    client_op_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_maintenance", x => x.maintenance_id);
                    table.CheckConstraint("ck_asset_maintenance_asset_kind", "\"asset_kind\" IN ('cabinet', 'iot_node')");
                    table.CheckConstraint("ck_asset_maintenance_data_source", "\"data_source\" IN ('field', 'public_imagery', 'calibration_rig', 'simulated')");
                    table.CheckConstraint("ck_asset_maintenance_node_source", "asset_kind <> 'iot_node' OR data_source IN ('calibration_rig','simulated')");
                    table.CheckConstraint("ck_asset_maintenance_note", "char_length(btrim(note)) BETWEEN 1 AND 2000");
                    table.CheckConstraint("ck_asset_maintenance_target", "(asset_kind = 'cabinet' AND cabinet_id IS NOT NULL AND node_id IS NULL) OR (asset_kind = 'iot_node' AND node_id IS NOT NULL AND cabinet_id IS NULL)");
                    table.CheckConstraint("ck_asset_maintenance_time", "isfinite(performed_at) AND isfinite(created_at) AND performed_at <= created_at + interval '5 minutes'");
                    table.ForeignKey(
                        name: "fk_asset_maintenance_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_maintenance_app_user_performed_by",
                        column: x => x.performed_by,
                        principalTable: "app_user",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_maintenance_electrical_cabinet_cabinet_id_commune_id",
                        columns: x => new { x.cabinet_id, x.commune_id },
                        principalTable: "electrical_cabinet",
                        principalColumns: new[] { "cabinet_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_maintenance_iot_node_identity_node_id_commune_id",
                        columns: x => new { x.node_id, x.commune_id },
                        principalTable: "iot_node_identity",
                        principalColumns: new[] { "node_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_managing_unit",
                table: "pole",
                sql: "managing_unit IS NULL OR char_length(btrim(managing_unit)) BETWEEN 1 AND 256");

            migrationBuilder.AddCheckConstraint(
                name: "ck_iot_node_maintenance_interval",
                table: "iot_node",
                sql: "maintenance_interval_months IS NULL OR maintenance_interval_months BETWEEN 1 AND 120");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cabinet_maintenance_interval",
                table: "electrical_cabinet",
                sql: "maintenance_interval_months IS NULL OR maintenance_interval_months BETWEEN 1 AND 120");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cabinet_managing_unit",
                table: "electrical_cabinet",
                sql: "managing_unit IS NULL OR char_length(btrim(managing_unit)) BETWEEN 1 AND 256");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cabinet_rated_capacity",
                table: "electrical_cabinet",
                sql: "rated_capacity_kva IS NULL OR (rated_capacity_kva > 0 AND rated_capacity_kva <> 'NaN'::float8 AND rated_capacity_kva <> 'Infinity'::float8 AND rated_capacity_kva <> '-Infinity'::float8)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_event_entity_type",
                table: "audit_event",
                sql: "\"entity_type\" IN ('pole_asset_photo', 'cabinet_asset_photo', 'work_order', 'fault', 'survey_sweep', 'lighting_request', 'lighting_command', 'qr_code', 'citizen_report', 'pole', 'survey_recurring_schedule', 'dashboard_report', 'asset_maintenance')");

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_cabinet_time",
                table: "asset_maintenance",
                columns: new[] { "cabinet_id", "commune_id", "performed_at", "maintenance_id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_commune_id",
                table: "asset_maintenance",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_commune_time",
                table: "asset_maintenance",
                columns: new[] { "commune_id", "performed_at", "maintenance_id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_node_time",
                table: "asset_maintenance",
                columns: new[] { "node_id", "commune_id", "performed_at", "maintenance_id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_performed_by",
                table: "asset_maintenance",
                column: "performed_by");

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_work_order",
                table: "asset_maintenance",
                columns: new[] { "work_order_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ux_asset_maintenance_client_op",
                table: "asset_maintenance",
                column: "client_op_id",
                unique: true,
                filter: "client_op_id IS NOT NULL");

            // C remains independent of the work-order workflow. Keep this optional cross-module
            // reference in the database (catalog-tested), without changing WorkOrders in this run.
            migrationBuilder.Sql("""
                ALTER TABLE asset_maintenance ADD CONSTRAINT fk_asset_maintenance_work_order_same_commune
                    FOREIGN KEY (work_order_id, commune_id) REFERENCES work_order (work_order_id, commune_id) ON DELETE RESTRICT;
                CREATE TRIGGER asset_maintenance_immutable BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON asset_maintenance FOR EACH STATEMENT EXECUTE FUNCTION luxmap_reject_processing_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM asset_maintenance)
                       OR EXISTS (SELECT 1 FROM audit_event WHERE entity_type = 'asset_maintenance')
                       OR EXISTS (SELECT 1 FROM pole WHERE install_date IS NOT NULL OR managing_unit IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM iot_node WHERE install_date IS NOT NULL OR maintenance_interval_months IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM electrical_cabinet WHERE install_date IS NOT NULL OR managing_unit IS NOT NULL
                           OR rated_capacity_kva IS NOT NULL OR maintenance_interval_months IS NOT NULL) THEN
                        RAISE EXCEPTION 'Asset register values, maintenance history or audit exist; rollback must retain their schema.';
                    END IF;
                END $$;
                DROP TRIGGER asset_maintenance_immutable ON asset_maintenance;
                """);
            migrationBuilder.DropTable(
                name: "asset_maintenance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_managing_unit",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_iot_node_maintenance_interval",
                table: "iot_node");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cabinet_maintenance_interval",
                table: "electrical_cabinet");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cabinet_managing_unit",
                table: "electrical_cabinet");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cabinet_rated_capacity",
                table: "electrical_cabinet");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_event_entity_type",
                table: "audit_event");

            migrationBuilder.DropColumn(
                name: "install_date",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "managing_unit",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "install_date",
                table: "iot_node");

            migrationBuilder.DropColumn(
                name: "maintenance_interval_months",
                table: "iot_node");

            migrationBuilder.DropColumn(
                name: "install_date",
                table: "electrical_cabinet");

            migrationBuilder.DropColumn(
                name: "maintenance_interval_months",
                table: "electrical_cabinet");

            migrationBuilder.DropColumn(
                name: "managing_unit",
                table: "electrical_cabinet");

            migrationBuilder.DropColumn(
                name: "rated_capacity_kva",
                table: "electrical_cabinet");

            migrationBuilder.DropSequence(
                name: "asset_maintenance_id_seq");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_event_entity_type",
                table: "audit_event",
                sql: "\"entity_type\" IN ('pole_asset_photo', 'cabinet_asset_photo', 'work_order', 'fault', 'survey_sweep', 'lighting_request', 'lighting_command', 'qr_code', 'citizen_report', 'pole', 'survey_recurring_schedule', 'dashboard_report')");
        }
    }
}
