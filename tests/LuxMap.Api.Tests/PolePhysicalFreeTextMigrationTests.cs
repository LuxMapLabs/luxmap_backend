using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class PolePhysicalFreeTextMigrationTests(AssetImportFixture fixture)
{
    [Fact]
    public async Task Upgrade_preserves_old_descriptions_and_rollback_roundtrips_new_free_text()
    {
        await using var container = new PostgreSqlBuilder(TestDatabase.Image)
            .WithDatabase("pole_free_text_migration").WithUsername("migration_test")
            .WithPassword(System.Security.Cryptography.RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, fixture.Services.GetRequiredService<ModuleAssemblyCatalog>(),
            fixture.Services.GetRequiredService<ICommuneScopeAccessor>());
        var migrator = db.GetService<IMigrator>();
        const string previous = "20261217063700_AddPoleOtherDescriptions";
        await migrator.MigrateAsync(previous);
        // Raw SQL: the current EF entity no longer contains the old-schema columns.
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO administrative_unit (commune_id, name) VALUES ('COM-FREE-TEXT', 'pole free text migration');
            INSERT INTO pole (commune_id, external_ref, data_source, material, material_other, cross_section_shape, cross_section_shape_other, note)
            VALUES ('COM-FREE-TEXT', 'CUSTOM', 'simulated', 'other', 'Composite', 'other', 'Lục giác', 'Vị trí cũ'),
                   ('COM-FREE-TEXT', 'STANDARD', 'simulated', 'reinforced_concrete', NULL, 'round', NULL, NULL),
                   ('COM-FREE-TEXT', 'EMPTY-OTHER', 'simulated', 'other', NULL, 'other', NULL, NULL),
                   ('COM-FREE-TEXT', 'NULLS', 'simulated', NULL, NULL, NULL, NULL, NULL);
            """);
        await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        var poles = await db.Set<Pole>().IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(x => x.ExternalRef!);
        Assert.Equal("Composite", poles["CUSTOM"].Material); Assert.Equal("Lục giác", poles["CUSTOM"].CrossSectionShape);
        Assert.Equal("Vị trí cũ", poles["CUSTOM"].Note);
        Assert.Equal("Bê tông cốt thép", poles["STANDARD"].Material); Assert.Equal("Tròn", poles["STANDARD"].CrossSectionShape);
        Assert.Equal("Khác", poles["EMPTY-OTHER"].Material); Assert.Null(poles["NULLS"].Material); Assert.Null(poles["NULLS"].CrossSectionShape);
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.columns WHERE table_name='pole' AND column_name IN ('material_other','cross_section_shape_other')").SingleAsync());
        await db.Database.ExecuteSqlRawAsync("UPDATE pole SET material = repeat('A',128), cross_section_shape = 'Tiết diện mới bất kỳ' WHERE external_ref = 'CUSTOM'");
        await migrator.MigrateAsync(previous);
        Assert.Equal(new string('A', 128), await db.Database.SqlQuery<string>($"SELECT material_other AS \"Value\" FROM pole WHERE external_ref = 'CUSTOM'").SingleAsync());
        Assert.Equal("other", await db.Database.SqlQuery<string>($"SELECT material AS \"Value\" FROM pole WHERE external_ref = 'CUSTOM'").SingleAsync());
        await migrator.MigrateAsync();
        poles = await db.Set<Pole>().IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(x => x.ExternalRef!);
        Assert.Equal(new string('A',128), poles["CUSTOM"].Material); Assert.Equal("Tiết diện mới bất kỳ", poles["CUSTOM"].CrossSectionShape);
        Assert.Null(poles["NULLS"].CrossSectionSizeMm);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
