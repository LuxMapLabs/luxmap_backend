using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkOrderFixtureChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_repair_evidence_kind",
                table: "repair_evidence");

            migrationBuilder.AddColumn<string>(
                name: "manufacturer",
                table: "fixture",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "work_order_fixture_change",
                columns: table => new
                {
                    work_order_id = table.Column<string>(type: "text", nullable: false),
                    pole_id = table.Column<string>(type: "text", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    action = table.Column<string>(type: "text", nullable: false),
                    replaced_on = table.Column<DateOnly>(type: "date", nullable: true),
                    manufacturer = table.Column<string>(type: "text", nullable: true),
                    lamp_model = table.Column<string>(type: "text", nullable: true),
                    lamp_code = table.Column<string>(type: "text", nullable: true),
                    lamp_watt = table.Column<int>(type: "integer", nullable: true),
                    lamp_count = table.Column<int>(type: "integer", nullable: true),
                    warranty_expiry = table.Column<DateOnly>(type: "date", nullable: true),
                    label_photo_missing_reason = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    old_fixture_id = table.Column<string>(type: "text", nullable: true),
                    new_fixture_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_order_fixture_change", x => new { x.work_order_id, x.pole_id });
                    table.CheckConstraint("ck_wo_fixture_change_details", "(action IN ('replaced', 'installed_new') AND replaced_on IS NOT NULL\n    AND lamp_watt IS NOT NULL AND lamp_watt BETWEEN 1 AND 10000\n    AND lamp_count IS NOT NULL AND lamp_count BETWEEN 1 AND 4)\nOR (action IN ('repaired_in_place', 'not_fixed') AND replaced_on IS NULL\n    AND manufacturer IS NULL AND lamp_model IS NULL AND lamp_code IS NULL\n    AND lamp_watt IS NULL AND lamp_count IS NULL AND warranty_expiry IS NULL\n    AND label_photo_missing_reason IS NULL AND new_fixture_id IS NULL)");
                    table.CheckConstraint("ck_wo_fixture_change_not_fixed_note", "action <> 'not_fixed' OR (note IS NOT NULL AND btrim(note) <> '')");
                    table.CheckConstraint("ck_wo_fixture_change_text", "char_length(manufacturer) <= 128 AND char_length(lamp_model) <= 128 AND char_length(lamp_code) <= 64\nAND char_length(note) <= 2000 AND (label_photo_missing_reason IS NULL\n    OR char_length(btrim(label_photo_missing_reason)) BETWEEN 1 AND 500)");
                    table.CheckConstraint("ck_wo_fixture_change_warranty", "warranty_expiry IS NULL OR warranty_expiry >= replaced_on");
                    table.CheckConstraint("ck_work_order_fixture_change_action", "\"action\" IN ('repaired_in_place', 'replaced', 'installed_new', 'not_fixed')");
                    table.ForeignKey(
                        name: "fk_work_order_fixture_change_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_order_fixture_change_fixture_new_fixture_id_commune_id",
                        columns: x => new { x.new_fixture_id, x.commune_id },
                        principalTable: "fixture",
                        principalColumns: new[] { "fixture_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_order_fixture_change_fixture_old_fixture_id_commune_id",
                        columns: x => new { x.old_fixture_id, x.commune_id },
                        principalTable: "fixture",
                        principalColumns: new[] { "fixture_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_order_fixture_change_pole_pole_id",
                        column: x => x.pole_id,
                        principalTable: "pole",
                        principalColumn: "pole_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_order_fixture_change_work_order_work_order_id_commune_",
                        columns: x => new { x.work_order_id, x.commune_id },
                        principalTable: "work_order",
                        principalColumns: new[] { "work_order_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            // Reuse the existing pole/commune unique target without making Pole.CommuneId an EF key.
            migrationBuilder.Sql("""
                ALTER TABLE work_order_fixture_change ADD CONSTRAINT fk_wo_fixture_change_pole_same_commune
                    FOREIGN KEY (pole_id, commune_id) REFERENCES pole (pole_id, commune_id) ON DELETE RESTRICT;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_repair_evidence_kind",
                table: "repair_evidence",
                sql: "\"kind\" IN ('before', 'after', 'observation', 'fixture_label')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_repair_evidence_label_pole",
                table: "repair_evidence",
                sql: "kind <> 'fixture_label' OR pole_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fixture_manufacturer_length",
                table: "fixture",
                sql: "char_length(manufacturer) <= 128");

            migrationBuilder.CreateIndex(
                name: "ix_work_order_fixture_change_commune_id",
                table: "work_order_fixture_change",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_order_fixture_change_new_fixture_id_commune_id",
                table: "work_order_fixture_change",
                columns: new[] { "new_fixture_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_order_fixture_change_old_fixture_id_commune_id",
                table: "work_order_fixture_change",
                columns: new[] { "old_fixture_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_order_fixture_change_pole_id_commune_id",
                table: "work_order_fixture_change",
                columns: new[] { "pole_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_order_fixture_change_work_order_id_commune_id",
                table: "work_order_fixture_change",
                columns: new[] { "work_order_id", "commune_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Refuse data loss and an old evidence CHECK that cannot represent the remaining rows.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM work_order_fixture_change)
                        OR EXISTS (SELECT 1 FROM fixture WHERE manufacturer IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM repair_evidence WHERE kind = 'fixture_label') THEN
                        RAISE EXCEPTION 'Cannot roll back fixture changes while reports, manufacturer data or label photos remain';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "work_order_fixture_change");

            migrationBuilder.DropCheckConstraint(
                name: "ck_repair_evidence_kind",
                table: "repair_evidence");

            migrationBuilder.DropCheckConstraint(
                name: "ck_repair_evidence_label_pole",
                table: "repair_evidence");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fixture_manufacturer_length",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "manufacturer",
                table: "fixture");

            migrationBuilder.AddCheckConstraint(
                name: "ck_repair_evidence_kind",
                table: "repair_evidence",
                sql: "\"kind\" IN ('before', 'after', 'observation')");
        }
    }
}
