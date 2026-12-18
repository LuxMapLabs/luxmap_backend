using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIotInspectionReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "iot_inspection_report",
                columns: table => new
                {
                    report_id = table.Column<Guid>(type: "uuid", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    work_order_id = table.Column<string>(type: "text", nullable: false),
                    fault_id = table.Column<string>(type: "text", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    diagnosis = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    diagnosis_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    reported_by = table.Column<string>(type: "text", nullable: false),
                    server_id = table.Column<string>(type: "text", nullable: true),
                    node_id = table.Column<string>(type: "text", nullable: true),
                    feeder_id = table.Column<string>(type: "text", nullable: true),
                    cabinet_id = table.Column<string>(type: "text", nullable: true),
                    anomaly_code = table.Column<string>(type: "text", nullable: false),
                    reported_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    superseded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_by = table.Column<string>(type: "text", nullable: true),
                    completion_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_iot_inspection_report", x => x.report_id);
                    table.CheckConstraint("ck_iot_inspection_diagnosis", "diagnosis IN ('circuit_fault','iot_measurement_fault')");
                    table.CheckConstraint("ck_iot_inspection_note", "char_length(btrim(diagnosis_note)) BETWEEN 1 AND 2000");
                    table.CheckConstraint("ck_iot_inspection_revision", "revision > 0");
                    table.ForeignKey(
                        name: "fk_iot_inspection_report_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_iot_inspection_report_fault_fault_id_commune_id",
                        columns: x => new { x.fault_id, x.commune_id },
                        principalTable: "fault",
                        principalColumns: new[] { "fault_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_iot_inspection_report_work_order_fault_work_order_id_fault_",
                        columns: x => new { x.work_order_id, x.fault_id },
                        principalTable: "work_order_fault",
                        principalColumns: new[] { "work_order_id", "fault_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_iot_inspection_report_work_order_work_order_id_commune_id",
                        columns: x => new { x.work_order_id, x.commune_id },
                        principalTable: "work_order",
                        principalColumns: new[] { "work_order_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "iot_inspection_mail",
                columns: table => new
                {
                    report_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_id = table.Column<string>(type: "text", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    next_attempt_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_iot_inspection_mail", x => new { x.report_id, x.recipient_id });
                    table.ForeignKey(
                        name: "fk_iot_inspection_mail_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_iot_inspection_mail_iot_inspection_report_report_id",
                        column: x => x.report_id,
                        principalTable: "iot_inspection_report",
                        principalColumn: "report_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_iot_inspection_mail_commune_id",
                table: "iot_inspection_mail",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_iot_inspection_mail_next_attempt_at",
                table: "iot_inspection_mail",
                column: "next_attempt_at",
                filter: "next_attempt_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_iot_inspection_report_commune_id",
                table: "iot_inspection_report",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_iot_inspection_report_fault_id_commune_id",
                table: "iot_inspection_report",
                columns: new[] { "fault_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_iot_inspection_report_work_order_id_commune_id",
                table: "iot_inspection_report",
                columns: new[] { "work_order_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_iot_inspection_report_work_order_id_fault_id_revision",
                table: "iot_inspection_report",
                columns: new[] { "work_order_id", "fault_id", "revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM iot_inspection_report) THEN
                    RAISE EXCEPTION 'Cannot roll back AddIotInspectionReports while inspection report history exists.';
                  END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "iot_inspection_mail");

            migrationBuilder.DropTable(
                name: "iot_inspection_report");
        }
    }
}
