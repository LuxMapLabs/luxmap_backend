using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSegmentOutageClustering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_change_new_value",
                table: "system_setting_change");

            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_change_old_value",
                table: "system_setting_change");

            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_key",
                table: "system_setting");

            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_value",
                table: "system_setting");

            migrationBuilder.DropCheckConstraint(
                name: "ck_artifact_version_component",
                table: "artifact_version");

            migrationBuilder.AddColumn<int>(
                name: "min_members",
                table: "fault_cluster",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_change_new_value",
                table: "system_setting_change",
                sql: "new_value <> 'NaN'::float8 AND new_value <> 'Infinity'::float8 AND new_value <> '-Infinity'::float8 AND CASE key WHEN 'dim_threshold_ratio' THEN new_value BETWEEN 0.5 AND 0.95 WHEN 'iot_offline_after_minutes' THEN new_value BETWEEN 5 AND 1440 AND new_value = trunc(new_value) WHEN 'segment_outage_min_poles' THEN new_value BETWEEN 2 AND 10 AND new_value = trunc(new_value) ELSE false END");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_change_old_value",
                table: "system_setting_change",
                sql: "old_value <> 'NaN'::float8 AND old_value <> 'Infinity'::float8 AND old_value <> '-Infinity'::float8 AND CASE key WHEN 'dim_threshold_ratio' THEN old_value BETWEEN 0.5 AND 0.95 WHEN 'iot_offline_after_minutes' THEN old_value BETWEEN 5 AND 1440 AND old_value = trunc(old_value) WHEN 'segment_outage_min_poles' THEN old_value BETWEEN 2 AND 10 AND old_value = trunc(old_value) ELSE false END");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_key",
                table: "system_setting",
                sql: "key IN ('dim_threshold_ratio', 'iot_offline_after_minutes', 'segment_outage_min_poles')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_value",
                table: "system_setting",
                sql: "value <> 'NaN'::float8 AND value <> 'Infinity'::float8 AND value <> '-Infinity'::float8 AND CASE key WHEN 'dim_threshold_ratio' THEN value BETWEEN 0.5 AND 0.95 WHEN 'iot_offline_after_minutes' THEN value BETWEEN 5 AND 1440 AND value = trunc(value) WHEN 'segment_outage_min_poles' THEN value BETWEEN 2 AND 10 AND value = trunc(value) ELSE false END");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fault_cluster_min_members",
                table: "fault_cluster",
                sql: "min_members IS NULL OR min_members >= 2");

            migrationBuilder.AddCheckConstraint(
                name: "ck_artifact_version_component",
                table: "artifact_version",
                sql: "component IN ('clock_algorithm','association_algorithm','classification_algorithm','cv_model','frame_extractor','clustering_algorithm','node_firmware','lux_module_firmware')");

            // SystemSettingValues.ReadAsync throws on a missing row, so the key is seeded with the CHECK that admits it (SF-3).
            migrationBuilder.Sql("INSERT INTO system_setting (key, value) VALUES ('segment_outage_min_poles', 3);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The narrower CHECKs below cannot hold a clustering version or a change of the new setting, and both tables are
            // append-only, so there is no way to clear them first. Refuse with a reason instead of failing half-way (traps/migrations.md).
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM artifact_version WHERE component = 'clustering_algorithm')
                       OR EXISTS (SELECT 1 FROM system_setting_change WHERE key = 'segment_outage_min_poles')
                       OR EXISTS (SELECT 1 FROM fault_cluster WHERE min_members IS NOT NULL) THEN
                        RAISE EXCEPTION 'AddSegmentOutageClustering cannot be rolled back: segment outages or changes of segment_outage_min_poles are recorded';
                    END IF;
                END $$;
                """);
            migrationBuilder.Sql("DELETE FROM system_setting WHERE key = 'segment_outage_min_poles';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_change_new_value",
                table: "system_setting_change");

            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_change_old_value",
                table: "system_setting_change");

            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_key",
                table: "system_setting");

            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_value",
                table: "system_setting");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fault_cluster_min_members",
                table: "fault_cluster");

            migrationBuilder.DropCheckConstraint(
                name: "ck_artifact_version_component",
                table: "artifact_version");

            migrationBuilder.DropColumn(
                name: "min_members",
                table: "fault_cluster");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_change_new_value",
                table: "system_setting_change",
                sql: "new_value <> 'NaN'::float8 AND new_value <> 'Infinity'::float8 AND new_value <> '-Infinity'::float8 AND CASE key WHEN 'dim_threshold_ratio' THEN new_value BETWEEN 0.5 AND 0.95 WHEN 'iot_offline_after_minutes' THEN new_value BETWEEN 5 AND 1440 AND new_value = trunc(new_value) ELSE false END");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_change_old_value",
                table: "system_setting_change",
                sql: "old_value <> 'NaN'::float8 AND old_value <> 'Infinity'::float8 AND old_value <> '-Infinity'::float8 AND CASE key WHEN 'dim_threshold_ratio' THEN old_value BETWEEN 0.5 AND 0.95 WHEN 'iot_offline_after_minutes' THEN old_value BETWEEN 5 AND 1440 AND old_value = trunc(old_value) ELSE false END");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_key",
                table: "system_setting",
                sql: "key IN ('dim_threshold_ratio', 'iot_offline_after_minutes')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_value",
                table: "system_setting",
                sql: "value <> 'NaN'::float8 AND value <> 'Infinity'::float8 AND value <> '-Infinity'::float8 AND CASE key WHEN 'dim_threshold_ratio' THEN value BETWEEN 0.5 AND 0.95 WHEN 'iot_offline_after_minutes' THEN value BETWEEN 5 AND 1440 AND value = trunc(value) ELSE false END");

            migrationBuilder.AddCheckConstraint(
                name: "ck_artifact_version_component",
                table: "artifact_version",
                sql: "component IN ('clock_algorithm','association_algorithm','classification_algorithm','cv_model','frame_extractor','node_firmware','lux_module_firmware')");
        }
    }
}
