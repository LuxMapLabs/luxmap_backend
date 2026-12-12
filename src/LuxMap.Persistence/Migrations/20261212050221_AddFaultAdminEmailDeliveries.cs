using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFaultAdminEmailDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fault_admin_delivery",
                columns: table => new
                {
                    fault_id = table.Column<string>(type: "text", nullable: false),
                    recipient_user_id = table.Column<string>(type: "text", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    reported_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    next_attempt_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fault_admin_delivery", x => new { x.fault_id, x.recipient_user_id });
                    table.ForeignKey(
                        name: "fk_fault_admin_delivery_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fault_admin_delivery_fault_fault_id",
                        column: x => x.fault_id,
                        principalTable: "fault",
                        principalColumn: "fault_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fault_admin_delivery_commune_id",
                table: "fault_admin_delivery",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_fault_admin_delivery_next_attempt_at",
                table: "fault_admin_delivery",
                column: "next_attempt_at",
                filter: "next_attempt_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fault_admin_delivery");
        }
    }
}
