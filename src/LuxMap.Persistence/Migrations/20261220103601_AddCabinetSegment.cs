using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCabinetSegment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "segment_id",
                table: "electrical_cabinet",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_electrical_cabinet_segment_id",
                table: "electrical_cabinet",
                column: "segment_id");

            migrationBuilder.AddForeignKey(
                name: "fk_electrical_cabinet_road_segment_segment_id",
                table: "electrical_cabinet",
                column: "segment_id",
                principalTable: "road_segment",
                principalColumn: "segment_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_electrical_cabinet_road_segment_segment_id",
                table: "electrical_cabinet");

            migrationBuilder.DropIndex(
                name: "ix_electrical_cabinet_segment_id",
                table: "electrical_cabinet");

            migrationBuilder.DropColumn(
                name: "segment_id",
                table: "electrical_cabinet");
        }
    }
}
