using System.Net;
using LuxMap.Shared.Http;
using System.Net.Http.Json;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Errors;
using LuxMap.Shared.Contracts.Warranty;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

/// <summary>DEVICE-WARRANTY: isolated accounts and communes, a frozen calendar, inventory writes and the combined report.</summary>
[Collection(nameof(AssetDatabaseCollection))]
public sealed class DeviceWarrantyTests(AssetImportFixture factory) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    // Now, frozen: the JWTs this host issues must still validate. The zone/calendar edges themselves are pinned to fixed
    // instants in WarrantyCalendarTests, which needs no host.
    private readonly FakeTimeProvider clock = new(DateTimeOffset.UtcNow);
    private readonly Dictionary<string, AppUser> users = [];
    private readonly Dictionary<string, HttpClient> clients = [];
    private WebApplicationFactory<Program> host = null!;
    private string home = null!;
    private string foreign = null!;
    private string road = null!;
    private string foreignRoad = null!;

    /// <summary>Today in the communes' zone, by the host's own clock.</summary>
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Zone).DateTime);

    private Task<T> Db<T>(Func<LuxMapDbContext, Task<T>> work) => factory.QueryAsync(work);

    public async Task InitializeAsync()
    {
        host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        }));

        await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            // The asset POSTs refuse a commune with no outline (COMMUNE-BOUNDARY-GUARD).
            var communes = new[] { "home", "foreign" }.Select(name => new AdministrativeUnit
            {
                Name = $"Device warranty {name} {Guid.NewGuid()}",
                Boundary = AssetImportFixture.Rectangles((107.0, 11.0, 108.0, 12.0)),
            }).ToArray();
            db.AddRange(communes);
            await db.SaveChangesAsync();
            home = communes[0].CommuneId; foreign = communes[1].CommuneId;
            foreach (var (key, role) in new[] { ("manager", UserRole.Manager), ("engineer", UserRole.FieldEngineer), ("superior", UserRole.Superior), ("foreign_superior", UserRole.Superior), ("admin", UserRole.SystemAdmin) })
            {
                var user = new AppUser
                {
                    Username = "dw" + Guid.NewGuid().ToString("N"), Email = Guid.NewGuid() + "@example.invalid", FullName = key,
                    PasswordHash = "", PasswordAlgorithm = "pbkdf2-aspnetcore-v3", PasswordSetAt = DateTime.UtcNow, Role = role, HasSystemWideScope = role == UserRole.SystemAdmin,
                };
                user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, factory.AccountPassword);
                users[key] = user; db.Add(user);
            }
            await db.SaveChangesAsync();
            foreach (var (key, user) in users.Where(x => x.Key != "admin")) // ACCT-1: the admin holds every commune.
                db.Add(new AppUserCommune { UserId = user.UserId, CommuneId = key == "foreign_superior" ? foreign : home });
            var roads = new[] { home, foreign }.Select(c => new RoadSegment
            {
                CommuneId = c, SegmentName = "Warranty road", RoadClass = RoadClass.InterVillage, DataSource = DataSource.Simulated,
                Geom = new LineString([new Coordinate(107.31, 11.27), new Coordinate(107.32, 11.28)]) { SRID = 4326 }, LengthM = 100,
            }).ToArray();
            db.AddRange(roads);
            await db.SaveChangesAsync();
            road = roads[0].SegmentId; foreignRoad = roads[1].SegmentId;
            return 0;
        });
        foreach (var (key, user) in users)
        {
            var client = host.CreateClient();
            var token = await (await client.PostLoginAsync(user.Username, factory.AccountPassword)).ReadTokensAsync();
            client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
            clients[key] = client;
        }
    }

    public async Task DisposeAsync()
    {
        foreach (var client in clients.Values) client.Dispose();
        await host.DisposeAsync();
        await Db(async db =>
        {
            foreach (var table in new[] { "fixture", "pole", "iot_node", "electrical_cabinet", "road_segment" })
            {
                var sql = $"DELETE FROM {table} WHERE commune_id = {{0}} OR commune_id = {{1}}";
                await db.Database.ExecuteSqlRawAsync(sql, home, foreign);
            }
            var ids = users.Values.Select(x => x.UserId).ToArray();
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM app_user WHERE user_id = ANY({ids})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM administrative_unit WHERE commune_id = {home} OR commune_id = {foreign}");
            return 0;
        });
    }

    private async Task<(string Id, string Kind)> Plant(string commune, string kind, int? days, bool removed = false,
        DataSource source = DataSource.Simulated, int? installedDays = null)
        => await Db(async db =>
        {
            using var system = db.EnterUnscopedSystemWriteBackdoor();
            DateOnly? expiry = days is { } value ? Today.AddDays(value) : null;
            if (kind == "cabinet")
            {
                var cabinet = new ElectricalCabinet { CommuneId = commune, CabinetName = "Warranty cabinet", ExternalRef = "dw-" + Guid.NewGuid(),
                    Geom = new Point(107.315, 11.275) { SRID = 4326 }, DataSource = source, WarrantyExpiry = expiry };
                db.Add(cabinet); await db.SaveChangesAsync(); return (cabinet.CabinetId, kind);
            }
            if (kind == "iot_node")
            {
                var node = new IotNode { CommuneId = commune, CabinetId = null, DataSource = source, WarrantyExpiry = expiry };
                db.Add(node); await db.SaveChangesAsync(); return (node.NodeId, kind);
            }
            var pole = new Pole { CommuneId = commune, SegmentId = commune == home ? road : foreignRoad,
                ExternalRef = "dw-" + Guid.NewGuid(), DataSource = source, Geom = null };
            db.Add(pole); await db.SaveChangesAsync();
            var lamp = new Fixture { PoleId = pole.PoleId, CommuneId = commune, FixtureType = FixtureType.LedRoadLamp,
                PowerSource = PowerSource.Grid, LampWatt = 60, InstallDate = installedDays is { } installed ? Today.AddDays(installed) : Today.AddYears(-3),
                RemovedDate = removed ? Today : null, WarrantyExpiry = expiry, DataSource = source };
            db.Add(lamp); await db.SaveChangesAsync(); return (lamp.FixtureId, kind);
        });

    private async Task<JsonElement> Get(string query = "", string who = "manager")
    {
        using var response = await clients[who].GetAsync("/api/v1/statistics/asset-warranty?" + query);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }
    private static JsonElement[] Items(JsonElement body) => body.GetProperty("items").EnumerateArray().ToArray();
    private static string Wire(WarrantyStatus status) => WireEnum.Name(status);

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public async Task Five_edges_match_Classify_for_all_three_kinds_and_counts_ignore_item_filters(int days)
    {
        int?[] offsets = [-1, 0, days, days + 1, null];
        foreach (var kind in new[] { "fixture", "cabinet", "iot_node" })
            foreach (var offset in offsets) await Plant(home, kind, offset);
        var window = new WarrantyWindow(Today, days);
        var all = await Get($"commune_id={home}&within_days={days}");
        Assert.Equal(15, all.GetProperty("total").GetInt32());
        Assert.Equal(days, all.GetProperty("expiring_within_days").GetInt32());
        foreach (var kind in new[] { "fixture", "cabinet", "iot_node" })
        {
            var count = all.GetProperty("counts").EnumerateArray().Single(c => c.GetProperty("asset_kind").GetString() == kind);
            Assert.Equal(5, count.GetProperty("total").GetInt32());
            foreach (var status in Enum.GetValues<WarrantyStatus>())
            {
                var filtered = await Get($"commune_id={home}&within_days={days}&status={Wire(status)}&asset_kind={kind}");
                Assert.Equal(all.GetProperty("counts").GetRawText(), filtered.GetProperty("counts").GetRawText());
                Assert.Equal(offsets.Count(o => window.Classify(o is { } d ? Today.AddDays(d) : null) == status),
                    filtered.GetProperty("total").GetInt32());
                Assert.All(Items(filtered), item =>
                {
                    var expiry = item.GetProperty("warranty_expiry").ValueKind == JsonValueKind.Null ? (DateOnly?)null
                        : DateOnly.ParseExact(item.GetProperty("warranty_expiry").GetString()!, "yyyy-MM-dd");
                    Assert.Equal(Wire(window.Classify(expiry)), item.GetProperty("warranty_status").GetString());
                    Assert.Equal(Wire(status), item.GetProperty("warranty_status").GetString());
                });
                Assert.Equal(offsets.Count(o => window.Classify(o is { } d ? Today.AddDays(d) : null) == status), count.GetProperty(Wire(status)).GetInt32());
            }
        }
    }

    [Fact]
    public async Task Post_stores_the_date_and_the_inventory_lists_report_it()
    {
        var expiry = Today.AddDays(20).ToString("yyyy-MM-dd");
        async Task<JsonElement> Create(string path, object body)
        {
            using var response = await clients["manager"].PostAsJsonAsync(path, body);
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
            using var listed = await clients["manager"].GetAsync(path + "?commune_id=" + home);
            listed.EnsureSuccessStatusCode();
            return Assert.Single(Items(JsonDocument.Parse(await listed.Content.ReadAsStringAsync()).RootElement.Clone()));
        }
        var cabinet = await Create("/api/v1/assets/cabinets", new { cabinet_name = "Posted", commune_id = home,
            geom_wkt = "POINT(107.315 11.275)", data_source = "simulated", warranty_expiry = expiry });
        var node = await Create("/api/v1/assets/iot-nodes", new { cabinet_id = cabinet.GetProperty("cabinet_id").GetString(),
            data_source = "simulated", warranty_expiry = expiry });
        foreach (var item in new[] { cabinet, node })
        {
            Assert.Equal(expiry, item.GetProperty("warranty_expiry").GetString());
            Assert.Equal("expiring", item.GetProperty("warranty_status").GetString());
        }
    }

    [Fact]
    public async Task Removed_fixture_is_absent_detached_node_remains_and_equal_dates_page_in_kind_order()
    {
        var retired = await Plant(home, "fixture", 5, removed: true);
        var node = await Plant(home, "iot_node", 5);
        var cabinet = await Plant(home, "cabinet", 5);
        var fixture = await Plant(home, "fixture", 5);
        var unknown = await Plant(home, "cabinet", null);
        var all = await Get($"commune_id={home}");
        Assert.Equal(new[] { fixture.Id, cabinet.Id, node.Id, unknown.Id }, Items(all).Select(i => i.GetProperty("asset_id").GetString()));
        Assert.DoesNotContain(Items(all), i => i.GetProperty("asset_id").GetString() == retired.Id);
        var detached = Items(all).Single(i => i.GetProperty("asset_id").GetString() == node.Id);
        Assert.Equal(JsonValueKind.Null, detached.GetProperty("cabinet_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, detached.GetProperty("cabinet_name").ValueKind);
        var paged = new List<string?>();
        for (var page = 1; page <= 4; page++)
        {
            var body = await Get($"commune_id={home}&page_size=1&page={page}");
            Assert.Equal(4, body.GetProperty("total").GetInt32());
            paged.Add(Assert.Single(Items(body)).GetProperty("asset_id").GetString());
        }
        Assert.Equal(Items(all).Select(i => i.GetProperty("asset_id").GetString()), paged);
    }

    [Fact]
    public async Task Every_union_source_respects_scope_and_calibration_rig_is_included_and_filterable()
    {
        foreach (var kind in new[] { "fixture", "cabinet", "iot_node" })
        {
            await Plant(home, kind, 1, source: DataSource.CalibrationRig);
            await Plant(foreign, kind, 1);
        }
        var body = await Get();
        Assert.Equal(3, body.GetProperty("total").GetInt32());
        Assert.All(Items(body), i => Assert.Equal(home, i.GetProperty("commune_id").GetString()));
        Assert.Equal(3, (await Get("data_source=calibration_rig")).GetProperty("total").GetInt32());
        Assert.Empty(Items(await Get("data_source=simulated")));
        Assert.Equal(3, (await Get(who: "foreign_superior")).GetProperty("total").GetInt32());
        // Only an all-commune account can show that commune_id itself narrows: for the others the query filter already does.
        var narrowed = await Get($"commune_id={foreign}", "admin");
        Assert.Equal(3, narrowed.GetProperty("total").GetInt32());
        Assert.All(Items(narrowed), i => Assert.Equal(foreign, i.GetProperty("commune_id").GetString()));
        using var forbidden = await clients["manager"].GetAsync($"/api/v1/statistics/asset-warranty?commune_id={foreign}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Contains("COMMUNE_FORBIDDEN", await forbidden.Content.ReadAsStringAsync());
        using var denied = await clients["engineer"].GetAsync("/api/v1/statistics/asset-warranty");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Contains("ROLE_FORBIDDEN", await denied.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("cabinet")]
    [InlineData("iot_node")]
    public async Task Put_absent_keeps_null_clears_and_invalid_dates_are_field_errors(string kind)
    {
        var asset = await Plant(home, kind, 20);
        var path = "/api/v1/assets/" + (kind == "cabinet" ? "cabinets/" : "iot-nodes/") + asset.Id;
        Dictionary<string, object?> Body() => kind == "cabinet"
            ? new() { ["cabinet_name"] = "Warranty cabinet", ["geom_wkt"] = "POINT(107.315 11.275)", ["data_source"] = "simulated" }
            : new() { ["data_source"] = "simulated", ["supports_remote_control"] = false };
        async Task AssertExpiry(string? expected)
        {
            var response = await clients["manager"].GetAsync(path);
            response.EnsureSuccessStatusCode();
            var item = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            if (kind == "cabinet") item = item.GetProperty("cabinet");
            Assert.Equal(expected, item.GetProperty("warranty_expiry").GetString());
            Assert.Equal(expected is null ? "unknown" : "expiring", item.GetProperty("warranty_status").GetString());
        }
        using var kept = await clients["manager"].PutAsJsonAsync(path, Body());
        Assert.Equal(HttpStatusCode.NoContent, kept.StatusCode);
        await AssertExpiry(Today.AddDays(20).ToString("yyyy-MM-dd"));
        foreach (var bad in new object[] { "2026-02-30", "10/12/2026", "", 42, new { year = 2026 } })
        {
            var body = Body(); body["warranty_expiry"] = bad;
            using var response = await clients["manager"].PutAsJsonAsync(path, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
            Assert.Equal("VALIDATION_FAILED", error.GetProperty("code").GetString());
            Assert.Equal("warranty_expiry", error.GetProperty("details").GetProperty("field").GetString());
        }
        await AssertExpiry(Today.AddDays(20).ToString("yyyy-MM-dd"));
        var clear = Body(); clear["warranty_expiry"] = null;
        using var cleared = await clients["manager"].PutAsJsonAsync(path, clear);
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        await AssertExpiry(null);
    }

    [Fact]
    public async Task Zero_month_fixtures_have_their_own_status_in_counts_filters_and_csv()
    {
        var installedEarlier = await Plant(home, "fixture", -1, installedDays: -1);
        var installedToday = await Plant(home, "fixture", 0, installedDays: 0);
        var expired = await Plant(home, "fixture", -1);
        var expiring = await Plant(home, "fixture", 0);
        var unknown = await Plant(home, "fixture", null);
        await Plant(home, "fixture", -2, removed: true, installedDays: -2);
        await Plant(home, "cabinet", -1);
        await Plant(home, "iot_node", 0);

        var body = await Get("status=no_warranty");
        var counts = body.GetProperty("counts").EnumerateArray().ToArray();
        var fixtures = Assert.Single(counts, c => c.GetProperty("asset_kind").GetString() == "fixture");
        Assert.Equal(2, fixtures.GetProperty("no_warranty").GetInt32());
        Assert.Equal(1, fixtures.GetProperty("expired").GetInt32());
        Assert.Equal(1, fixtures.GetProperty("expiring").GetInt32());
        Assert.Equal(1, fixtures.GetProperty("unknown").GetInt32());
        Assert.Equal(5, fixtures.GetProperty("total").GetInt32());
        Assert.All(counts.Where(c => c.GetProperty("asset_kind").GetString() != "fixture"),
            c => Assert.Equal(0, c.GetProperty("no_warranty").GetInt32()));
        var uncovered = Items(body);
        Assert.Equal(new[] { installedEarlier.Id, installedToday.Id }, uncovered.Select(i => i.GetProperty("asset_id").GetString()));
        Assert.All(uncovered, item =>
        {
            Assert.Equal("no_warranty", item.GetProperty("warranty_status").GetString());
            Assert.Equal(JsonValueKind.Null, item.GetProperty("days_remaining").ValueKind);
        });
        var mixed = Items(await Get("asset_kind=fixture&status=expired,no_warranty"));
        Assert.Equal(new[] { installedEarlier.Id, expired.Id, installedToday.Id }, mixed.Select(i => i.GetProperty("asset_id").GetString()));
        Assert.Equal(expired.Id, Assert.Single(Items(await Get("asset_kind=fixture&status=expired"))).GetProperty("asset_id").GetString());
        Assert.Equal(expiring.Id, Assert.Single(Items(await Get("asset_kind=fixture&status=expiring"))).GetProperty("asset_id").GetString());
        Assert.Equal(unknown.Id, Assert.Single(Items(await Get("asset_kind=fixture&status=unknown"))).GetProperty("asset_id").GetString());

        var csv = await clients["manager"].GetStringAsync("/api/v1/statistics/asset-warranty?status=no_warranty&format=csv");
        Assert.Contains(installedEarlier.Id, csv);
        Assert.Contains(installedToday.Id, csv);
        Assert.Contains("no_warranty", csv);
        Assert.DoesNotContain(expired.Id, csv);
    }

    [Fact]
    public async Task Csv_contains_only_items_in_order_ignores_paging_and_uses_shared_wire_format()
    {
        foreach (var kind in new[] { "fixture", "cabinet", "iot_node" }) await Plant(home, kind, 0);
        var json = await Get($"commune_id={home}");
        using var response = await clients["manager"].GetAsync($"/api/v1/statistics/asset-warranty?commune_id={home}&format=csv&page_size=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal($"asset-warranty-{Today:yyyy-MM-dd}.csv", response.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal(LuxMap.Shared.Csv.CsvExport.Write(Items(json).Select(i => i.Deserialize<LuxMap.Modules.Statistics.AssetWarrantyItem>(LuxMapJsonOptions.Default)!).ToArray(), LuxMapJsonOptions.Default),
            await response.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("within_days=-1")]
    [InlineData("within_days=3651")]
    [InlineData("asset_kind=pole")]
    [InlineData("status=covered")]
    [InlineData("format=xlsx")]
    public async Task Invalid_filters_are_rejected(string query)
    {
        using var response = await clients["manager"].GetAsync("/api/v1/statistics/asset-warranty?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("VALIDATION_FAILED", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("cabinet")]
    [InlineData("iot_node")]
    public async Task Migration_down_refuses_each_nonempty_warranty_column(string kind)
    {
        await using var container = new PostgreSqlBuilder(TestDatabase.Image).WithDatabase("device_warranty_rollback")
            .WithUsername("migration_test").WithPassword(System.Security.Cryptography.RandomNumberGenerator.GetHexString(32)).Build();
        await container.StartAsync();
        await using var source = PersistenceServiceCollectionExtensions.BuildDataSource(container.GetConnectionString());
        var options = new DbContextOptionsBuilder<LuxMapDbContext>();
        PersistenceServiceCollectionExtensions.Configure(options, source);
        await using var db = new LuxMapDbContext(options.Options, factory.Services.GetRequiredService<ModuleAssemblyCatalog>(),
            factory.Services.GetRequiredService<LuxMap.Shared.Authorization.ICommuneScopeAccessor>());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var index = Array.FindIndex(migrations, m => m.EndsWith("_AddDeviceWarrantyExpiry", StringComparison.Ordinal));
        Assert.True(index > 0);
        using var system = db.EnterUnscopedSystemWriteBackdoor();
        var commune = new AdministrativeUnit { Name = "dw-rollback" }; db.Add(commune); await db.SaveChangesAsync();
        if (kind == "cabinet") db.Add(new ElectricalCabinet { CommuneId = commune.CommuneId, CabinetName = "Rollback", DataSource = DataSource.Simulated,
            Geom = new Point(107.315, 11.275) { SRID = 4326 }, WarrantyExpiry = Today });
        else db.Add(new IotNode { CommuneId = commune.CommuneId, CabinetId = null, DataSource = DataSource.Simulated, WarrantyExpiry = Today });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var error = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(migrations[index - 1]));
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        Assert.Contains("Cannot roll back AddDeviceWarrantyExpiry", error.MessageText);
        Assert.Contains(migrations[index], await db.Database.GetAppliedMigrationsAsync());
        var table = kind == "cabinet" ? "electrical_cabinet" : "iot_node";
        var sql = $"UPDATE {table} SET warranty_expiry = NULL WHERE commune_id = {{0}}";
        await db.Database.ExecuteSqlRawAsync(sql, commune.CommuneId);
        await migrator.MigrateAsync(migrations[index - 1]);
        await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
