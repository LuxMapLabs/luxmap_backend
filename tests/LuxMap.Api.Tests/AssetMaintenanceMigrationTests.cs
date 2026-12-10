using System.Security.Cryptography;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Maintenance;
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Modules.IOT;
using LuxMap.Modules.WorkOrders.Entities;
using LuxMap.Persistence;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using Npgsql;
using Testcontainers.PostgreSql;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class AssetMaintenanceMigrationTests(AssetImportFixture fixture)
{
    private sealed class SystemScope : ICommuneScopeAccessor { public CommuneScope Scope => CommuneScope.SystemWide; }
    private sealed class ManagerActor(string user) : ICurrentActorAccessor
    {
        public string? UserId => user;
        public UserRole? Role => UserRole.Manager;
    }
    private sealed class ReadOnlyAudit : IAuditTrail { public void Record(AuditChange change) => throw new InvalidOperationException("Read-only probe"); }

    [Fact]
    public async Task Real_AMT_and_mixed_asset_ids_sort_across_padding_boundaries_with_equal_transaction_times()
    {
        await using var container = new PostgreSqlBuilder(TestDatabase.Image).WithDatabase("maintenance_ordering_test")
            .WithUsername("ordering_test").WithPassword(RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        var scope = new SystemScope();
        await using var db = new LuxMapDbContext(options.Options, fixture.Services.GetRequiredService<ModuleAssemblyCatalog>(), scope);
        await db.Database.MigrateAsync();
        using var write = db.EnterUnscopedSystemWriteBackdoor();
        var home = new AdministrativeUnit { Name = "maintenance-ordering" };
        var user = new AppUser { Username = "maintenance-ordering", Email = "maintenance-ordering@luxmap.local", FullName = "Ordering",
            PasswordAlgorithm = "unused", Role = UserRole.Manager };
        db.AddRange(home, user); await db.SaveChangesAsync();
        var states = new Dictionary<string, (long Last, bool Called)>();
#pragma warning disable EF1002 // The three sequence identifiers are a fixed test allowlist, never request input.
        foreach (var name in new[] { "cabinet_id_seq", "node_id_seq", "asset_maintenance_id_seq" })
        {
            // Registry-owned sequence names; never caller input.
            var last = await db.Database.SqlQueryRaw<long>($"SELECT last_value AS \"Value\" FROM {name}").SingleAsync();
            var called = await db.Database.SqlQueryRaw<bool>($"SELECT is_called AS \"Value\" FROM {name}").SingleAsync();
            states[name] = (last, called);
        }
#pragma warning restore EF1002
        try
        {
            await db.Database.ExecuteSqlRawAsync("SELECT setval('cabinet_id_seq', 998, true), setval('node_id_seq', 998, true), setval('asset_maintenance_id_seq', 999998, true)");
            await using var tx = await db.Database.BeginTransactionAsync();
            ElectricalCabinet Cabinet() => new() { CommuneId = home.CommuneId, CabinetName = "ordering",
                Geom = new Point(106, 10) { SRID = 4326 }, DataSource = DataSource.Field };
            var lower = Cabinet(); var higher = Cabinet();
            db.Add(lower); await db.SaveChangesAsync(); db.Add(higher); await db.SaveChangesAsync();
            IotNode Node() => new() { CommuneId = home.CommuneId, CabinetId = lower.CabinetId, DataSource = DataSource.Simulated, MaintenanceIntervalMonths = 1 };
            var lowNode = Node(); var highNode = Node();
            db.Add(lowNode); await db.SaveChangesAsync(); db.Add(highNode); await db.SaveChangesAsync();
            var performed = DateTime.UtcNow.AddDays(-1);
            AssetMaintenance Visit() => new() { AssetKind = MaintenanceAssetKind.IotNode, NodeId = lowNode.NodeId, CommuneId = home.CommuneId,
                PerformedAt = performed, PerformedBy = user.UserId, Note = "ordering visit", DataSource = DataSource.Simulated };
            var lowVisit = Visit(); var highVisit = Visit();
            db.Add(lowVisit); await db.SaveChangesAsync(); db.Add(highVisit); await db.SaveChangesAsync();
            await tx.CommitAsync();
            Assert.Equal(lower.CreatedAt, higher.CreatedAt);
            Assert.Equal(lower.CreatedAt, highNode.CreatedAt);
            Assert.Equal(lowVisit.CreatedAt, highVisit.CreatedAt);
            Assert.Equal(999, long.Parse(lower.CabinetId.Split('-')[1], System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(1000, long.Parse(higher.CabinetId.Split('-')[1], System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(999999, long.Parse(lowVisit.MaintenanceId.Split('-')[1], System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(1000000, long.Parse(highVisit.MaintenanceId.Split('-')[1], System.Globalization.CultureInfo.InvariantCulture));
            var service = new AssetMaintenanceService(db, new MaintenanceNodeLookup(), new ManagerActor(user.UserId), scope,
                new ReadOnlyAudit(), TimeProvider.System, new WarrantyOptions());
            var page = PageRequest.Create(pageSize: 200);
            var ascending = await service.HistoryAsync(new(MaintenanceAssetKind.IotNode, lowNode.NodeId, Sort: "performed_at"), page, default);
            Assert.Equal(new[] { lowVisit.MaintenanceId, highVisit.MaintenanceId }, ascending.Items.Select(m => m.MaintenanceId));
            var descending = await service.HistoryAsync(new(MaintenanceAssetKind.IotNode, lowNode.NodeId), page, default);
            Assert.Equal(new[] { highVisit.MaintenanceId, lowVisit.MaintenanceId }, descending.Items.Select(m => m.MaintenanceId));
            foreach (var sort in new[] { "next_maintenance_due", "-next_maintenance_due", "last_maintained_at", "-last_maintained_at" })
            {
                var due = await service.DueAsync(new(Statuses: [MaintenanceStatus.Unknown, MaintenanceStatus.Upcoming], Sort: sort), page, default);
                Assert.Equal(4, due.Total);
                // Known date first in either direction; equal unknown dates retain creation/kind/numeric-ID order.
                Assert.Equal(new[] { lowNode.NodeId, lower.CabinetId, higher.CabinetId, highNode.NodeId }, due.Items.Select(a => a.AssetId));
            }
        }
        finally
        {
            foreach (var (name, state) in states)
                await db.Database.ExecuteSqlAsync($"SELECT setval(CAST({name} AS regclass), {state.Last}, {state.Called})");
        }
    }

    [Fact]
    public async Task Catalog_raw_SQL_guards_and_guarded_down_up_preserve_the_approved_C_schema()
    {
        // TRUNCATE and Down probes run only in this disposable database, never the shared fixture DB.
        await using var container = new PostgreSqlBuilder(TestDatabase.Image).WithDatabase("asset_maintenance_migration_test")
            .WithUsername("migration_test").WithPassword(RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, fixture.Services.GetRequiredService<ModuleAssemblyCatalog>(), new SystemScope());
        var migrator = db.GetService<IMigrator>();
        var all = db.Database.GetMigrations().ToArray();
        var migration = all.Single(x => x.EndsWith("_AddAssetRegisterAndMaintenanceHistory", StringComparison.Ordinal));
        var previous = all[Array.IndexOf(all, migration) - 1];
        await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        await migrator.MigrateAsync(previous); await migrator.MigrateAsync();
        var down = migrator.GenerateScript(migration, previous);
        Assert.True(down.IndexOf("rollback must retain their schema", StringComparison.Ordinal) < down.IndexOf("DROP TABLE", StringComparison.Ordinal));
        Assert.Equal(8, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM information_schema.columns WHERE table_schema = 'public' AND is_nullable = 'YES' AND
                ((table_name = 'pole' AND column_name IN ('install_date','managing_unit')) OR
                 (table_name = 'iot_node' AND column_name IN ('install_date','maintenance_interval_months')) OR
                 (table_name = 'electrical_cabinet' AND column_name IN ('install_date','managing_unit','rated_capacity_kva','maintenance_interval_months')))
            """).SingleAsync());
        Assert.Equal(6, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_constraint WHERE conrelid = 'asset_maintenance'::regclass AND contype = 'f' AND confdeltype = 'r'
            """).SingleAsync());
        Assert.Equal(new[] { "ck_asset_maintenance_asset_kind", "ck_asset_maintenance_data_source", "ck_asset_maintenance_node_source",
                "ck_asset_maintenance_note", "ck_asset_maintenance_target", "ck_asset_maintenance_time" },
            await db.Database.SqlQuery<string>($"""
                SELECT conname AS "Value" FROM pg_constraint WHERE conrelid = 'asset_maintenance'::regclass AND contype = 'c' ORDER BY conname
                """).ToArrayAsync());
        Assert.Equal("FOREIGN KEY (work_order_id, commune_id) REFERENCES work_order(work_order_id, commune_id) ON DELETE RESTRICT",
            await db.Database.SqlQuery<string>($"""
                SELECT pg_get_constraintdef(oid) AS "Value" FROM pg_constraint WHERE conname = 'fk_asset_maintenance_work_order_same_commune'
                """).SingleAsync());
        Assert.Equal(1, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_constraint WHERE conrelid = 'asset_maintenance'::regclass
                AND confrelid = 'iot_node_identity'::regclass AND contype = 'f'
            """).SingleAsync());
        var indexes = await db.Database.SqlQuery<string>($"""
            SELECT indexname AS "Value" FROM pg_indexes WHERE tablename = 'asset_maintenance' ORDER BY indexname
            """).ToArrayAsync();
        Assert.Equal(new[] { "ix_asset_maintenance_cabinet_time", "ix_asset_maintenance_commune_id", "ix_asset_maintenance_commune_time",
            "ix_asset_maintenance_node_time", "ix_asset_maintenance_performed_by", "ix_asset_maintenance_pole_id_commune_id", "ix_asset_maintenance_pole_time", "ix_asset_maintenance_work_order", "pk_asset_maintenance", "ux_asset_maintenance_client_op", "ux_asset_maintenance_wo_cabinet", "ux_asset_maintenance_wo_node" }, indexes);
        Assert.Equal(1, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_indexes WHERE indexname = 'ix_asset_maintenance_commune_id' AND indexdef NOT LIKE '%WHERE%'
            """).SingleAsync());
        Assert.Equal(1, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_trigger WHERE tgrelid = 'asset_maintenance'::regclass AND tgname = 'asset_maintenance_immutable' AND NOT tgisinternal
            """).SingleAsync());

        using var write = db.EnterUnscopedSystemWriteBackdoor();
        var home = new AdministrativeUnit { Name = "maintenance-schema-home" };
        var foreign = new AdministrativeUnit { Name = "maintenance-schema-foreign" };
        var user = new AppUser { Username = "maintenance-schema-user", Email = "maintenance-schema@luxmap.local", FullName = "maintenance schema",
            PasswordAlgorithm = "unused", Role = UserRole.Manager };
        db.AddRange(home, foreign, user); await db.SaveChangesAsync();
        var cabinet = new ElectricalCabinet { CommuneId = home.CommuneId, CabinetName = "maintenance schema", DataSource = DataSource.Field,
            Geom = new Point(106, 10) { SRID = 4326 } };
        var pole = new Pole { CommuneId = home.CommuneId, DataSource = DataSource.Field };
        var foreignOrder = new WorkOrder { CommuneId = foreign.CommuneId, Title = "C FK only", TaskKind = TaskKind.Inspection,
            WoStatus = WorkOrderStatus.Open, CreatedBy = user.UserId };
        db.AddRange(cabinet, pole, foreignOrder); await db.SaveChangesAsync();
        var node = new IotNode { CommuneId = home.CommuneId, CabinetId = cabinet.CabinetId, DataSource = DataSource.CalibrationRig };
        db.Add(node); await db.SaveChangesAsync();

        foreach (var value in new[] { 0d, -1d, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            await RefusedSql(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE electrical_cabinet SET rated_capacity_kva = {value} WHERE cabinet_id = {cabinet.CabinetId}"), "23514", "ck_cabinet_rated_capacity");
        foreach (var value in new[] { 0, 121 })
        {
            await RefusedSql(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE electrical_cabinet SET maintenance_interval_months = {value} WHERE cabinet_id = {cabinet.CabinetId}"), "23514", "ck_cabinet_maintenance_interval");
            await RefusedSql(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE iot_node SET maintenance_interval_months = {value} WHERE node_id = {node.NodeId}"), "23514", "ck_iot_node_maintenance_interval");
        }
        foreach (var value in new[] { "   ", new string('u', 257) })
        {
            await RefusedSql(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE electrical_cabinet SET managing_unit = {value} WHERE cabinet_id = {cabinet.CabinetId}"), "23514", "ck_cabinet_managing_unit");
            await RefusedSql(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE pole SET managing_unit = {value} WHERE pole_id = {pole.PoleId}"), "23514", "ck_pole_managing_unit");
        }

        Task<int> Insert(string kind = "cabinet", string? cabinetId = null, string? nodeId = null,
            string? commune = null, string dataSource = "field", string note = "visit", DateTime? performed = null, string? order = null, Guid? op = null, DateTime? created = null)
            => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO asset_maintenance (asset_kind,cabinet_id,node_id,commune_id,performed_at,performed_by,note,data_source,work_order_id,client_op_id,created_at)
                VALUES ({kind},{cabinetId},{nodeId},{commune ?? home.CommuneId},{performed ?? DateTime.UtcNow},{user.UserId},{note},{dataSource},{order},{op},{created ?? DateTime.UtcNow})
                """);
        await RefusedSql(() => Insert("cabinet"), "23514", "ck_asset_maintenance_target");
        await RefusedSql(() => Insert("cabinet", cabinet.CabinetId, node.NodeId), "23514", "ck_asset_maintenance_target");
        await RefusedSql(() => Insert("cabinet", cabinet.CabinetId, commune: foreign.CommuneId), "23503", "fk_asset_maintenance_electrical_cabinet_cabinet_id_commune_id");
        await RefusedSql(() => Insert("iot_node", nodeId: node.NodeId, commune: foreign.CommuneId, dataSource: "simulated"), "23503", "fk_asset_maintenance_iot_node_identity_node_id_commune_id");
        await RefusedSql(() => Insert("cabinet", cabinet.CabinetId, order: foreignOrder.WorkOrderId), "23503", "fk_asset_maintenance_work_order_same_commune");
        foreach (var dataSource in new[] { "field", "public_imagery" })
            await RefusedSql(() => Insert("iot_node", nodeId: node.NodeId, dataSource: dataSource), "23514", "ck_asset_maintenance_node_source");
        foreach (var note in new[] { " ", new string('x', 2001) })
            await RefusedSql(() => Insert(cabinetId: cabinet.CabinetId, note: note), "23514", "ck_asset_maintenance_note");
        foreach (var time in new[] { DateTime.MinValue, DateTime.MaxValue, DateTime.UtcNow.AddMinutes(6) })
            await RefusedSql(() => Insert(cabinetId: cabinet.CabinetId, performed: DateTime.SpecifyKind(time, DateTimeKind.Utc)), "23514", "ck_asset_maintenance_time");
        foreach (var time in new[] { DateTime.MinValue, DateTime.MaxValue })
            await RefusedSql(() => Insert(cabinetId: cabinet.CabinetId, created: DateTime.SpecifyKind(time, DateTimeKind.Utc)), "23514", "ck_asset_maintenance_time");
        var key = Guid.NewGuid();
        await Insert(cabinetId: cabinet.CabinetId, op: key);
        await RefusedSql(() => Insert(cabinetId: cabinet.CabinetId, op: key), "23505", "ux_asset_maintenance_client_op");
        await Insert("iot_node", nodeId: node.NodeId, dataSource: "calibration_rig");
        await RefusedSql(() => db.Database.ExecuteSqlRawAsync("UPDATE asset_maintenance SET note = 'tampered' WHERE asset_kind = 'cabinet'"), "55000");
        await RefusedSql(() => db.Database.ExecuteSqlRawAsync("DELETE FROM asset_maintenance WHERE asset_kind = 'cabinet'"), "55000");
        await RefusedSql(() => db.Database.ExecuteSqlRawAsync("TRUNCATE asset_maintenance"), "55000");
        await RefusedDown();
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
            await db.Database.ExecuteSqlRawAsync("DELETE FROM asset_maintenance WHERE asset_kind IN ('cabinet','iot_node')");
            await tx.CommitAsync();
        }
        // Probe each of the eight rollback guards independently; no fixture datum is discarded.
#pragma warning disable EF1002 // Only fixed identifiers/literals from this test's allowlist; IDs remain SQL parameters.
        foreach (var (table, column, idColumn, id, literal) in new[]
        {
            ("pole", "install_date", "pole_id", pole.PoleId, "DATE '2020-01-01'"),
            ("pole", "managing_unit", "pole_id", pole.PoleId, "'power unit'"),
            ("iot_node", "install_date", "node_id", node.NodeId, "DATE '2020-01-01'"),
            ("iot_node", "maintenance_interval_months", "node_id", node.NodeId, "1"),
            ("electrical_cabinet", "install_date", "cabinet_id", cabinet.CabinetId, "DATE '2020-01-01'"),
            ("electrical_cabinet", "managing_unit", "cabinet_id", cabinet.CabinetId, "'power unit'"),
            ("electrical_cabinet", "rated_capacity_kva", "cabinet_id", cabinet.CabinetId, "1.5"),
            ("electrical_cabinet", "maintenance_interval_months", "cabinet_id", cabinet.CabinetId, "120"),
        })
        {
            // Identifiers/literals are the fixed test allowlist above; the ID is parameterized.
            await db.Database.ExecuteSqlRawAsync($"UPDATE {table} SET {column} = {literal} WHERE {idColumn} = {{0}}", id);
            await RefusedDown();
            await db.Database.ExecuteSqlRawAsync($"UPDATE {table} SET {column} = NULL WHERE {idColumn} = {{0}}", id);
        }
#pragma warning restore EF1002
        var audit = new AuditEvent { CommuneId = home.CommuneId, EntityType = AuditEntityType.AssetMaintenance,
            EntityId = "retained-history", ActorKind = AuditActorKind.System, Action = AuditAction.Created,
            OccurredAt = DateTime.UtcNow, CorrelationId = "maintenance-schema", AfterState = "{}" };
        db.Add(audit); await db.SaveChangesAsync(); await RefusedDown();
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM audit_event WHERE audit_id = {audit.AuditId}");
            await tx.CommitAsync();
        }
        db.ChangeTracker.Clear(); await migrator.MigrateAsync(previous); await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());

        async Task RefusedDown()
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
            Assert.Contains("rollback must retain their schema", error.MessageText);
            Assert.Contains(migration, await db.Database.GetAppliedMigrationsAsync());
        }
    }

    [Fact]
    public async Task Pole_migration_preserves_old_rows_enforces_XOR_and_scope_and_refuses_lossy_down()
    {
        await using var container = new PostgreSqlBuilder(TestDatabase.Image).WithDatabase("pole_maintenance_migration_test")
            .WithUsername("migration_test").WithPassword(RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, fixture.Services.GetRequiredService<ModuleAssemblyCatalog>(), new SystemScope());
        var migrator = db.GetService<IMigrator>();
        var all = db.Database.GetMigrations().ToArray();
        var migration = all.Single(x => x.EndsWith("_AddPoleAssetMaintenance", StringComparison.Ordinal));
        var previous = all[Array.IndexOf(all, migration) - 1];
        Assert.DoesNotContain(db.Model.FindEntityType(typeof(Pole))!.GetKeys(),
            key => key.Properties.Any(p => p.Name == nameof(Pole.CommuneId)));
        await migrator.MigrateAsync(previous);
        using var write = db.EnterUnscopedSystemWriteBackdoor();
        var home = new AdministrativeUnit { Name = "pole-maintenance-home" };
        var foreign = new AdministrativeUnit { Name = "pole-maintenance-foreign" };
        var user = new AppUser { Username = "pole-maintenance-user", Email = "pole-maintenance@luxmap.local", FullName = "Pole maintenance",
            PasswordAlgorithm = "unused", Role = UserRole.Manager };
        db.AddRange(home, foreign, user); await db.SaveChangesAsync();
        var cabinet = new ElectricalCabinet { CommuneId = home.CommuneId, CabinetName = "pole maintenance schema", DataSource = DataSource.Field,
            Geom = new Point(106, 10) { SRID = 4326 } };
        var pole = new Pole { CommuneId = home.CommuneId, DataSource = DataSource.Field };
        db.AddRange(cabinet, pole); await db.SaveChangesAsync();
        // The current AssetMaintenance model has pole_id; insert old history using only old columns.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO asset_maintenance (asset_kind,cabinet_id,commune_id,performed_at,performed_by,note,data_source)
            VALUES ('cabinet',{cabinet.CabinetId},{home.CommuneId},now(),{user.UserId},'old visit','field')
            """);
        await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(1, await db.Set<AssetMaintenance>().CountAsync());
        await migrator.MigrateAsync(previous); // Old cabinet history must not prevent this narrower rollback.
        Assert.Equal(1, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_constraint WHERE conrelid = 'pole'::regclass AND conname = 'ak_pole_photo_target'
            """).SingleAsync());
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM asset_maintenance").SingleAsync());
        await migrator.MigrateAsync();
        Assert.Equal("FOREIGN KEY (pole_id, commune_id) REFERENCES pole(pole_id, commune_id) ON DELETE RESTRICT",
            await db.Database.SqlQuery<string>($"""
                SELECT pg_get_constraintdef(oid) AS "Value" FROM pg_constraint WHERE conname = 'fk_asset_maintenance_pole_pole_id_commune_id'
                """).SingleAsync());
        var index = await db.Database.SqlQuery<string>($"""
            SELECT indexdef AS "Value" FROM pg_indexes WHERE indexname = 'ix_asset_maintenance_pole_time'
            """).SingleAsync();
        Assert.Contains("(commune_id, pole_id, performed_at DESC, maintenance_id)", index);
        Assert.Equal(1, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_indexes WHERE indexname = 'ix_asset_maintenance_commune_id' AND indexdef NOT LIKE '%WHERE%'
            """).SingleAsync());
        Task<int> Insert(string kind, string? poleId, string? cabinetId = null, string? nodeId = null, string? commune = null)
            => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO asset_maintenance (asset_kind,pole_id,cabinet_id,node_id,commune_id,performed_at,performed_by,note,data_source)
                VALUES ({kind},{poleId},{cabinetId},{nodeId},{commune ?? home.CommuneId},now(),{user.UserId},'pole visit',{(kind == "iot_node" ? "simulated" : "field")})
                """);
        await RefusedSql(() => Insert("pole", null), "23514", "ck_asset_maintenance_target");
        await RefusedSql(() => Insert("pole", pole.PoleId, cabinet.CabinetId), "23514", "ck_asset_maintenance_target");
        await RefusedSql(() => Insert("pole", pole.PoleId, nodeId: "invalid-node"), "23514", "ck_asset_maintenance_target");
        await RefusedSql(() => Insert("cabinet", pole.PoleId, cabinet.CabinetId), "23514", "ck_asset_maintenance_target");
        await RefusedSql(() => Insert("iot_node", pole.PoleId, nodeId: "invalid-node"), "23514", "ck_asset_maintenance_target");
        await RefusedSql(() => Insert("pole", pole.PoleId, commune: foreign.CommuneId), "23503", "fk_asset_maintenance_pole_pole_id_commune_id");
        await RefusedSql(() => Insert("pole", "POLE-missing"), "23503", "fk_asset_maintenance_pole_pole_id_commune_id");
        await Insert("pole", pole.PoleId);
        await RefusedSql(() => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole WHERE pole_id = {pole.PoleId}"), "23503", "fk_asset_maintenance_pole_pole_id_commune_id");
        await RefusedSql(() => db.Database.ExecuteSqlRawAsync("UPDATE asset_maintenance SET note = 'changed' WHERE asset_kind = 'pole'"), "55000");
        await RefusedSql(() => db.Database.ExecuteSqlRawAsync("DELETE FROM asset_maintenance WHERE asset_kind = 'pole'"), "55000");
        await RefusedSql(() => db.Database.ExecuteSqlRawAsync("TRUNCATE asset_maintenance"), "55000");
        var error = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        Assert.Contains("Pole maintenance history exists", error.MessageText);
        Assert.Contains(migration, await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(2, await db.Set<AssetMaintenance>().CountAsync());
        // Disposable database only: remove this test's pole row to check the symmetric empty Down/Up.
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
            await db.Database.ExecuteSqlRawAsync("DELETE FROM asset_maintenance WHERE asset_kind = 'pole'");
            await tx.CommitAsync();
        }
        await migrator.MigrateAsync(previous); await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(1, await db.Set<AssetMaintenance>().CountAsync());
    }

    private static async Task RefusedSql(Func<Task<int>> operation, string code, string? constraint = null)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(operation);
        Assert.Equal(code, error.SqlState);
        if (constraint is not null) Assert.Equal(constraint, error.ConstraintName);
    }
}
