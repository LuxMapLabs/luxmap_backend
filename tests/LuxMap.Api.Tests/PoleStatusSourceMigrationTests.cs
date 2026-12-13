using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class PoleStatusSourceMigrationTests(AssetImportFixture fixture)
{
    [Fact]
    public async Task Classifies_legacy_rows_only_from_matching_publications()
    {
        const string previous = "20261212103552_AddHardwareFaultAdminCompletion";
        await using var container = new PostgreSqlBuilder(TestDatabase.Image)
            .WithDatabase("pole_status_source_migration_test").WithUsername("migration_test")
            .WithPassword(System.Security.Cryptography.RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, fixture.Services.GetRequiredService<ModuleAssemblyCatalog>(),
            fixture.Services.GetRequiredService<ICommuneScopeAccessor>());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous);

        var commune = await OldSchemaCommune.InsertAsync(db, "Pole status source backfill");
        var user = new AppUser { Username = "legacy-repair", FullName = "Legacy actor", Email = "legacy-repair@example.invalid",
            Role = UserRole.Manager, PasswordHash = "unused", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow };
        await OldSchemaUser.InsertAsync(db, user);
        var observedAt = new DateTime(2026, 12, 12, 15, 47, 42, DateTimeKind.Utc);
        var publishedAt = observedAt.AddMinutes(3);
        var segment = Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO road_segment (commune_id, segment_name, road_class, data_source, geom, length_m)
            VALUES ({commune}, 'Legacy road', 'inter_village', 'simulated', ST_GeomFromText('LINESTRING(108 16,108.01 16.01)',4326), 100)
            RETURNING segment_id AS "Value"
            """).ToListAsync());

        async Task<string> NewOrder(string kind) => Assert.Single(await db.Database.SqlQuery<string>($"""
            INSERT INTO work_order (commune_id, title, created_by, task_kind, wo_status, segment_id, assigned_to,
                assigned_at, started_at, completed_at, closed_at, report_note)
            VALUES ({commune}, 'Legacy work order', {user.UserId}, {kind}, 'verified', {segment}, {user.UserId},
                {observedAt.AddHours(-2)}, {observedAt.AddHours(-1)}, {observedAt}, {publishedAt}, 'Done')
            RETURNING work_order_id AS "Value"
            """).ToListAsync());

        async Task<string> NewStatus(DateTime updatedAt, string state = "normal")
        {
            var pole = Assert.Single(await db.Database.SqlQuery<string>($"""
                INSERT INTO pole (commune_id, segment_id, data_source, geom)
                VALUES ({commune}, {segment}, 'simulated', ST_SetSRID(ST_MakePoint(108.002,16.002),4326))
                RETURNING pole_id AS "Value"
                """).ToListAsync());
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO pole_current_status (pole_id, commune_id, fixture_status, last_seen_at, last_evaluated_at, updated_at)
                VALUES ({pole}, {commune}, {state}, {observedAt}, {observedAt}, {updatedAt})
                """);
            return pole;
        }

        Task<int> Audit(string id, string[] applied, string skipped) => db.Database.ExecuteSqlAsync($"""
            INSERT INTO audit_event (occurred_at, actor_kind, actor_user_id, actor_role, commune_id,
                entity_type, entity_id, action, after_state, correlation_id)
            SELECT {publishedAt}, 'user', {user.UserId}, 'manager', {commune}, 'work_order', {id}, 'verified',
                jsonb_build_object('pole_status', jsonb_agg(jsonb_build_object('pole_id', pole_id,
                    'applied', pole_id <> {skipped}, 'reason', CASE WHEN pole_id = {skipped} THEN 'other_open_fault' ELSE 'applied' END))),
                'legacy-status'
            FROM unnest({applied.Append(skipped).ToArray()}) AS pole_id
            """);

        var repair = await NewOrder("repair");
        var repaired = await NewStatus(publishedAt);
        var skipped = await NewStatus(publishedAt);
        var newer = await NewStatus(publishedAt.AddSeconds(1));
        var imported = await NewStatus(observedAt);
        await Audit(repair, [repaired, newer], skipped);

        var gps = await NewOrder("pole_gps_update");
        var reported = await NewStatus(publishedAt, "out");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO work_order_pole_target (work_order_id, position, pole_id, commune_id, was_unlocated,
                reported_captured_at, reported_lamp_state)
            VALUES ({gps}, 0, {reported}, {commune}, false, {observedAt}, 'off')
            """);
        await Audit(gps, [reported], skipped);

        var humanPhoto = await NewStatus(publishedAt);
        var aiPhoto = await NewStatus(publishedAt);
        var preservedPhoto = await NewStatus(publishedAt);
        foreach (var (pole, label, reason) in new[] { (humanPhoto, "on", "applied"), (aiPhoto, "off", "applied"),
            (preservedPhoto, "on", "classification_preserved") })
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO work_order_pole_photo (work_order_id, pole_id, commune_id, data_source, uploaded_by,
                    uploaded_at, captured_at, lat, lng, client_op_id, request_hash, object_key, thumbnail_key,
                    byte_count, thumbnail_bytes, width, height, cv_state, confidence, model_version,
                    artifact_version, analyzed_at, final_cv_state, review_note, reviewed_by, reviewed_at,
                    decision, decided_by, decided_at, status_applied, status_reason)
                VALUES ({repair}, {pole}, {commune}, 'simulated', {user.UserId}, {observedAt}, {observedAt}, 16, 108,
                    gen_random_uuid(), repeat('a', 64), 'old/original.jpg', 'old/thumb.jpg', 1000, 100, 100, 100,
                    'off', .9, 'legacy-model', 'legacy-artifact', {observedAt}, {label}, 'Confirmed in field',
                    {user.UserId}, {observedAt}, 'confirm', {user.UserId}, {publishedAt}, true, {reason})
                """);
        }

        async Task AssertOrigins()
        {
            var rows = await db.Set<PoleCurrentStatus>().IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(s => s.PoleId);
            Assert.Equal(PoleStatusSourceChannel.Repair, rows[repaired].StatusSourceChannel);
            Assert.Equal(repair, rows[repaired].StatusWorkOrderId);
            Assert.Equal(PoleStatusSourceChannel.FieldReport, rows[reported].StatusSourceChannel);
            Assert.Equal(PoleStatusSourceChannel.FieldReport, rows[humanPhoto].StatusSourceChannel);
            Assert.Equal(PoleStatusSourceChannel.Cv, rows[aiPhoto].StatusSourceChannel);
            foreach (var pole in new[] { repaired, reported, humanPhoto, aiPhoto })
                Assert.Equal(rows[pole].UpdatedAt, rows[pole].StatusSourceRecordedAt);
            foreach (var pole in new[] { skipped, newer, imported, preservedPhoto })
            {
                Assert.Null(rows[pole].StatusSourceChannel);
                Assert.Null(rows[pole].StatusWorkOrderId);
                Assert.Null(rows[pole].StatusSourceRecordedAt);
            }
        }

        await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        await AssertOrigins();
        var inconsistent = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
            UPDATE pole_current_status SET status_source_channel = 'repair' WHERE pole_id = {imported}
            """));
        Assert.Equal("ck_pole_current_status_repair_source", inconsistent.ConstraintName);
        await migrator.MigrateAsync(previous);
        await migrator.MigrateAsync();
        await AssertOrigins();
    }
}
