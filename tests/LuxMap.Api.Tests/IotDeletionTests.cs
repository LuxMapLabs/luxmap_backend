using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Faults;
using LuxMap.Modules.Faults.Entities;
using LuxMap.Modules.IOT;
using LuxMap.Modules.IOT.Entities;
using LuxMap.Modules.IOT.Jobs;
using LuxMap.Persistence.Jobs;
using LuxMap.Shared.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LuxMap.Api.Tests;

public sealed partial class IotDiagnosticsTests
{
    [Fact]
    public Task Feeder_command_history_survives_reassignment_and_combines_replacement_nodes()
    {
        var bridge = new ReportedPowerBridge();
        return WithSharedCabinetAsync(async (manager, rig, _, admin) =>
        {
            async Task Send(string node, string command)
            {
                using var response = await manager.PostAsJsonAsync($"/api/v1/iot/nodes/{node}/command", new { mode = "MANUAL", command });
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
                bridge.Acknowledge(command);
            }
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/v1/iot/nodes/{rig.First}", SourceBody(rig))).StatusCode);
            await Send(rig.First, "ON");
            var oldAutoAt = DateTimeOffset.UtcNow;
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/v1/iot/nodes/{rig.First}", SourceBody(rig, rig.OtherFeeder))).StatusCode);
            await Send(rig.First, "OFF");
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/iot/nodes/{rig.First}")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/v1/iot/nodes/{rig.Second}", SourceBody(rig))).StatusCode);
            await Send(rig.Second, "OFF");
            var newAutoAt = DateTimeOffset.UtcNow;
            var original = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/iot/feeders/{rig.Feeder}/command/history?page_size=1");
            Assert.Equal(2, original.GetProperty("total").GetInt32());
            Assert.Equal(rig.Second, original.GetProperty("items")[0].GetProperty("node_id").GetString());
            var older = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/iot/feeders/{rig.Feeder}/command/history?page=2&page_size=1");
            Assert.Equal(rig.First, older.GetProperty("items")[0].GetProperty("node_id").GetString());
            Assert.Equal("ON", older.GetProperty("items")[0].GetProperty("command").GetString());
            var other = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/iot/feeders/{rig.OtherFeeder}/command/history");
            Assert.Equal(1, other.GetProperty("total").GetInt32());
            Assert.Equal("OFF", other.GetProperty("items")[0].GetProperty("command").GetString());
            bridge.AutoTransitions = [
                new { eventId = "old-node-auto", deviceId = "probe", feederId = rig.Feeder, command = "ON", occurredAt = oldAutoAt, receivedAt = newAutoAt },
                new { eventId = "new-node-auto", deviceId = "probe", feederId = rig.Feeder, command = "OFF", occurredAt = newAutoAt, receivedAt = newAutoAt },
            ];
            var automatic = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/iot/feeders/{rig.Feeder}/command/history");
            Assert.Equal(4, automatic.GetProperty("total").GetInt32());
            foreach (var (eventId, owner) in new[] { ("old-node-auto", rig.First), ("new-node-auto", rig.Second) })
            {
                var entry = automatic.GetProperty("items").EnumerateArray().Single(e => e.GetProperty("command_id").GetString() == eventId);
                Assert.Equal(owner, entry.GetProperty("node_id").GetString());
                Assert.Equal("sensor", entry.GetProperty("requested_by").GetString());
            }
            Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/v1/iot/nodes/{rig.Second}/command/history")).StatusCode);
        }, bridge);
    }

    [Fact]
    public Task Deleting_a_server_racing_with_assignment_cannot_leave_an_orphan_source()
        => WithSharedCabinetAsync(async (_, rig, _, admin) =>
        {
            var assigning = admin.PutAsJsonAsync($"/api/v1/iot/nodes/{rig.First}", SourceBody(rig));
            var deleting = admin.DeleteAsync($"/api/v1/iot/servers/{rig.Server}");
            await Task.WhenAll(assigning, deleting);
            using var assigned = await assigning;
            using var deleted = await deleting;
            Assert.True(
                assigned.StatusCode == HttpStatusCode.NoContent && deleted.StatusCode == HttpStatusCode.Conflict ||
                assigned.StatusCode == HttpStatusCode.NotFound && deleted.StatusCode == HttpStatusCode.NoContent,
                $"assignment={assigned.StatusCode}, deletion={deleted.StatusCode}");
        }, new ReportedPowerBridge());

    [Fact]
    public Task Hard_delete_retains_commands_faults_and_scoped_history_after_server_removal()
    {
        var bridge = new ReportedPowerBridge();
        return WithSharedCabinetAsync(async (manager, rig, services, admin) =>
        {
            Assert.Equal(HttpStatusCode.NoContent,
                (await admin.PutAsJsonAsync($"/api/v1/iot/nodes/{rig.First}", SourceBody(rig))).StatusCode);
            var path = $"/api/v1/iot/nodes/{rig.First}";
            using var command = await manager.PostAsJsonAsync(path + "/command", new { mode = "MANUAL", command = "ON" });
            Assert.True(command.IsSuccessStatusCode, await command.Content.ReadAsStringAsync());
            bridge.Acknowledge("ON");
            var before = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/iot/feeders/{rig.Feeder}/command/history");
            Assert.Equal("success", before.GetProperty("items")[0].GetProperty("status").GetString());

            var contexts = fixture.Services.GetRequiredService<JobContextFactory>();
            var lookup = services.GetRequiredService<IActiveWorkOrderLookup>();
            var now = DateTime.UtcNow.AddMinutes(-10);
            for (var step = 0; step < 7; step++)
            {
                await using var db = contexts.Open(fixture.CommuneId);
                var stored = await db.Set<IotSourceRegistration>().SingleAsync(s => s.NodeId == rig.First);
                var profile = JsonSerializer.Deserialize<NodeProfile>(stored.Profile, LuxMapJsonOptions.Default)!;
                var at = now.AddSeconds(step * 30);
                var diagnosis = new IotDiagnosticResult(rig.First, rig.Feeder, "anomaly",
                    new(at, "ON", 0, 0, 0), [new("voltage_loss")]) {
                    MeasuredAt = at, MeasurementKey = $"deletion/{step}", MeasurementSequence = step,
                    ElectricalStatus = "fresh", ElectricalWindow = new("evaluated", 5, 5, 0, 0, 0),
                };
                await IotDiagnosticJob.SaveAsync(db, lookup.InContext(db), rig.First, profile, diagnosis, "anomaly", at, "test:delete", default);
            }
            var faultId = await fixture.QueryAsync(db => db.Set<Fault>().IgnoreQueryFilters()
                .Where(f => f.OriginNodeId == rig.First).Select(f => f.FaultId).SingleAsync());
            Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/iot/servers/{rig.Server}")).StatusCode);
            using var forbiddenDelete = await manager.DeleteAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenDelete.StatusCode);
            Assert.Equal("ROLE_FORBIDDEN", (await forbiddenDelete.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("error").GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsJsonAsync(path + "/command",
                new { mode = "MANUAL", command = "OFF" })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/iot/servers/{rig.Server}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/v1/iot/servers/{rig.Server}/credential", null)).StatusCode);

            var after = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/iot/feeders/{rig.Feeder}/command/history");
            Assert.Equal(before.GetProperty("total").GetInt32(), after.GetProperty("total").GetInt32());
            Assert.Equal("success", after.GetProperty("items")[0].GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/v1/faults/{faultId}")).StatusCode);
            var episodes = await manager.GetFromJsonAsync<JsonElement>($"/api/v1/iot/feeders/{rig.Feeder}/diagnostics/history");
            Assert.NotEmpty(episodes.GetProperty("items").EnumerateArray());
            Assert.Equal(faultId, episodes.GetProperty("items")[0].GetProperty("fault_id").GetString());

            using var foreign = await fixture.ForeignCommuneClientAsync();
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/iot/feeders/{rig.Feeder}/command/history");
            request.Headers.Authorization = foreign.DefaultRequestHeaders.Authorization;
            Assert.Equal(HttpStatusCode.NotFound, (await manager.SendAsync(request)).StatusCode);
        }, bridge);
    }
}
