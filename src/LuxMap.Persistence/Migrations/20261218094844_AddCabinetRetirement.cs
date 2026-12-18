using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LuxMap.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCabinetRetirement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "retired_at",
                table: "electrical_cabinet",
                type: "timestamp with time zone",
                nullable: true);

            // CABINET-RETIRE: nothing new is attached to a retired cabinet, whichever path writes it. FOR SHARE waits for a
            // retirement in progress (it holds FOR UPDATE) and then reads what it committed.
            migrationBuilder.Sql("""
                CREATE FUNCTION luxmap_refuse_retired_cabinet() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE retired timestamptz;
                BEGIN
                    IF NEW.cabinet_id IS NULL OR (TG_OP = 'UPDATE' AND NEW.cabinet_id IS NOT DISTINCT FROM OLD.cabinet_id) THEN
                        RETURN NEW;
                    END IF;
                    SELECT retired_at INTO retired FROM electrical_cabinet WHERE cabinet_id = NEW.cabinet_id FOR SHARE;
                    IF retired IS NOT NULL THEN
                        RAISE EXCEPTION 'Cabinet % is retired', NEW.cabinet_id
                            USING ERRCODE = '23514', CONSTRAINT = 'cabinet_not_retired';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER feeder_cabinet_not_retired BEFORE INSERT OR UPDATE OF cabinet_id ON feeder
                    FOR EACH ROW EXECUTE FUNCTION luxmap_refuse_retired_cabinet();
                CREATE TRIGGER iot_node_cabinet_not_retired BEFORE INSERT OR UPDATE OF cabinet_id ON iot_node
                    FOR EACH ROW EXECUTE FUNCTION luxmap_refuse_retired_cabinet();
                CREATE TRIGGER work_order_asset_target_cabinet_not_retired BEFORE INSERT ON work_order_asset_target
                    FOR EACH ROW EXECUTE FUNCTION luxmap_refuse_retired_cabinet();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER feeder_cabinet_not_retired ON feeder;
                DROP TRIGGER iot_node_cabinet_not_retired ON iot_node;
                DROP TRIGGER work_order_asset_target_cabinet_not_retired ON work_order_asset_target;
                DROP FUNCTION luxmap_refuse_retired_cabinet();
                """);

            migrationBuilder.DropColumn(
                name: "retired_at",
                table: "electrical_cabinet");
        }
    }
}
