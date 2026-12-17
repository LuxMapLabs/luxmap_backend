using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPoleOtherDescriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_cross_section_shape_other",
                table: "pole",
                sql: "cross_section_shape_other IS NULL OR (cross_section_shape IS NOT DISTINCT FROM 'other' AND char_length(btrim(cross_section_shape_other)) BETWEEN 1 AND 128)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_material_other",
                table: "pole",
                sql: "material_other IS NULL OR (material IS NOT DISTINCT FROM 'other' AND char_length(btrim(material_other)) BETWEEN 1 AND 128)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_cross_section_shape_other",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_material_other",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "cross_section_shape_other",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "material_other",
                table: "pole");
        }
    }
}
