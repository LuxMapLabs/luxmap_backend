using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPoleRetirement : Migration
    {
        // Every current table on which a new write can name a pole, including immutable survey results and copy ledgers.
        private static readonly string[] PoleTables =
        [
            "asset_maintenance", "fixture", "pole_asset_photo", "pole_current_status", "citizen_report", "citizen_submission",
            "qr_code", "fault", "luminance_baseline", "luminance_history", "lux_evaluation", "lux_reading", "pole_observation",
            "stationary_baseline", "repair_evidence", "work_order_fixture_change", "work_order_photo_copy", "work_order_pole_photo",
            "work_order_pole_target",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_pole_commune_external_ref",
                table: "pole");

            migrationBuilder.DropIndex(
                name: "ix_fixture_commune_id_lamp_code",
                table: "fixture");

            migrationBuilder.AddColumn<bool>(
                name: "code_released",
                table: "fixture",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "retired_at",
                table: "pole",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_pole_commune_external_ref",
                table: "pole",
                columns: new[] { "commune_id", "external_ref" },
                unique: true,
                filter: "external_ref IS NOT NULL AND retired_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_commune_id_lamp_code",
                table: "fixture",
                columns: new[] { "commune_id", "lamp_code" },
                unique: true,
                filter: "lamp_code IS NOT NULL AND NOT code_released");

            // FOR SHARE conflicts with retirement's FOR UPDATE: attachment either wins first and becomes a blocker,
            // or waits and sees the committed retirement. Changes to existing historical records keep their pole.
            migrationBuilder.Sql("""
                CREATE FUNCTION luxmap_refuse_retired_pole() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE retired timestamptz;
                BEGIN
                    IF NEW.pole_id IS NULL THEN RETURN NEW; END IF;
                    IF TG_OP = 'UPDATE' AND NEW.pole_id IS NOT DISTINCT FROM OLD.pole_id THEN
                        IF TG_TABLE_NAME <> 'fixture' THEN RETURN NEW; END IF;
                        IF NOT ((to_jsonb(OLD)->>'removed_date') IS NOT NULL AND (to_jsonb(NEW)->>'removed_date') IS NULL) THEN
                            RETURN NEW;
                        END IF;
                    END IF;
                    SELECT retired_at INTO retired FROM pole WHERE pole_id = NEW.pole_id FOR SHARE;
                    IF retired IS NOT NULL THEN
                        RAISE EXCEPTION 'Pole % is retired', NEW.pole_id
                            USING ERRCODE = '23514', CONSTRAINT = 'pole_not_retired';
                    END IF;
                    RETURN NEW;
                END $$;
                """);
            foreach (var table in PoleTables)
                migrationBuilder.Sql($"CREATE TRIGGER {table}_pole_not_retired BEFORE INSERT OR UPDATE ON {table} FOR EACH ROW EXECUTE FUNCTION luxmap_refuse_retired_pole();");

            // A new work_order_fault row attaches indirectly. Old links may still be released or corrected.
            migrationBuilder.Sql("""
                CREATE FUNCTION luxmap_refuse_retired_fault_pole() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE target text; retired timestamptz;
                BEGIN
                    IF TG_OP = 'UPDATE' AND NEW.fault_id IS NOT DISTINCT FROM OLD.fault_id
                        AND NEW.work_order_id IS NOT DISTINCT FROM OLD.work_order_id THEN RETURN NEW; END IF;
                    SELECT pole_id INTO target FROM fault WHERE fault_id = NEW.fault_id;
                    IF target IS NULL THEN RETURN NEW; END IF;
                    SELECT retired_at INTO retired FROM pole WHERE pole_id = target FOR SHARE;
                    IF retired IS NOT NULL THEN
                        RAISE EXCEPTION 'Pole % is retired', target
                            USING ERRCODE = '23514', CONSTRAINT = 'pole_not_retired';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER work_order_fault_pole_not_retired BEFORE INSERT OR UPDATE ON work_order_fault
                    FOR EACH ROW EXECUTE FUNCTION luxmap_refuse_retired_fault_pole();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in PoleTables)
                migrationBuilder.Sql($"DROP TRIGGER {table}_pole_not_retired ON {table};");
            migrationBuilder.Sql("""
                DROP TRIGGER work_order_fault_pole_not_retired ON work_order_fault;
                DROP FUNCTION luxmap_refuse_retired_fault_pole();
                DROP FUNCTION luxmap_refuse_retired_pole();
                """);
            migrationBuilder.DropIndex(
                name: "ux_pole_commune_external_ref",
                table: "pole");

            migrationBuilder.DropIndex(
                name: "ix_fixture_commune_id_lamp_code",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "code_released",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "retired_at",
                table: "pole");

            migrationBuilder.CreateIndex(
                name: "ux_pole_commune_external_ref",
                table: "pole",
                columns: new[] { "commune_id", "external_ref" },
                unique: true,
                filter: "external_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_commune_id_lamp_code",
                table: "fixture",
                columns: new[] { "commune_id", "lamp_code" },
                unique: true,
                filter: "lamp_code IS NOT NULL");
        }
    }
}
