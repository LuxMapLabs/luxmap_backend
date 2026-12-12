using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkMaintenanceEvidenceToAssetTarget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "asset_target_position",
                table: "repair_evidence",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_repair_evidence_work_order_id_asset_target_position",
                table: "repair_evidence",
                columns: new[] { "work_order_id", "asset_target_position" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_repair_evidence_asset_target",
                table: "repair_evidence",
                sql: "asset_target_position IS NULL OR (work_order_id IS NOT NULL AND pole_id IS NULL AND kind = 'observation')");

            migrationBuilder.AddForeignKey(
                name: "fk_repair_evidence_work_order_asset_target",
                table: "repair_evidence",
                columns: new[] { "work_order_id", "asset_target_position" },
                principalTable: "work_order_asset_target",
                principalColumns: new[] { "work_order_id", "position" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM repair_evidence WHERE asset_target_position IS NOT NULL) THEN
                        RAISE EXCEPTION 'LinkMaintenanceEvidenceToAssetTarget cannot be rolled back: maintenance photo links exist';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_repair_evidence_work_order_asset_target",
                table: "repair_evidence");

            migrationBuilder.DropIndex(
                name: "ix_repair_evidence_work_order_id_asset_target_position",
                table: "repair_evidence");

            migrationBuilder.DropCheckConstraint(
                name: "ck_repair_evidence_asset_target",
                table: "repair_evidence");

            migrationBuilder.DropColumn(
                name: "asset_target_position",
                table: "repair_evidence");
        }
    }
}
