using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDeviceWarrantyExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "warranty_expiry",
                table: "iot_node",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "warranty_expiry",
                table: "electrical_cabinet",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM electrical_cabinet WHERE warranty_expiry IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM iot_node WHERE warranty_expiry IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot roll back AddDeviceWarrantyExpiry: device warranty dates remain. Preserve them before removing the columns.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropColumn(
                name: "warranty_expiry",
                table: "iot_node");

            migrationBuilder.DropColumn(
                name: "warranty_expiry",
                table: "electrical_cabinet");
        }
    }
}
