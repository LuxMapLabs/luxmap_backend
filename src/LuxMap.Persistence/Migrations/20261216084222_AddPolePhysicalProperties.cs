using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPolePhysicalProperties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cross_section_shape",
                table: "pole",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "cross_section_size_mm",
                table: "pole",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "height_m",
                table: "pole",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_owned",
                table: "pole",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "material",
                table: "pole",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_cross_section_shape",
                table: "pole",
                sql: "cross_section_shape IS NULL OR cross_section_shape IN ('round','square','polygon','other')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_cross_section_size_mm",
                table: "pole",
                sql: "cross_section_size_mm IS NULL OR (cross_section_size_mm > 0 AND cross_section_size_mm < 'Infinity'::double precision)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_height_m",
                table: "pole",
                sql: "height_m IS NULL OR (height_m > 0 AND height_m < 'Infinity'::double precision)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_material",
                table: "pole",
                sql: "material IS NULL OR material IN ('reinforced_concrete','wood','steel','other')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_cross_section_shape",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_cross_section_size_mm",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_height_m",
                table: "pole");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_material",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "cross_section_shape",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "cross_section_size_mm",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "height_m",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "is_owned",
                table: "pole");

            migrationBuilder.DropColumn(
                name: "material",
                table: "pole");
        }
    }
}
