using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReviewedAssetImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {

            migrationBuilder.AddColumn<string>(
                name: "lamp_code",
                table: "fixture",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lamp_model",
                table: "fixture",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "reviewed_asset_import",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    owner_id = table.Column<string>(type: "text", nullable: false),
                    file_name = table.Column<string>(type: "text", nullable: false),
                    data_source = table.Column<string>(type: "text", nullable: false),
                    plan = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    committed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    decisions = table.Column<string>(type: "jsonb", nullable: true),
                    result = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reviewed_asset_import", x => x.id);
                    table.ForeignKey(
                        name: "fk_reviewed_asset_import_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fixture_commune_id_lamp_code",
                table: "fixture",
                columns: new[] { "commune_id", "lamp_code" },
                unique: true,
                filter: "lamp_code IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_reviewed_asset_import_commune_id",
                table: "reviewed_asset_import",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_reviewed_asset_import_created_at",
                table: "reviewed_asset_import",
                column: "created_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reviewed_asset_import");

            migrationBuilder.DropIndex(
                name: "ix_fixture_commune_id_lamp_code",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "lamp_code",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "lamp_model",
                table: "fixture");

        }
    }
}
