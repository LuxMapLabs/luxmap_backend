using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPoleAssetMaintenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_asset_maintenance_asset_kind",
                table: "asset_maintenance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_asset_maintenance_target",
                table: "asset_maintenance");

            migrationBuilder.AddColumn<string>(
                name: "pole_id",
                table: "asset_maintenance",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_pole_id_commune_id",
                table: "asset_maintenance",
                columns: new[] { "pole_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_maintenance_pole_time",
                table: "asset_maintenance",
                columns: new[] { "commune_id", "pole_id", "performed_at", "maintenance_id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.AddCheckConstraint(
                name: "ck_asset_maintenance_asset_kind",
                table: "asset_maintenance",
                sql: "\"asset_kind\" IN ('cabinet', 'iot_node', 'pole')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_asset_maintenance_target",
                table: "asset_maintenance",
                sql: "(asset_kind = 'cabinet' AND cabinet_id IS NOT NULL AND node_id IS NULL AND pole_id IS NULL) OR (asset_kind = 'iot_node' AND node_id IS NOT NULL AND cabinet_id IS NULL AND pole_id IS NULL) OR (asset_kind = 'pole' AND pole_id IS NOT NULL AND cabinet_id IS NULL AND node_id IS NULL)");

            // Reuse the DB-only ak_pole_photo_target from AddWorkOrderPolePhotos, as the photo FK does.
            migrationBuilder.AddForeignKey(
                name: "fk_asset_maintenance_pole_pole_id_commune_id",
                table: "asset_maintenance",
                columns: new[] { "pole_id", "commune_id" },
                principalTable: "pole",
                principalColumns: new[] { "pole_id", "commune_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM asset_maintenance WHERE asset_kind = 'pole' OR pole_id IS NOT NULL) THEN
                        RAISE EXCEPTION 'Pole maintenance history exists; rollback must retain its schema.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "fk_asset_maintenance_pole_pole_id_commune_id",
                table: "asset_maintenance");

            migrationBuilder.DropIndex(
                name: "ix_asset_maintenance_pole_id_commune_id",
                table: "asset_maintenance");

            migrationBuilder.DropIndex(
                name: "ix_asset_maintenance_pole_time",
                table: "asset_maintenance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_asset_maintenance_asset_kind",
                table: "asset_maintenance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_asset_maintenance_target",
                table: "asset_maintenance");

            migrationBuilder.DropColumn(
                name: "pole_id",
                table: "asset_maintenance");

            migrationBuilder.AddCheckConstraint(
                name: "ck_asset_maintenance_asset_kind",
                table: "asset_maintenance",
                sql: "\"asset_kind\" IN ('cabinet', 'iot_node')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_asset_maintenance_target",
                table: "asset_maintenance",
                sql: "(asset_kind = 'cabinet' AND cabinet_id IS NOT NULL AND node_id IS NULL) OR (asset_kind = 'iot_node' AND node_id IS NOT NULL AND cabinet_id IS NULL)");
        }
    }
}
