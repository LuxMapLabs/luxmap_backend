using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMaintenanceWorkOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_task_kind",
                table: "work_order");

            migrationBuilder.CreateTable(
                name: "work_order_asset_target",
                columns: table => new
                {
                    work_order_id = table.Column<string>(type: "text", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    asset_kind = table.Column<string>(type: "text", nullable: false),
                    cabinet_id = table.Column<string>(type: "text", nullable: true),
                    node_id = table.Column<string>(type: "text", nullable: true),
                    released_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_order_asset_target", x => new { x.work_order_id, x.position });
                    table.CheckConstraint("ck_wo_asset_target_kind", "asset_kind IN ('cabinet','iot_node')");
                    table.CheckConstraint("ck_wo_asset_target_position", "position >= 0");
                    table.CheckConstraint("ck_wo_asset_target_reference", "(asset_kind = 'cabinet' AND cabinet_id IS NOT NULL AND node_id IS NULL) OR (asset_kind = 'iot_node' AND node_id IS NOT NULL AND cabinet_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_work_order_asset_target_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_order_asset_target_electrical_cabinet_cabinet_id_commu",
                        columns: x => new { x.cabinet_id, x.commune_id },
                        principalTable: "electrical_cabinet",
                        principalColumns: new[] { "cabinet_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_order_asset_target_work_order_work_order_id_commune_id",
                        columns: x => new { x.work_order_id, x.commune_id },
                        principalTable: "work_order",
                        principalColumns: new[] { "work_order_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            // WorkOrders retains scalar node IDs without a reverse module reference to IOT.
            migrationBuilder.Sql("""
                ALTER TABLE work_order_asset_target
                ADD CONSTRAINT fk_wo_asset_target_node_same_commune
                FOREIGN KEY (node_id, commune_id) REFERENCES iot_node_identity(node_id, commune_id) ON DELETE RESTRICT;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_maintenance_target",
                table: "work_order",
                sql: "task_kind <> 'maintenance' OR (segment_id IS NULL AND cluster_id IS NULL AND parent_work_order_id IS NULL AND root_work_order_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_task_kind",
                table: "work_order",
                sql: "\"task_kind\" IN ('inspection', 'repair', 'survey', 'pole_gps_update', 'maintenance')");

            migrationBuilder.CreateIndex(
                name: "ux_asset_maintenance_wo_cabinet",
                table: "asset_maintenance",
                columns: new[] { "work_order_id", "cabinet_id" },
                unique: true,
                filter: "work_order_id IS NOT NULL AND cabinet_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_asset_maintenance_wo_node",
                table: "asset_maintenance",
                columns: new[] { "work_order_id", "node_id" },
                unique: true,
                filter: "work_order_id IS NOT NULL AND node_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_wo_asset_target_cabinet_commune",
                table: "work_order_asset_target",
                columns: new[] { "cabinet_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_wo_asset_target_commune_id",
                table: "work_order_asset_target",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_wo_asset_target_node_commune",
                table: "work_order_asset_target",
                columns: new[] { "node_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_wo_asset_target_work_order_commune",
                table: "work_order_asset_target",
                columns: new[] { "work_order_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ux_wo_asset_target_cabinet_active",
                table: "work_order_asset_target",
                column: "cabinet_id",
                unique: true,
                filter: "cabinet_id IS NOT NULL AND released_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_wo_asset_target_node_active",
                table: "work_order_asset_target",
                column: "node_id",
                unique: true,
                filter: "node_id IS NOT NULL AND released_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_wo_asset_target_order_cabinet",
                table: "work_order_asset_target",
                columns: new[] { "work_order_id", "cabinet_id" },
                unique: true,
                filter: "cabinet_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_wo_asset_target_order_node",
                table: "work_order_asset_target",
                columns: new[] { "work_order_id", "node_id" },
                unique: true,
                filter: "node_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM work_order WHERE task_kind = 'maintenance')
                        OR EXISTS (SELECT 1 FROM work_order_asset_target)
                        OR EXISTS (SELECT 1 FROM audit_event WHERE entity_type = 'work_order' AND
                            (jsonb_path_exists(before_state, '$.**.task_kind ? (@ == "maintenance")') OR
                             jsonb_path_exists(after_state, '$.**.task_kind ? (@ == "maintenance")')))
                    THEN RAISE EXCEPTION 'Maintenance work orders or audits exist; rollback must retain their schema';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "work_order_asset_target");

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_maintenance_target",
                table: "work_order");

            migrationBuilder.DropCheckConstraint(
                name: "ck_work_order_task_kind",
                table: "work_order");

            migrationBuilder.DropIndex(
                name: "ux_asset_maintenance_wo_cabinet",
                table: "asset_maintenance");

            migrationBuilder.DropIndex(
                name: "ux_asset_maintenance_wo_node",
                table: "asset_maintenance");

            migrationBuilder.AddCheckConstraint(
                name: "ck_work_order_task_kind",
                table: "work_order",
                sql: "\"task_kind\" IN ('inspection', 'repair', 'survey', 'pole_gps_update')");
        }
    }
}
