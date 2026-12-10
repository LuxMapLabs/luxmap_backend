using System.Security.Cryptography;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using Npgsql;
using Testcontainers.PostgreSql;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class MaintenanceWorkOrderMigrationTests(AssetImportFixture fixture)
{
    private sealed class SystemScope : ICommuneScopeAccessor { public CommuneScope Scope => CommuneScope.SystemWide; }

    [Fact]
    public async Task Maintenance_schema_preserves_C_enforces_typed_scope_and_uniques_and_refuses_lossy_down()
    {
        // Every DDL/Down/raw-constraint probe is confined to this disposable database.
        await using var container = new PostgreSqlBuilder(TestDatabase.Image).WithDatabase("maintenance_wo_migration")
            .WithUsername("maintenance_wo_test").WithPassword(RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>(); PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, fixture.Services.GetRequiredService<ModuleAssemblyCatalog>(), new SystemScope());
        var migrator = db.GetService<IMigrator>();
        var all = db.Database.GetMigrations().ToArray(); var migration = all.Single(m => m.EndsWith("_AddMaintenanceWorkOrders"));
        var before = all[Array.IndexOf(all, migration) - 1];
        await migrator.MigrateAsync(before);
        using var write = db.EnterUnscopedSystemWriteBackdoor();
        var home = new AdministrativeUnit { Name = "maintenance B schema" }; var foreign = new AdministrativeUnit { Name = "maintenance B foreign" };
        var user = new LuxMap.Modules.Identity.Entities.AppUser { Username = "maintenance-b-schema", Email = "maintenance-b-schema@example.invalid",
            FullName = "Schema", PasswordAlgorithm = "unused", Role = UserRole.Manager };
        db.AddRange(home, foreign, user); await db.SaveChangesAsync();
        var cabinet = new ElectricalCabinet { CommuneId = home.CommuneId, CabinetName = "Schema cabinet", DataSource = DataSource.Field,
            Geom = new Point(106, 10) { SRID = 4326 } };
        var otherCabinet = new ElectricalCabinet { CommuneId = foreign.CommuneId, CabinetName = "Foreign cabinet", DataSource = DataSource.Field,
            Geom = new Point(106, 10) { SRID = 4326 } };
        db.AddRange(cabinet, otherCabinet); await db.SaveChangesAsync();
        var node = new IotNode { CommuneId = home.CommuneId, CabinetId = cabinet.CabinetId, DataSource = DataSource.Simulated };
        db.Add(node); await db.SaveChangesAsync();
        var history = new AssetMaintenance { CommuneId = home.CommuneId, AssetKind = MaintenanceAssetKind.Cabinet, CabinetId = cabinet.CabinetId,
            PerformedAt = DateTime.UtcNow.AddDays(-1), PerformedBy = user.UserId, Note = "C history must survive B", DataSource = DataSource.Field };
        db.Add(history); await db.SaveChangesAsync();
        await migrator.MigrateAsync(migration); Assert.False(db.Database.HasPendingModelChanges());
        await migrator.MigrateAsync(before); await migrator.MigrateAsync(migration);
        Assert.Equal(1, await db.Set<AssetMaintenance>().CountAsync());
        var up = migrator.GenerateScript(before, migration); var down = migrator.GenerateScript(migration, before);
        foreach (var unrelated in new[] { "DROP INDEX", "DROP COLUMN", "ALTER COLUMN", "xmin" }) Assert.DoesNotContain(unrelated, up, StringComparison.OrdinalIgnoreCase);
        Assert.True(down.IndexOf("rollback must retain their schema", StringComparison.Ordinal) < down.IndexOf("DROP TABLE", StringComparison.Ordinal));
        Assert.Equal(4, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_constraint WHERE conrelid = 'work_order_asset_target'::regclass AND contype = 'f' AND confdeltype = 'r'
            """).SingleAsync());
        Assert.Equal("FOREIGN KEY (node_id, commune_id) REFERENCES iot_node_identity(node_id, commune_id) ON DELETE RESTRICT",
            await db.Database.SqlQuery<string>($"""
                SELECT pg_get_constraintdef(oid) AS "Value" FROM pg_constraint WHERE conname = 'fk_wo_asset_target_node_same_commune'
                """).SingleAsync());
        Assert.Equal(new[] { "ck_wo_asset_target_kind", "ck_wo_asset_target_position", "ck_wo_asset_target_reference" },
            await db.Database.SqlQuery<string>($"""
                SELECT conname AS "Value" FROM pg_constraint WHERE conrelid = 'work_order_asset_target'::regclass AND contype = 'c' ORDER BY conname
                """).ToArrayAsync());
        Assert.Equal(new[] { "ix_wo_asset_target_cabinet_commune", "ix_wo_asset_target_commune_id", "ix_wo_asset_target_node_commune", "ix_wo_asset_target_work_order_commune",
                "pk_work_order_asset_target", "ux_wo_asset_target_cabinet_active", "ux_wo_asset_target_node_active", "ux_wo_asset_target_order_cabinet", "ux_wo_asset_target_order_node" },
            await db.Database.SqlQuery<string>($"""
                SELECT indexname AS "Value" FROM pg_indexes WHERE tablename = 'work_order_asset_target' ORDER BY indexname
                """).ToArrayAsync());
        Assert.Equal(1, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_indexes WHERE indexname = 'ix_wo_asset_target_commune_id' AND indexdef NOT LIKE '%WHERE%'
            """).SingleAsync());

        // Check the audit-only rollback guard independently of WO/target existence, for both snapshot shapes.
        foreach (var beforeState in new[] { false, true })
        {
            const string snapshot = """{"work_order":{"task_kind":"maintenance"}}""";
            var audit = new AuditEvent
            {
                CommuneId = home.CommuneId, ActorKind = AuditActorKind.User, ActorUserId = user.UserId,
                ActorRole = UserRole.Manager, EntityType = AuditEntityType.WorkOrder, EntityId = "rollback-audit-probe",
                Action = AuditAction.Completed, CorrelationId = "maintenance-b-down-probe",
                BeforeState = beforeState ? snapshot : null, AfterState = beforeState ? null : snapshot,
            };
            db.Add(audit); await db.SaveChangesAsync();
            var auditOnlyDown = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(before));
            Assert.Contains("rollback must retain", auditOnlyDown.MessageText);
            Assert.True(await db.Database.SqlQuery<bool>($"SELECT to_regclass('work_order_asset_target') IS NOT NULL AS \"Value\"").SingleAsync());
            await using var cleanup = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM audit_event WHERE audit_id = {audit.AuditId}");
            await cleanup.CommitAsync();
        }

        WorkOrder Order(string commune) => new() { CommuneId = commune, Title = "Maintenance schema", CreatedBy = user.UserId,
            TaskKind = TaskKind.Maintenance, WoStatus = WorkOrderStatus.Open };
        var first = Order(home.CommuneId); var second = Order(home.CommuneId); var outside = Order(foreign.CommuneId);
        db.AddRange(first, second, outside); await db.SaveChangesAsync();
        async Task Refused(Func<Task> statement, string state)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(statement); Assert.Equal(state, error.SqlState);
            await tx.RollbackAsync();
        }
        Task<int> Target(string wo, int position, string commune, string kind, string? c, string? n) => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO work_order_asset_target(work_order_id, position, commune_id, asset_kind, cabinet_id, node_id)
            VALUES ({wo}, {position}, {commune}, {kind}, {c}, {n})
            """);
        foreach (var (kind, c, n) in new (string, string?, string?)[] { ("pole", cabinet.CabinetId, null), ("cabinet", null, null),
            ("iot_node", null, null), ("cabinet", cabinet.CabinetId, node.NodeId), ("iot_node", cabinet.CabinetId, null) })
            await Refused(() => Target(first.WorkOrderId, 0, home.CommuneId, kind, c, n), "23514");
        await Refused(() => Target(first.WorkOrderId, -1, home.CommuneId, "cabinet", cabinet.CabinetId, null), "23514");
        await Refused(() => Target(first.WorkOrderId, 0, home.CommuneId, "cabinet", otherCabinet.CabinetId, null), "23503");
        await Refused(() => Target(outside.WorkOrderId, 0, foreign.CommuneId, "iot_node", null, node.NodeId), "23503");
        await Refused(() => Target(first.WorkOrderId, 0, home.CommuneId, "iot_node", null, "NODE-missing"), "23503");
        await Target(first.WorkOrderId, 0, home.CommuneId, "cabinet", cabinet.CabinetId, null);
        await Target(first.WorkOrderId, 1, home.CommuneId, "iot_node", null, node.NodeId);
        await Refused(() => Target(second.WorkOrderId, 0, home.CommuneId, "cabinet", cabinet.CabinetId, null), "23505");
        await Refused(() => Target(second.WorkOrderId, 0, home.CommuneId, "iot_node", null, node.NodeId), "23505");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE work_order_asset_target SET released_at = now() WHERE work_order_id = {first.WorkOrderId}");
        await Target(second.WorkOrderId, 0, home.CommuneId, "cabinet", cabinet.CabinetId, null);
        await Refused(() => Target(first.WorkOrderId, 2, home.CommuneId, "cabinet", cabinet.CabinetId, null), "23505");
        await Refused(() => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM electrical_cabinet WHERE cabinet_id = {cabinet.CabinetId}"), "23503");
        await Refused(() => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM iot_node_identity WHERE node_id = {node.NodeId}"), "23503");
        await Refused(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE work_order SET segment_id = 'SEG-invalid' WHERE work_order_id = {first.WorkOrderId}"), "23514");
        Task<int> Visit(string? c, string? n)
        {
            var kind = c == null ? "iot_node" : "cabinet"; var sourceKind = c == null ? "simulated" : "field";
            return db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO asset_maintenance(asset_kind, cabinet_id, node_id, commune_id, performed_at, performed_by, note, work_order_id, data_source)
                VALUES ({kind}, {c}, {n}, {home.CommuneId}, now(), {user.UserId}, 'WO visit', {first.WorkOrderId}, {sourceKind})
                """);
        }
        await Visit(cabinet.CabinetId, null); await Visit(null, node.NodeId);
        await Refused(() => Visit(cabinet.CabinetId, null), "23505"); await Refused(() => Visit(null, node.NodeId), "23505");
        // Guard must fire before dropping any B object; it preserves both log types from C as well.
        var refusedDown = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(before));
        Assert.Contains("rollback must retain", refusedDown.MessageText);
        Assert.Equal(3, await db.Set<AssetMaintenance>().CountAsync());
        Assert.True(await db.Database.SqlQuery<bool>($"SELECT to_regclass('work_order_asset_target') IS NOT NULL AS \"Value\"").SingleAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
