using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PolePhysicalFreeText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_cross_section_shape",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_cross_section_shape_other",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_material",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_material_other",
                table: "pole");

            migrationBuilder.AlterColumn<string>(
                name: "material",
                table: "pole",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "cross_section_shape",
                table: "pole",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16,
                oldNullable: true);

            // Widen first; preserve custom descriptions before dropping their old columns.
            migrationBuilder.Sql("""
                UPDATE pole SET
                  material = CASE material
                    WHEN 'reinforced_concrete' THEN 'Bê tông cốt thép'
                    WHEN 'wood' THEN 'Gỗ' WHEN 'steel' THEN 'Thép'
                    WHEN 'other' THEN COALESCE(NULLIF(btrim(material_other), ''), 'Khác')
                    ELSE material END,
                  cross_section_shape = CASE cross_section_shape
                    WHEN 'round' THEN 'Tròn' WHEN 'square' THEN 'Vuông' WHEN 'polygon' THEN 'Đa giác'
                    WHEN 'other' THEN COALESCE(NULLIF(btrim(cross_section_shape_other), ''), 'Khác')
                    ELSE cross_section_shape END;
                """);

            migrationBuilder.DropColumn(
                name: "cross_section_shape_other",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "material_other",
                table: "pole");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_cross_section_shape",
                table: "pole",
                sql: "cross_section_shape IS NULL OR char_length(btrim(cross_section_shape)) BETWEEN 1 AND 128");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_material",
                table: "pole",
                sql: "material IS NULL OR char_length(btrim(material)) BETWEEN 1 AND 128");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_cross_section_shape",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_material",
                table: "pole");

            migrationBuilder.AddColumn<string>(
                name: "cross_section_shape_other",
                table: "pole",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "material_other",
                table: "pole",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            // Reconstruct the old other fields so rollback preserves every custom value.
            migrationBuilder.Sql("""
                UPDATE pole SET
                  material_other = CASE WHEN material IS NULL OR material IN ('Bê tông cốt thép', 'Gỗ', 'Thép', 'Khác') THEN NULL ELSE material END,
                  cross_section_shape_other = CASE WHEN cross_section_shape IS NULL OR cross_section_shape IN ('Tròn', 'Vuông', 'Đa giác', 'Khác') THEN NULL ELSE cross_section_shape END;
                UPDATE pole SET
                  material = CASE material WHEN 'Bê tông cốt thép' THEN 'reinforced_concrete'
                    WHEN 'Gỗ' THEN 'wood' WHEN 'Thép' THEN 'steel' WHEN 'Khác' THEN 'other'
                    ELSE CASE WHEN material IS NULL THEN NULL ELSE 'other' END END,
                  cross_section_shape = CASE cross_section_shape WHEN 'Tròn' THEN 'round'
                    WHEN 'Vuông' THEN 'square' WHEN 'Đa giác' THEN 'polygon' WHEN 'Khác' THEN 'other'
                    ELSE CASE WHEN cross_section_shape IS NULL THEN NULL ELSE 'other' END END;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "material",
                table: "pole",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "cross_section_shape",
                table: "pole",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_cross_section_shape",
                table: "pole",
                sql: "cross_section_shape IS NULL OR cross_section_shape IN ('round','square','polygon','other')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_cross_section_shape_other",
                table: "pole",
                sql: "cross_section_shape_other IS NULL OR (cross_section_shape IS NOT DISTINCT FROM 'other' AND char_length(btrim(cross_section_shape_other)) BETWEEN 1 AND 128)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_material",
                table: "pole",
                sql: "material IS NULL OR material IN ('reinforced_concrete','wood','steel','other')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_material_other",
                table: "pole",
                sql: "material_other IS NULL OR (material IS NOT DISTINCT FROM 'other' AND char_length(btrim(material_other)) BETWEEN 1 AND 128)");
        }
    }
}
