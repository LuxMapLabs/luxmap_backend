using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class IotNodeListAccessTests(AssetImportFixture fixture)
{
    [Fact]
    public async Task Lists_apply_commune_and_active_feeder_before_pagination_for_manager_only()
    {
        using var manager = await fixture.ManagerClientAsync();
        using var foreign = await fixture.ForeignCommuneClientAsync();
        using var admin = await fixture.SeededClientAsync("admin", "SEED_ADMIN_PASSWORD");
        const string path = "/api/v1/iot/nodes";
        var before = await ReadAll(manager);

        var setup = new LightingTestRig(fixture);
        var rig = await setup.RigAsync(issueSecret: false);
        var mounted = await CreateNode();
        var detached = await CreateNode();
        await fixture.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE iot_node SET cabinet_id = NULL WHERE node_id = {detached}"));

        var visible = await ReadAll(manager);
        Assert.Equal(before.Total + 1, visible.Total);
        Assert.Contains(visible.Items[rig.Node].GetProperty("feeder_id").GetString(), rig.Feeders);
        Assert.DoesNotContain(mounted, visible.Items.Keys);
        Assert.DoesNotContain(detached, visible.Items.Keys);
        Assert.DoesNotContain(rig.Node, (await ReadAll(foreign)).Items.Keys);

        var all = await ReadAll(admin);
        Assert.Contains(rig.Node, all.Items.Keys);
        Assert.Equal(rig.Cabinet, all.Items[mounted].GetProperty("cabinet_id").GetString());
        Assert.Equal(JsonValueKind.Null, all.Items[mounted].GetProperty("feeder_id").ValueKind);
        foreach (var field in new[] { "cabinet_id", "location", "feeder_id" })
            Assert.Equal(JsonValueKind.Null, all.Items[detached].GetProperty(field).ValueKind);
        Assert.Equal(fixture.CommuneId, all.Items[detached].GetProperty("commune_id").GetString());

        async Task<string> CreateNode()
        {
            using var response = await manager.PostAsJsonAsync("/api/v1/assets/iot-nodes",
                new { cabinet_id = rig.Cabinet, data_source = "calibration_rig", supports_remote_control = false });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return response.Headers.Location!.OriginalString.Split('/')[^1];
        }

        static async Task<(int Total, Dictionary<string, JsonElement> Items)> ReadAll(HttpClient client)
        {
            const int size = 20;
            var items = new Dictionary<string, JsonElement>();
            for (var page = 1; ; page++)
            {
                var result = await client.GetFromJsonAsync<JsonElement>($"{path}?page={page}&page_size={size}");
                var total = result.GetProperty("total").GetInt32();
                foreach (var item in result.GetProperty("items").EnumerateArray())
                    items.Add(item.GetProperty("node_id").GetString()!, item.Clone());
                if (page * size >= total)
                {
                    Assert.Equal(total, items.Count);
                    return (total, items);
                }
            }
        }
    }
}
