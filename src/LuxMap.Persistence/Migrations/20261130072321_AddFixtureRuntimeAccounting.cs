using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFixtureRuntimeAccounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "rated_lifetime_hours",
                table: "fixture",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "runtime_tracked_from",
                table: "fixture",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "runtime_updated_at",
                table: "fixture",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "total_on_seconds",
                table: "fixture",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "ak_fixture_fixture_id_commune_id",
                table: "fixture",
                columns: new[] { "fixture_id", "commune_id" });

            migrationBuilder.CreateTable(
                name: "fixture_runtime_binding",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    fixture_id = table.Column<string>(type: "text", nullable: false),
                    feeder_id = table.Column<string>(type: "text", nullable: false),
                    from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_observed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fixture_runtime_binding", x => x.id);
                    table.CheckConstraint("ck_fixture_runtime_binding_time", "last_observed_at >= \"from\" AND (until IS NULL OR until >= \"from\")");
                    table.ForeignKey(
                        name: "fk_fixture_runtime_binding_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixture_runtime_binding_feeder_feeder_id_commune_id",
                        columns: x => new { x.feeder_id, x.commune_id },
                        principalTable: "feeder",
                        principalColumns: new[] { "feeder_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixture_runtime_binding_fixture_fixture_id_commune_id",
                        columns: x => new { x.fixture_id, x.commune_id },
                        principalTable: "fixture",
                        principalColumns: new[] { "fixture_id", "commune_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "fixture_runtime_cursor",
                columns: table => new
                {
                    feeder_id = table.Column<string>(type: "text", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    received_through = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fixture_runtime_cursor", x => x.feeder_id);
                    table.ForeignKey(
                        name: "fk_fixture_runtime_cursor_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixture_runtime_cursor_feeder_feeder_id_commune_id",
                        columns: x => new { x.feeder_id, x.commune_id },
                        principalTable: "feeder",
                        principalColumns: new[] { "feeder_id", "commune_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "fixture_runtime_sample",
                columns: table => new
                {
                    feeder_id = table.Column<string>(type: "text", nullable: false),
                    sample_key = table.Column<string>(type: "text", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false),
                    server_id = table.Column<string>(type: "text", nullable: false),
                    device_id = table.Column<string>(type: "text", nullable: false),
                    session_id = table.Column<string>(type: "text", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    window_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    measured_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    is_on = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fixture_runtime_sample", x => new { x.feeder_id, x.sample_key });
                    table.CheckConstraint("ck_fixture_runtime_sample_sequence", "sequence >= 0");
                    table.ForeignKey(
                        name: "fk_fixture_runtime_sample_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixture_runtime_sample_feeder_feeder_id_commune_id",
                        columns: x => new { x.feeder_id, x.commune_id },
                        principalTable: "feeder",
                        principalColumns: new[] { "feeder_id", "commune_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_fixture_rated_lifetime_hours",
                table: "fixture",
                sql: "rated_lifetime_hours IS NULL OR (rated_lifetime_hours > 0 AND rated_lifetime_hours <= 10000000)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fixture_total_on_seconds",
                table: "fixture",
                sql: "total_on_seconds IS NULL OR (total_on_seconds >= 0 AND total_on_seconds < 'Infinity'::float8)");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_binding_commune_id",
                table: "fixture_runtime_binding",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_binding_feeder_id",
                table: "fixture_runtime_binding",
                column: "feeder_id");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_binding_feeder_id_commune_id",
                table: "fixture_runtime_binding",
                columns: new[] { "feeder_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_binding_fixture_id",
                table: "fixture_runtime_binding",
                column: "fixture_id",
                unique: true,
                filter: "until IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_binding_fixture_id_commune_id",
                table: "fixture_runtime_binding",
                columns: new[] { "fixture_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_cursor_commune_id",
                table: "fixture_runtime_cursor",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_cursor_feeder_id_commune_id",
                table: "fixture_runtime_cursor",
                columns: new[] { "feeder_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_sample_commune_id",
                table: "fixture_runtime_sample",
                column: "commune_id");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_sample_feeder_id_commune_id",
                table: "fixture_runtime_sample",
                columns: new[] { "feeder_id", "commune_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fixture_runtime_sample_feeder_id_measured_at",
                table: "fixture_runtime_sample",
                columns: new[] { "feeder_id", "measured_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fixture_runtime_binding");

            migrationBuilder.DropTable(
                name: "fixture_runtime_cursor");

            migrationBuilder.DropTable(
                name: "fixture_runtime_sample");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_fixture_fixture_id_commune_id",
                table: "fixture");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fixture_rated_lifetime_hours",
                table: "fixture");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fixture_total_on_seconds",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "rated_lifetime_hours",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "runtime_tracked_from",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "runtime_updated_at",
                table: "fixture");

            migrationBuilder.DropColumn(
                name: "total_on_seconds",
                table: "fixture");
        }
    }
}
