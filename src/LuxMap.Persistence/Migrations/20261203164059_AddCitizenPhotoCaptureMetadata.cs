using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCitizenPhotoCaptureMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "distance_m",
                table: "citizen_photo",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "taken_at",
                table: "citizen_photo",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_citizen_photo_distance_m",
                table: "citizen_photo",
                sql: "distance_m >= 0 AND distance_m <> 'NaN'::float8 AND distance_m <> 'Infinity'::float8");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_citizen_photo_distance_m",
                table: "citizen_photo");

            migrationBuilder.DropColumn(
                name: "distance_m",
                table: "citizen_photo");

            migrationBuilder.DropColumn(
                name: "taken_at",
                table: "citizen_photo");
        }
    }
}
