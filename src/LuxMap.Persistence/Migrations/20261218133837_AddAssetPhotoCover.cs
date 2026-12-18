using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssetPhotoCover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_cover",
                table: "pole_asset_photo",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_cover",
                table: "cabinet_asset_photo",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ux_pole_asset_photo_cover",
                table: "pole_asset_photo",
                column: "pole_id",
                unique: true,
                filter: "is_cover");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pole_asset_photo_cover",
                table: "pole_asset_photo",
                sql: "NOT is_cover OR deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_cabinet_asset_photo_cover",
                table: "cabinet_asset_photo",
                column: "cabinet_id",
                unique: true,
                filter: "is_cover");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cabinet_asset_photo_cover",
                table: "cabinet_asset_photo",
                sql: "NOT is_cover OR deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_pole_asset_photo_cover",
                table: "pole_asset_photo");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pole_asset_photo_cover",
                table: "pole_asset_photo");

            migrationBuilder.DropIndex(
                name: "ux_cabinet_asset_photo_cover",
                table: "cabinet_asset_photo");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cabinet_asset_photo_cover",
                table: "cabinet_asset_photo");

            migrationBuilder.DropColumn(
                name: "is_cover",
                table: "pole_asset_photo");

            migrationBuilder.DropColumn(
                name: "is_cover",
                table: "cabinet_asset_photo");
        }
    }
}
