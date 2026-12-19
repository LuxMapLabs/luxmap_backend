using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AllowResolvedIotFaultRecurrence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_fault_iot_diagnostic_active",
                table: "fault");

            migrationBuilder.CreateIndex(
                name: "ux_fault_iot_diagnostic_active",
                table: "fault",
                columns: new[] { "commune_id", "origin_node_id", "feeder_id", "iot_anomaly_code" },
                unique: true,
                filter: "iot_anomaly_code IS NOT NULL AND fault_status IN ('detected','confirmed','in_progress','resolved') AND (fault_status <> 'resolved' OR admin_completed_at IS NULL OR recovered_at IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_fault_iot_diagnostic_active",
                table: "fault");

            migrationBuilder.CreateIndex(
                name: "ux_fault_iot_diagnostic_active",
                table: "fault",
                columns: new[] { "commune_id", "origin_node_id", "feeder_id", "iot_anomaly_code" },
                unique: true,
                filter: "iot_anomaly_code IS NOT NULL AND fault_status IN ('detected','confirmed','in_progress','resolved')");
        }
    }
}
