using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReuseRetiredCabinetCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_electrical_cabinet_commune_external_ref",
                table: "electrical_cabinet");

            migrationBuilder.CreateIndex(
                name: "ux_electrical_cabinet_commune_external_ref",
                table: "electrical_cabinet",
                columns: new[] { "commune_id", "external_ref" },
                unique: true,
                filter: "external_ref IS NOT NULL AND retired_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_electrical_cabinet_commune_external_ref",
                table: "electrical_cabinet");

            migrationBuilder.CreateIndex(
                name: "ux_electrical_cabinet_commune_external_ref",
                table: "electrical_cabinet",
                columns: new[] { "commune_id", "external_ref" },
                unique: true,
                filter: "external_ref IS NOT NULL");
        }
    }
}
