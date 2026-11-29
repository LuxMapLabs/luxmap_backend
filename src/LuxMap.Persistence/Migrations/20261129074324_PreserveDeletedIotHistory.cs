using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PreserveDeletedIotHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_fault_iot_node_origin_node_id_commune_id",
                table: "fault");

            migrationBuilder.DropForeignKey(
                name: "fk_iot_node_firmware_iot_node_node_id_commune_id",
                table: "iot_node_firmware");

            migrationBuilder.DropForeignKey(
                name: "fk_lighting_command_iot_node_node_id_commune_id",
                table: "lighting_command");

            migrationBuilder.CreateTable(
                name: "iot_node_identity",
                columns: table => new
                {
                    node_id = table.Column<string>(type: "text", nullable: false),
                    commune_id = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_iot_node_identity", x => x.node_id);
                    table.UniqueConstraint("ak_iot_node_identity_node_id_commune_id", x => new { x.node_id, x.commune_id });
                    table.ForeignKey(
                        name: "fk_iot_node_identity_administrative_unit_commune_id",
                        column: x => x.commune_id,
                        principalTable: "administrative_unit",
                        principalColumn: "commune_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_iot_node_identity_commune_id",
                table: "iot_node_identity",
                column: "commune_id");

            migrationBuilder.Sql("""
                INSERT INTO iot_node_identity (node_id, commune_id, created_at)
                SELECT node_id, commune_id, created_at FROM iot_node;

                CREATE FUNCTION preserve_iot_node_identity() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        UPDATE iot_node_identity SET deleted_at = clock_timestamp()
                        WHERE node_id = OLD.node_id AND commune_id = OLD.commune_id;
                        RETURN OLD;
                    END IF;
                    INSERT INTO iot_node_identity (node_id, commune_id, created_at)
                    VALUES (NEW.node_id, NEW.commune_id, NEW.created_at)
                    ON CONFLICT (node_id) DO UPDATE SET created_at = iot_node_identity.created_at
                    WHERE iot_node_identity.commune_id = NEW.commune_id AND iot_node_identity.deleted_at IS NULL;
                    IF NOT FOUND THEN
                        RAISE EXCEPTION 'IoT node ID is reserved by its history' USING ERRCODE = '23505';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER tr_iot_node_identity AFTER INSERT OR DELETE ON iot_node
                FOR EACH ROW EXECUTE FUNCTION preserve_iot_node_identity();
                """);

            migrationBuilder.AddForeignKey(
                name: "fk_fault_iot_node_identity_origin_node_id_commune_id",
                table: "fault",
                columns: new[] { "origin_node_id", "commune_id" },
                principalTable: "iot_node_identity",
                principalColumns: new[] { "node_id", "commune_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_iot_node_firmware_iot_node_identity_node_id_commune_id",
                table: "iot_node_firmware",
                columns: new[] { "node_id", "commune_id" },
                principalTable: "iot_node_identity",
                principalColumns: new[] { "node_id", "commune_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_lighting_command_iot_node_identity_node_id_commune_id",
                table: "lighting_command",
                columns: new[] { "node_id", "commune_id" },
                principalTable: "iot_node_identity",
                principalColumns: new[] { "node_id", "commune_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Never erase histories or fabricate live devices just to satisfy the old foreign keys.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM fault f WHERE f.origin_node_id IS NOT NULL
                        AND NOT EXISTS (SELECT 1 FROM iot_node n WHERE n.node_id = f.origin_node_id AND n.commune_id = f.commune_id))
                    OR EXISTS (SELECT 1 FROM lighting_command c WHERE NOT EXISTS
                        (SELECT 1 FROM iot_node n WHERE n.node_id = c.node_id AND n.commune_id = c.commune_id))
                    OR EXISTS (SELECT 1 FROM iot_node_firmware h WHERE NOT EXISTS
                        (SELECT 1 FROM iot_node n WHERE n.node_id = h.node_id AND n.commune_id = h.commune_id)) THEN
                        RAISE EXCEPTION 'Cannot roll back: deleted IoT nodes have retained history';
                    END IF;
                END $$;
                DROP TRIGGER tr_iot_node_identity ON iot_node;
                DROP FUNCTION preserve_iot_node_identity();
                """);
            migrationBuilder.DropForeignKey(
                name: "fk_fault_iot_node_identity_origin_node_id_commune_id",
                table: "fault");

            migrationBuilder.DropForeignKey(
                name: "fk_iot_node_firmware_iot_node_identity_node_id_commune_id",
                table: "iot_node_firmware");

            migrationBuilder.DropForeignKey(
                name: "fk_lighting_command_iot_node_identity_node_id_commune_id",
                table: "lighting_command");

            migrationBuilder.DropTable(
                name: "iot_node_identity");

            migrationBuilder.AddForeignKey(
                name: "fk_fault_iot_node_origin_node_id_commune_id",
                table: "fault",
                columns: new[] { "origin_node_id", "commune_id" },
                principalTable: "iot_node",
                principalColumns: new[] { "node_id", "commune_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_iot_node_firmware_iot_node_node_id_commune_id",
                table: "iot_node_firmware",
                columns: new[] { "node_id", "commune_id" },
                principalTable: "iot_node",
                principalColumns: new[] { "node_id", "commune_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_lighting_command_iot_node_node_id_commune_id",
                table: "lighting_command",
                columns: new[] { "node_id", "commune_id" },
                principalTable: "iot_node",
                principalColumns: new[] { "node_id", "commune_id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
