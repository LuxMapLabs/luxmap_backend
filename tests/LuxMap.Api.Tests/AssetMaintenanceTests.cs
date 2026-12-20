using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Maintenance;
using LuxMap.Modules.Assets.Warranty;
using LuxMap.Modules.IOT;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Persistence.Audit;
using LuxMap.Shared.Contracts.Enums;
using LuxMap.Shared.Contracts.Paging;
using LuxMap.Shared.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NetTopologySuite.Geometries;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class AssetMaintenanceTests(AssetImportFixture factory) : IAsyncLifetime
{
    private const string History = "/api/v1/assets/maintenance";
    private const string Due = "/api/v1/assets/maintenance-due";
    private readonly string marker = "maintenance-" + Guid.NewGuid().ToString("N");
    private WebApplicationFactory<Program> host = null!;
    private HttpClient manager = null!;
    private HttpClient field = null!;
    private string cabinet = null!;
    private string node = null!;
    private string pole = null!;
    private string foreignCabinet = null!;
    private string foreignPole = null!;
    private string performer = null!;
    private readonly DateTime now = new(2026, 3, 1, 17, 0, 0, DateTimeKind.Utc); // March 2 in Vietnam.

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }
    private sealed class EngineerActor(string user) : ICurrentActorAccessor
    {
        public string? UserId => user;
        public UserRole? Role => UserRole.FieldEngineer;
    }
    private sealed class RefuseAudit : IAuditTrail { public void Record(AuditChange change) => throw new InvalidOperationException("Must refuse before staging"); }

    public async Task InitializeAsync()
    {
        host = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedClock(now)))));
        manager = host.CreateClient(); field = host.CreateClient();
        using var m = await factory.ManagerClientAsync(); manager.DefaultRequestHeaders.Authorization = m.DefaultRequestHeaders.Authorization;
        using var f = await factory.FieldEngineerClientAsync(); field.DefaultRequestHeaders.Authorization = f.DefaultRequestHeaders.Authorization;
        await factory.QueryAsync(async db =>
        {
            using var write = db.EnterUnscopedSystemWriteBackdoor();
            var c = NewCabinet(factory.CommuneId);
            var other = NewCabinet(factory.ForeignCommuneId);
            var p = new Pole { CommuneId = factory.CommuneId, ExternalRef = marker, DataSource = DataSource.Field };
            var otherPole = new Pole { CommuneId = factory.ForeignCommuneId, ExternalRef = marker + "-foreign", DataSource = DataSource.Simulated };
            db.AddRange(c, other, p, otherPole); await db.SaveChangesAsync();
            var n = new IotNode { CabinetId = c.CabinetId, CommuneId = c.CommuneId, DataSource = DataSource.Simulated, MaintenanceIntervalMonths = 1 };
            db.Add(n); await db.SaveChangesAsync();
            foreignPole = otherPole.PoleId;
            cabinet = c.CabinetId; foreignCabinet = other.CabinetId; node = n.NodeId; pole = p.PoleId;
            performer = await db.Set<AppUser>().Where(u => u.Username == factory.FieldEngineerUsername).Select(u => u.UserId).SingleAsync();
            return 0;
        });
    }

    private ElectricalCabinet NewCabinet(string commune) => new()
    {
        CommuneId = commune, CabinetName = marker, Geom = new Point(106.5, 10.97) { SRID = 4326 },
        DataSource = DataSource.Field, MaintenanceIntervalMonths = 1,
    };

    public async Task DisposeAsync()
    {
        await factory.QueryAsync(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL luxmap.audit_purge = 'on'");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM audit_event WHERE entity_type = 'asset_maintenance' AND entity_id IN (SELECT maintenance_id FROM asset_maintenance WHERE note LIKE {marker + "%"})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM asset_maintenance WHERE note LIKE {marker + "%"}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM iot_node WHERE cabinet_id IN (SELECT cabinet_id FROM electrical_cabinet WHERE cabinet_name = {marker}) OR node_id = {node}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM iot_node_identity WHERE node_id = {node}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pole WHERE external_ref LIKE {marker + "%"}");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM electrical_cabinet WHERE cabinet_name = {marker}");
            await tx.CommitAsync(); return 0;
        });
        manager.Dispose(); field.Dispose(); await host.DisposeAsync();
    }

    [Fact]
    public async Task Maintenance_due_as_of_reads_only_the_visits_made_by_that_day()
    {
        Assert.Equal(HttpStatusCode.Created, (await Visit("cabinet", cabinet, new DateTime(2025, 12, 10, 3, 0, 0, DateTimeKind.Utc))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Visit("cabinet", cabinet)).StatusCode);
        await factory.QueryAsync(async db =>
        {
            using var write = db.EnterUnscopedSystemWriteBackdoor();
            return await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE electrical_cabinet SET created_at = {now.AddYears(-1)} WHERE cabinet_id = {cabinet}");
        });

        var past = await Body(await manager.GetAsync($"{Due}?asset_kind=cabinet&asset_id={cabinet}&as_of=2026-02-01"));

        var item = Assert.Single(past.GetProperty("items").EnumerateArray());
        Assert.Equal("overdue", item.GetProperty("maintenance_status").GetString());
        Assert.Equal("2026-01-10", item.GetProperty("next_maintenance_due").GetString());
    }

    private Task<HttpResponseMessage> Visit(string kind, string id, DateTime? time = null, Guid? op = null, string? note = null, HttpClient? client = null)
        => (client ?? manager).PostAsJsonAsync(History, new
        {
            asset_kind = kind, asset_id = id, performed_at = time ?? now.AddDays(-1), performed_by = performer,
            note = note ?? marker, client_op_id = op ?? Guid.NewGuid(),
        });

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Manual_history_is_normalized_replayable_attributed_and_source_is_a_snapshot()
    {
        var op = Guid.NewGuid();
        var created = await Body(await Visit("cabinet", cabinet, op: op, note: "  " + marker + "  "), HttpStatusCode.Created);
        var id = created.GetProperty("maintenance_id").GetString()!;
        Assert.Matches("^AMT-[0-9]{6,}$", id);
        Assert.Equal(performer, created.GetProperty("performed_by").GetString());
        Assert.Equal("field", created.GetProperty("data_source").GetString());
        Assert.Equal(marker, created.GetProperty("note").GetString());
        Assert.Equal(id, (await Body(await Visit("cabinet", cabinet, op: op))).GetProperty("maintenance_id").GetString());
        await Body(await Visit("cabinet", cabinet, op: op, note: marker + " changed"), HttpStatusCode.Conflict);
        await factory.QueryAsync(async db =>
        {
            var audit = await db.Set<AuditEvent>().IgnoreQueryFilters().SingleAsync(a => a.EntityType == AuditEntityType.AssetMaintenance && a.EntityId == id);
            Assert.Equal(factory.ManagerUserId, audit.ActorUserId);
            Assert.Contains(performer, audit.AfterState!);
            using var write = db.EnterUnscopedSystemWriteBackdoor();
            var c = await db.Set<ElectricalCabinet>().IgnoreQueryFilters().SingleAsync(c => c.CabinetId == cabinet);
            c.DataSource = DataSource.CalibrationRig; await db.SaveChangesAsync(); return 0;
        });
        Assert.Equal("field", (await Body(await Visit("cabinet", cabinet, op: op))).GetProperty("data_source").GetString());
        Assert.Equal("calibration_rig", (await Body(await Visit("cabinet", cabinet), HttpStatusCode.Created)).GetProperty("data_source").GetString());
    }

    [Fact]
    public async Task Pole_history_snapshots_source_replays_and_stays_outside_the_due_calendar()
    {
        var op = Guid.NewGuid();
        var first = await Body(await Visit("pole", pole, op: op, note: "  " + marker + "  "), HttpStatusCode.Created);
        var id = first.GetProperty("maintenance_id").GetString()!;
        Assert.Equal("pole", first.GetProperty("asset_kind").GetString());
        Assert.Equal(pole, first.GetProperty("asset_id").GetString());
        Assert.Equal("field", first.GetProperty("data_source").GetString());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("work_order_id").ValueKind);
        await factory.QueryAsync(async db =>
        {
            using var write = db.EnterUnscopedSystemWriteBackdoor();
            var row = await db.Set<Pole>().IgnoreQueryFilters().SingleAsync(p => p.PoleId == pole);
            row.DataSource = DataSource.Simulated; await db.SaveChangesAsync();
            var audits = await db.Set<AuditEvent>().IgnoreQueryFilters()
                .Where(a => a.EntityType == AuditEntityType.AssetMaintenance && a.EntityId == id).ToListAsync();
            Assert.Equal(factory.ManagerUserId, Assert.Single(audits).ActorUserId);
            return 0;
        });
        var replay = await Body(await Visit("pole", pole, op: op));
        Assert.Equal(id, replay.GetProperty("maintenance_id").GetString());
        Assert.Equal("field", replay.GetProperty("data_source").GetString());
        await Body(await Visit("pole", pole, op: op, time: now.AddDays(-2)), HttpStatusCode.Conflict);
        await Body(await Visit("cabinet", cabinet, op: op), HttpStatusCode.Conflict);
        Assert.Equal("simulated", (await Body(await Visit("pole", pole), HttpStatusCode.Created)).GetProperty("data_source").GetString());
        var history = await Body(await manager.GetAsync(History + "?asset_kind=pole&asset_id=" + pole + "&data_source=field"));
        Assert.Equal(id, Assert.Single(history.GetProperty("items").EnumerateArray()).GetProperty("maintenance_id").GetString());
        await Body(await manager.GetAsync(History + "/" + id));
        await Body(await Visit("pole", pole, client: field), HttpStatusCode.Forbidden);
        await Body(await Visit("pole", foreignPole), HttpStatusCode.NotFound);
        var hidden = await Body(await manager.GetAsync(History + "?asset_kind=pole&asset_id=" + foreignPole));
        Assert.Equal(0, hidden.GetProperty("total").GetInt32());
        using var other = await factory.ForeignCommuneClientAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(History + "/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.DeleteAsync("/api/v1/assets/poles/" + pole)).StatusCode);
        await Body(await manager.GetAsync(Due + "?asset_kind=pole"), HttpStatusCode.BadRequest);
        var due = await Body(await manager.GetAsync(Due + "?status=unknown,upcoming,due,overdue&page_size=200"));
        Assert.DoesNotContain(due.GetProperty("items").EnumerateArray(), i => i.GetProperty("asset_kind").GetString() == "pole");
        var detail = await manager.GetFromJsonAsync<JsonElement>("/api/v1/assets/poles/" + pole);
        Assert.False(detail.GetProperty("pole").TryGetProperty("maintenance_interval_months", out _));
    }

    [Fact]
    public async Task Concurrent_pole_retries_have_one_history_row_and_audit()
    {
        var op = Guid.NewGuid();
        var responses = await Task.WhenAll(Visit("pole", pole, op: op), Visit("pole", pole, op: op));
        Assert.Equal(new[] { 200, 201 }, responses.Select(r => (int)r.StatusCode).Order().ToArray());
        await factory.QueryAsync(async db =>
        {
            var row = await db.Set<AssetMaintenance>().IgnoreQueryFilters().SingleAsync(m => m.ClientOpId == op);
            Assert.Equal(pole, row.PoleId);
            Assert.Null(row.CabinetId); Assert.Null(row.NodeId);
            Assert.Equal(1, await db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(a => a.EntityType == AuditEntityType.AssetMaintenance && a.EntityId == row.MaintenanceId));
            return 0;
        });
    }

    [Fact]
    public async Task Concurrent_identical_posts_record_exactly_one_visit_and_one_audit()
    {
        var op = Guid.NewGuid();
        var responses = await Task.WhenAll(Visit("iot_node", node, op: op), Visit("iot_node", node, op: op));
        Assert.Equal(new[] { 200, 201 }, responses.Select(r => (int)r.StatusCode).Order().ToArray());
        await factory.QueryAsync(async db =>
        {
            var row = await db.Set<AssetMaintenance>().IgnoreQueryFilters().SingleAsync(m => m.ClientOpId == op);
            Assert.Equal(DataSource.Simulated, row.DataSource);
            Assert.Equal(1, await db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(a => a.EntityType == AuditEntityType.AssetMaintenance && a.EntityId == row.MaintenanceId));
            return 0;
        });
    }

    [Fact]
    public async Task Concurrent_key_reuse_on_distinct_assets_rolls_back_the_losing_audit()
    {
        var op = Guid.NewGuid();
        var responses = await Task.WhenAll(Visit("cabinet", cabinet, op: op), Visit("iot_node", node, op: op));
        Assert.Equal(new[] { 201, 409 }, responses.Select(r => (int)r.StatusCode).Order().ToArray());
        await factory.QueryAsync(async db =>
        {
            Assert.Equal(1, await db.Set<AssetMaintenance>().IgnoreQueryFilters().CountAsync(m => m.ClientOpId == op));
            var states = await db.Set<AuditEvent>().IgnoreQueryFilters()
                .Where(a => a.EntityType == AuditEntityType.AssetMaintenance).Select(a => a.AfterState).ToListAsync();
            Assert.Equal(1, states.Count(s => s != null && s.Contains(op.ToString())));
            return 0;
        });
    }

    [Fact]
    public async Task Scope_checks_cover_filters_asset_ids_history_and_a_foreign_operation_key()
    {
        await Body(await manager.GetAsync(History + "?commune_id=" + factory.ForeignCommuneId), HttpStatusCode.Forbidden);
        await Body(await manager.GetAsync(Due + "?commune_id=" + factory.ForeignCommuneId), HttpStatusCode.Forbidden);
        await Body(await Visit("cabinet", foreignCabinet), HttpStatusCode.NotFound);
        using var foreign = await factory.ForeignCommuneClientAsync();
        var op = Guid.NewGuid();
        var response = await foreign.PostAsJsonAsync(History, new { asset_kind = "cabinet", asset_id = foreignCabinet,
            performed_at = now, performed_by = await factory.QueryAsync(db => db.Set<AppUser>().Where(u => u.Username == factory.ForeignCommuneUsername).Select(u => u.UserId).SingleAsync()),
            note = marker, client_op_id = op });
        var item = await Body(response, HttpStatusCode.Created);
        await Body(await manager.GetAsync(History + "/" + item.GetProperty("maintenance_id").GetString()), HttpStatusCode.NotFound);
        await Body(await Visit("cabinet", cabinet, op: op), HttpStatusCode.Conflict);
        Assert.Equal(0, (await Body(await manager.GetAsync(History + "?asset_kind=cabinet&asset_id=" + foreignCabinet))).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("manager", 400, 200)]
    [InlineData("field_engineer", 403, 403)]
    [InlineData("superior", 403, 403)]
    [InlineData("system_admin", 403, 403)]
    public async Task Literal_role_probes_admit_reads_but_only_managers_write_or_read_due(string role, int post, int due)
    {
        // Signed test tokens in the SAME commune: a successful empty read must not merely be an empty foreign scope.
        var user = new AppUser { UserId = factory.ManagerUserId, Username = marker, Email = marker + "@luxmap.local",
            FullName = marker, PasswordAlgorithm = "unused", Role = role switch
            { "manager" => UserRole.Manager, "field_engineer" => UserRole.FieldEngineer, "superior" => UserRole.Superior, _ => UserRole.SystemAdmin } };
        var token = factory.Services.GetRequiredService<LuxMap.Modules.Identity.Auth.AccessTokenIssuer>()
            .Issue(user, role == "system_admin" ? ["*"] : [factory.CommuneId]).Token;
        using var client = host.CreateClient(); client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(History)).StatusCode);
        Assert.Equal(post, (int)(await client.PostAsJsonAsync(History, new { })).StatusCode);
        Assert.Equal(role == "manager" ? HttpStatusCode.Created : HttpStatusCode.Forbidden, (await Visit("pole", pole, client: client)).StatusCode);
        Assert.Equal(due, (int)(await client.GetAsync(Due)).StatusCode);
    }

    [Theory]
    [InlineData("asset_kind=iot_node&asset_id=missing", 200)]
    [InlineData("asset_id=missing", 400)]
    [InlineData("asset_kind=2", 400)]
    [InlineData("data_source=field,invalid", 400)]
    [InlineData("from=2026-02-02&to=2026-01-01", 400)]
    [InlineData("sort=maintenance_id", 400)]
    [InlineData("from=06/10/2026", 400)]
    public async Task History_filters_use_wire_enums_ISO_dates_and_explicit_sorts(string query, int expected)
        => Assert.Equal(expected, (int)(await manager.GetAsync(History + "?" + query)).StatusCode);

    [Theory]
    [InlineData("commune_id", "forged")]
    [InlineData("data_source", "field")]
    [InlineData("work_order_id", "WO-0001")]
    [InlineData("created_at", "2026-01-01T00:00:00Z")]
    public async Task Manual_POST_refuses_server_owned_fields_even_when_they_are_null(string key, string value)
    {
        var body = new Dictionary<string, object?> { ["asset_kind"] = "cabinet", ["asset_id"] = cabinet,
            ["performed_at"] = now, ["performed_by"] = performer, ["note"] = marker, ["client_op_id"] = Guid.NewGuid(), [key] = value };
        await Body(await manager.PostAsJsonAsync(History, body), HttpStatusCode.BadRequest);
        body[key] = null;
        await Body(await manager.PostAsJsonAsync(History, body), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Manual_validation_refuses_empty_keys_future_time_unknown_performer_and_blank_notes()
    {
        await Body(await Visit("cabinet", cabinet, time: now.AddMinutes(6)), HttpStatusCode.BadRequest);
        await Body(await Visit("cabinet", cabinet, op: Guid.Empty), HttpStatusCode.BadRequest);
        await Body(await Visit("cabinet", cabinet, note: "  "), HttpStatusCode.BadRequest);
        await Body(await Visit("cabinet", cabinet, note: new string('a', 2001)), HttpStatusCode.BadRequest);
        await Body(await manager.PostAsJsonAsync(History, new { asset_kind = "cabinet", asset_id = cabinet,
            performed_at = now, performed_by = "USR-does-not-exist", note = marker, client_op_id = Guid.NewGuid() }), HttpStatusCode.BadRequest);
        await Body(await Visit("cabinet", cabinet, time: now.AddMinutes(5)), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Calendar_clamps_month_ends_uses_local_dates_and_backfills_do_not_move_last_backward()
    {
        await Body(await Visit("cabinet", cabinet, new DateTime(2024, 1, 31, 17, 30, 0, DateTimeKind.Utc)), HttpStatusCode.Created);
        var leap = await Body(await manager.GetAsync(Due + "?status=overdue&asset_kind=cabinet&asset_id=" + cabinet));
        Assert.Equal("2024-03-01", leap.GetProperty("items")[0].GetProperty("next_maintenance_due").GetString()); // Local Feb 1.
        await Body(await Visit("cabinet", cabinet, new DateTime(2024, 1, 31, 10, 0, 0, DateTimeKind.Utc)), HttpStatusCode.Created);
        var history = await Body(await manager.GetAsync(History + "?asset_kind=cabinet&asset_id=" + cabinet + "&sort=performed_at&page_size=1"));
        Assert.Equal(2, history.GetProperty("total").GetInt32());
        Assert.Contains("2024-01-31T10:00:00", history.GetProperty("items")[0].GetProperty("performed_at").GetString());
        await Body(await Visit("iot_node", node, new DateTime(2024, 1, 31, 10, 0, 0, DateTimeKind.Utc)), HttpStatusCode.Created);
        var nodeDue = await Body(await manager.GetAsync(Due + "?status=overdue&asset_kind=iot_node&asset_id=" + node));
        Assert.Equal("2024-02-29", nodeDue.GetProperty("items")[0].GetProperty("next_maintenance_due").GetString());
        await Body(await Visit("cabinet", cabinet, new DateTime(2026, 2, 1, 17, 0, 0, DateTimeKind.Utc)), HttpStatusCode.Created);
        var dueToday = await Body(await manager.GetAsync(Due + "?status=due&asset_kind=cabinet&asset_id=" + cabinet));
        Assert.Equal("2026-03-02", dueToday.GetProperty("items")[0].GetProperty("next_maintenance_due").GetString());
        Assert.Equal("due", dueToday.GetProperty("items")[0].GetProperty("maintenance_status").GetString());
        var inventory = (await Body(await manager.GetAsync("/api/v1/assets/cabinets/" + cabinet))).GetProperty("cabinet");
        Assert.Equal("due", inventory.GetProperty("maintenance_status").GetString());
        Assert.Equal(0, inventory.GetProperty("feeder_count").GetInt32());
    }

    [Fact]
    public async Task Register_PUT_omission_preserves_explicit_null_clears_and_unchanged_values_keep_stamps()
    {
        var path = "/api/v1/assets/cabinets/" + cabinet;
        var payload = new Dictionary<string, object?> { ["cabinet_name"] = marker, ["geom_wkt"] = "POINT(106.5 10.97)",
            ["data_source"] = "field", ["install_date"] = "2020-01-31", ["managing_unit"] = "  power unit  ",
            ["rated_capacity_kva"] = 0.00001, ["maintenance_interval_months"] = 120 };
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(path, payload)).StatusCode);
        var first = (await Body(await manager.GetAsync(path))).GetProperty("cabinet");
        Assert.Equal("power unit", first.GetProperty("managing_unit").GetString());
        foreach (var key in new[] { "install_date", "managing_unit", "rated_capacity_kva", "maintenance_interval_months" }) payload.Remove(key);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(path, payload)).StatusCode);
        var kept = (await Body(await manager.GetAsync(path))).GetProperty("cabinet");
        Assert.Equal(first.GetProperty("updated_at").GetString(), kept.GetProperty("updated_at").GetString());
        Assert.Equal("2020-01-31", kept.GetProperty("install_date").GetString());
        Assert.Equal(120, kept.GetProperty("maintenance_interval_months").GetInt32());
        foreach (var key in new[] { "install_date", "managing_unit", "rated_capacity_kva", "maintenance_interval_months" }) payload[key] = null;
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(path, payload)).StatusCode);
        var cleared = (await Body(await manager.GetAsync(path))).GetProperty("cabinet");
        foreach (var key in new[] { "install_date", "managing_unit", "rated_capacity_kva", "maintenance_interval_months" }) Assert.Equal(JsonValueKind.Null, cleared.GetProperty(key).ValueKind);

        var p = "/api/v1/assets/poles/" + pole;
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(p, new { segment_id = (string?)null, data_source = "field", install_date = "2019-01-01", managing_unit = "power" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(p, new { segment_id = (string?)null, data_source = "field" })).StatusCode);
        var poleItem = (await Body(await manager.GetAsync(p))).GetProperty("pole");
        Assert.Equal("2019-01-01", poleItem.GetProperty("install_date").GetString());
        Assert.Equal(JsonValueKind.Null, poleItem.GetProperty("active_fixture").ValueKind);
        var n = "/api/v1/assets/iot-nodes/" + node;
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(n, new { data_source = "simulated", install_date = "2021-01-01", maintenance_interval_months = 12 })).StatusCode);
        var nodeBefore = await Body(await manager.GetAsync(n));
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(n, new { data_source = "simulated" })).StatusCode);
        var nodeKept = await Body(await manager.GetAsync(n));
        Assert.Equal("2021-01-01", nodeKept.GetProperty("install_date").GetString());
        Assert.Equal(nodeBefore.GetProperty("updated_at").GetString(), nodeKept.GetProperty("updated_at").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(n, new { data_source = "simulated", install_date = (string?)null, maintenance_interval_months = (int?)null })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Body(await manager.GetAsync(n))).GetProperty("install_date").ValueKind);
    }

    [Fact]
    public async Task Inventory_POSTs_store_the_eight_nullable_register_fields_and_reads_return_them()
    {
        var cabinetResponse = await manager.PostAsJsonAsync("/api/v1/assets/cabinets", new
        {
            cabinet_name = marker, commune_id = factory.CommuneId, geom_wkt = "POINT(106.5 10.97)", data_source = "field",
            install_date = "2020-01-01", managing_unit = "  power unit  ", rated_capacity_kva = 10.5, maintenance_interval_months = 12,
        });
        Assert.Equal(HttpStatusCode.Created, cabinetResponse.StatusCode);
        var created = (await Body(await manager.GetAsync(cabinetResponse.Headers.Location))).GetProperty("cabinet");
        Assert.Equal("2020-01-01", created.GetProperty("install_date").GetString());
        Assert.Equal("power unit", created.GetProperty("managing_unit").GetString());
        Assert.Equal(10.5, created.GetProperty("rated_capacity_kva").GetDouble());
        Assert.Equal("2021-01-01", created.GetProperty("next_maintenance_due").GetString());
        Assert.Equal("overdue", created.GetProperty("maintenance_status").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("last_maintained_at").ValueKind);
        var nodeResponse = await manager.PostAsJsonAsync("/api/v1/assets/iot-nodes", new
        {
            cabinet_id = created.GetProperty("cabinet_id").GetString(), data_source = "calibration_rig", install_date = "2021-01-01", maintenance_interval_months = 6,
        });
        Assert.Equal(HttpStatusCode.Created, nodeResponse.StatusCode);
        var device = await Body(await manager.GetAsync(nodeResponse.Headers.Location));
        Assert.Equal("2021-01-01", device.GetProperty("install_date").GetString());
        Assert.Equal(6, device.GetProperty("maintenance_interval_months").GetInt32());
        Assert.Equal(JsonValueKind.Null, device.GetProperty("last_maintained_at").ValueKind);
        Assert.Equal("2021-07-01", device.GetProperty("next_maintenance_due").GetString());
        Assert.Equal("overdue", device.GetProperty("maintenance_status").GetString());
        var poleResponse = await manager.PostAsJsonAsync("/api/v1/assets/poles", new
        {
            commune_id = factory.CommuneId, external_ref = marker + "-post", data_source = "field", install_date = "2019-01-01", managing_unit = "pole unit",
        });
        Assert.Equal(HttpStatusCode.Created, poleResponse.StatusCode);
        var structure = (await Body(await manager.GetAsync(poleResponse.Headers.Location))).GetProperty("pole");
        Assert.Equal("2019-01-01", structure.GetProperty("install_date").GetString());
        Assert.Equal("pole unit", structure.GetProperty("managing_unit").GetString());
    }

    [Theory]
    [InlineData("install_date")]
    [InlineData("maintenance_interval_months")]
    public async Task Bridge_source_routes_explicitly_refuse_inventory_fields_instead_of_discarding_them(string fieldName)
    {
        using var admin = await factory.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        var body = new Dictionary<string, object?> { ["server_id"] = "maintenance-registry", ["device_id"] = "maintenance-device",
            ["feeder_id"] = "FDR-000", ["nominal_voltage"] = 220, ["nominal_current_ma"] = 100, ["nominal_power_mw"] = 22000,
            [fieldName] = null };
        var post = await Body(await admin.PostAsJsonAsync("/api/v1/iot/nodes", body), HttpStatusCode.BadRequest);
        Assert.Equal(fieldName, post.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
        var put = await Body(await admin.PutAsJsonAsync("/api/v1/iot/nodes/" + node, body), HttpStatusCode.BadRequest);
        Assert.Equal(fieldName, put.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
    }

    [Theory]
    [InlineData("rated_capacity_kva", "0")]
    [InlineData("rated_capacity_kva", "-1")]
    [InlineData("rated_capacity_kva", "\"NaN\"")]
    [InlineData("rated_capacity_kva", "1e999")]
    [InlineData("maintenance_interval_months", "0")]
    [InlineData("maintenance_interval_months", "121")]
    [InlineData("maintenance_interval_months", "1.5")]
    [InlineData("install_date", "\"01/02/2026\"")]
    public async Task Invalid_register_values_return_400_before_any_write(string key, string json)
    {
        var body = new Dictionary<string, object?> { ["cabinet_name"] = marker, ["geom_wkt"] = "POINT(106.5 10.97)", ["data_source"] = "field", [key] = JsonDocument.Parse(json).RootElement.Clone() };
        await Body(await manager.PutAsJsonAsync("/api/v1/assets/cabinets/" + cabinet, body), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deleted_node_history_and_replay_survive_but_new_visits_and_due_rows_require_active_nodes()
    {
        var op = Guid.NewGuid();
        var first = await Body(await Visit("iot_node", node, op: op), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteAsync("/api/v1/assets/iot-nodes/" + node)).StatusCode);
        await Body(await manager.GetAsync(History + "/" + first.GetProperty("maintenance_id").GetString()));
        await Body(await Visit("iot_node", node, op: op));
        await Body(await Visit("iot_node", node), HttpStatusCode.NotFound);
        Assert.Equal(0, (await Body(await manager.GetAsync(Due + "?asset_kind=iot_node&asset_id=" + node + "&status=unknown,upcoming,due,overdue"))).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData(false, "cabinet")] [InlineData(true, "cabinet")]
    [InlineData(false, "pole")] [InlineData(true, "pole")]
    public async Task EF_cannot_change_or_delete_recorded_history_even_through_the_backdoor(bool delete, string kind)
    {
        var first = await Body(await Visit(kind, kind == "pole" ? pole : cabinet), HttpStatusCode.Created);
        await factory.QueryAsync(async db =>
        {
            using var write = db.EnterUnscopedSystemWriteBackdoor();
            var row = await db.Set<AssetMaintenance>().IgnoreQueryFilters().SingleAsync(m => m.MaintenanceId == first.GetProperty("maintenance_id").GetString());
            if (delete) db.Remove(row); else row.Note = marker + " tampered";
            Assert.Contains("cannot be changed", Assert.Throws<InvalidOperationException>(() => db.SaveChanges()).Message);
            Assert.Contains("cannot be changed", (await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync())).Message);
            return 0;
        });
    }

    [Theory]
    [InlineData("cabinet")]
    [InlineData("iot_node")]
    public async Task First_due_uses_install_date_until_a_visit_and_requires_an_interval(string kind)
    {
        var isCabinet = kind == "cabinet";
        var id = isCabinet ? cabinet : node;
        var inventory = isCabinet ? "/api/v1/assets/cabinets" : "/api/v1/assets/iot-nodes";
        var itemKey = isCabinet ? "cabinet_id" : "node_id";
        var duePath = $"{Due}?asset_kind={kind}&asset_id={id}";

        async Task<JsonElement> DueItem(string filters)
        {
            var page = await Body(await manager.GetAsync(duePath + filters));
            Assert.Equal(1, page.GetProperty("total").GetInt32());
            return Assert.Single(page.GetProperty("items").EnumerateArray());
        }

        async Task<JsonElement> InventoryItem()
        {
            const int pageSize = 200;
            for (var number = 1; ; number++)
            {
                using var response = await manager.GetAsync($"{inventory}?commune_id={factory.CommuneId}&page={number}&page_size={pageSize}");
                var page = await Body(response);
                var item = page.GetProperty("items").EnumerateArray().SingleOrDefault(row => row.GetProperty(itemKey).GetString() == id);
                if (item.ValueKind != JsonValueKind.Undefined) return item;
                Assert.True((long)number * pageSize < page.GetProperty("total").GetInt64(), $"Asset {id} was not found in {inventory}.");
            }
        }

        async Task SetInterval(int? interval)
        {
            var install = new DateOnly(2026, 1, 31);
            object payload = isCabinet
                ? new { cabinet_name = marker, geom_wkt = "POINT(106.5 10.97)", data_source = "field", install_date = install, maintenance_interval_months = interval }
                : new { cabinet_id = cabinet, data_source = "simulated", install_date = install, maintenance_interval_months = interval };
            Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync($"{inventory}/{id}", payload)).StatusCode);
        }

        Assert.Null((await DueItem("&status=unknown")).GetProperty("next_maintenance_due").GetString()); // Interval only.
        await SetInterval(null);
        Assert.Null((await DueItem("&status=unknown")).GetProperty("next_maintenance_due").GetString()); // Install date only.

        await SetInterval(1);
        var first = await DueItem("&due_from=2026-02-28&due_to=2026-02-28"); // Default due,overdue filter includes first visits.
        var combined = await Body(await manager.GetAsync($"{Due}?cabinet_id={cabinet}&due_from=2026-02-28&due_to=2026-02-28"));
        Assert.Equal(1, combined.GetProperty("total").GetInt32());
        Assert.Equal(id, Assert.Single(combined.GetProperty("items").EnumerateArray()).GetProperty("asset_id").GetString());
        var details = await Body(await manager.GetAsync($"{inventory}/{id}"));
        var listItem = await InventoryItem();
        foreach (var item in new[] { first, isCabinet ? details.GetProperty("cabinet") : details, listItem })
        {
            Assert.Null(item.GetProperty("last_maintained_at").GetString());
            Assert.Equal("2026-02-28", item.GetProperty("next_maintenance_due").GetString());
            Assert.Equal("overdue", item.GetProperty("maintenance_status").GetString());
        }

        var visit = new DateTime(2026, 2, 1, 17, 0, 0, DateTimeKind.Utc); // Feb 2 in Vietnam.
        await Body(await Visit(kind, id, visit), HttpStatusCode.Created);
        var actual = await DueItem("&status=due");
        Assert.Equal(visit, actual.GetProperty("last_maintained_at").GetDateTime());
        Assert.Equal("2026-03-02", actual.GetProperty("next_maintenance_due").GetString());
        await SetInterval(2);
        Assert.Equal("2026-04-02", (await DueItem("&status=upcoming")).GetProperty("next_maintenance_due").GetString());
    }

    [Fact]
    public async Task Mixed_due_pagination_counts_and_orders_the_combined_relation_before_paging()
    {
        var query = Due + "?status=unknown&data_source=field,simulated&page_size=200";
        var before = (await Body(await manager.GetAsync(query))).GetProperty("total").GetInt32();
        var expected = new List<(string Kind, string Id)>();
        await factory.QueryAsync(async db =>
        {
            using var write = db.EnterUnscopedSystemWriteBackdoor();
            await using var tx = await db.Database.BeginTransactionAsync();
            var cabinets = Enumerable.Range(0, 104).Select(_ => NewCabinet(factory.CommuneId)).ToArray();
            db.AddRange(cabinets); await db.SaveChangesAsync();
            var nodes = cabinets.Select(c => new IotNode { CabinetId = c.CabinetId, CommuneId = c.CommuneId, DataSource = DataSource.Simulated }).ToArray();
            db.AddRange(nodes); await db.SaveChangesAsync();
            expected.AddRange(cabinets.Select(c => ("cabinet", c.CabinetId)));
            expected.AddRange(nodes.Select(n => ("iot_node", n.NodeId)));
            await tx.CommitAsync(); return 0;
        });
        var all = new List<(string Kind, string Id)>();
        for (var page = 1; ; page++)
        {
            var body = await Body(await manager.GetAsync(query + "&page=" + page));
            Assert.Equal(before + 208, body.GetProperty("total").GetInt32());
            var items = body.GetProperty("items").EnumerateArray().ToArray();
            if (items.Length == 0) break;
            all.AddRange(items.Select(i => (i.GetProperty("asset_kind").GetString()!, i.GetProperty("asset_id").GetString()!)));
        }
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(expected.OrderBy(x => x.Kind, StringComparer.Ordinal).ThenBy(x => x.Id.Length).ThenBy(x => x.Id, StringComparer.Ordinal), all.Where(expected.Contains));
        var fieldOnly = await Body(await manager.GetAsync(Due + "?status=unknown&cabinet_id=" + cabinet + "&data_source=field"));
        Assert.Equal("cabinet", Assert.Single(fieldOnly.GetProperty("items").EnumerateArray()).GetProperty("asset_kind").GetString());
        var nodeOnly = await Body(await manager.GetAsync(Due + "?status=unknown&cabinet_id=" + cabinet + "&data_source=simulated"));
        Assert.Equal("iot_node", Assert.Single(nodeOnly.GetProperty("items").EnumerateArray()).GetProperty("asset_kind").GetString());
    }

    [Fact]
    public async Task Anonymous_and_machine_authorization_cannot_read_or_enter_maintenance_history()
    {
        using var anonymous = host.CreateClient();
        foreach (var path in new[] { History, Due }) Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(History, new { })).StatusCode);
        anonymous.DefaultRequestHeaders.Authorization = new("Device", "not-a-bearer-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(History)).StatusCode);
        anonymous.DefaultRequestHeaders.Authorization = new("Broker", "not-a-bearer-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Due)).StatusCode);
    }

    [Theory]
    [InlineData("cabinet")] [InlineData("pole")]
    public async Task New_entity_has_its_own_read_scope_write_guard_and_exactly_one_audit_requirement(string kind)
    {
        var id = (await Body(await Visit(kind, kind == "pole" ? pole : cabinet), HttpStatusCode.Created)).GetProperty("maintenance_id").GetString()!;
        await factory.QueryAsync(async db =>
        {
            // No HTTP scope: data is hidden, including a lookup by a known ID.
            Assert.False(await db.Set<AssetMaintenance>().AnyAsync(m => m.MaintenanceId == id));
            var original = await db.Set<AssetMaintenance>().IgnoreQueryFilters().AsNoTracking().SingleAsync(m => m.MaintenanceId == id);
            original.MaintenanceId = "AMT-" + Guid.NewGuid().ToString("N"); original.ClientOpId = Guid.NewGuid();
            db.Add(original);
            Assert.Contains("exactly one", Assert.Throws<InvalidOperationException>(() => db.SaveChanges()).Message);
            Assert.Contains("exactly one", (await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync())).Message);
            AuditEvent Audit() => new() { CommuneId = factory.CommuneId, EntityType = AuditEntityType.AssetMaintenance,
                EntityId = original.MaintenanceId, ActorKind = AuditActorKind.User, ActorUserId = factory.ManagerUserId,
                ActorRole = UserRole.Manager, Action = AuditAction.Created, OccurredAt = now, CorrelationId = marker, AfterState = "{}" };
            db.AddRange(Audit(), Audit());
            Assert.Contains("exactly one", (await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync())).Message);
            db.ChangeTracker.Clear(); db.Add(original); db.Add(Audit());
            var sync = Assert.Throws<LuxMap.Shared.Http.LuxMapException>(() => db.SaveChanges());
            Assert.Equal("COMMUNE_FORBIDDEN", sync.Code);
            var asyncError = await Assert.ThrowsAsync<LuxMap.Shared.Http.LuxMapException>(() => db.SaveChangesAsync());
            Assert.Equal("COMMUNE_FORBIDDEN", asyncError.Code);
            return 0;
        });
    }

    [Theory]
    [InlineData("cabinet")]
    [InlineData("iot_node")]
    [InlineData("pole")]
    public async Task Manual_visits_take_the_common_asset_lock_not_just_a_foreign_key_lock(string kind)
    {
        await factory.QueryAsync(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            // NO KEY UPDATE does not conflict with an FK's KEY SHARE: only the explicit asset lock should wait here.
            if (kind == "cabinet") await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM electrical_cabinet WHERE cabinet_id = {cabinet} FOR NO KEY UPDATE");
            else if (kind == "iot_node") await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM iot_node WHERE node_id = {node} FOR NO KEY UPDATE");
            else await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM pole WHERE pole_id = {pole} FOR NO KEY UPDATE");
            var pending = Visit(kind, kind == "cabinet" ? cabinet : kind == "iot_node" ? node : pole);
            try { await Assert.ThrowsAsync<TimeoutException>(() => pending.WaitAsync(TimeSpan.FromSeconds(1))); }
            finally { await tx.RollbackAsync(); }
            await Body(await pending, HttpStatusCode.Created);
            return 0;
        });
    }

    [Fact]
    public async Task Manual_and_due_service_guards_also_refuse_an_engineer_outside_the_controller()
    {
        await factory.QueryAsync(async db =>
        {
            var service = new AssetMaintenanceService(db, new MaintenanceNodeLookup(), new EngineerActor(performer),
                factory.Services.GetRequiredService<ICommuneScopeAccessor>(), new RefuseAudit(), new FixedClock(now), new WarrantyOptions(), new LuxMap.Modules.WorkOrders.ActiveAssetMaintenanceLookup());
            var create = await Assert.ThrowsAsync<LuxMap.Shared.Http.LuxMapException>(() => service.CreateAsync(new CreateAssetMaintenanceRequest(), default));
            Assert.Equal("ROLE_FORBIDDEN", create.Code);
            var due = await Assert.ThrowsAsync<LuxMap.Shared.Http.LuxMapException>(() => service.DueAsync(new MaintenanceDueFilter(), PageRequest.Create(), default));
            Assert.Equal("ROLE_FORBIDDEN", due.Code);
            return 0;
        });
    }
}
