using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class ReviewedAssetImportTests(AssetImportFixture fixture) : AssetWorkbookTestContext(fixture)
{
    private const string Endpoint = "/api/v1/assets/import/workbook";

    [Fact]
    public async Task Vietnamese_preview_is_read_only_and_commit_replay_keeps_the_same_records()
    {
        using var client = Client();
        var fields = Full()[..4];
        var lamps = Lamp("0007", "2025-05-01", "Road X");
        var preview = await Preview(client, [.. fields, lamps]);
        Assert.Equal("awaiting_decisions", preview.GetProperty("status").GetString());
        var conflicts = preview.GetProperty("conflicts").EnumerateArray().ToArray();
        Assert.Equal(new[] { "segment-2", "cabinet-2", "feeder-2", "pole-2" },
            conflicts.Select(x => x.GetProperty("conflict_id").GetString()));
        Assert.All(conflicts, row => Assert.Empty(row.GetProperty("dependencies").EnumerateArray()));
        var conflict = conflicts[0];
        Assert.Equal("NEW_SEGMENT_CONFIRMATION", conflict.GetProperty("conflict_type").GetString());
        Assert.Equal(new[] { "SKIP_BRANCH", "MERGE_BRANCH" },
            conflict.GetProperty("available_actions").EnumerateArray().Select(x => x.GetString()));
        Assert.Empty(await Snapshot());
        var id = preview.GetProperty("import_session_id").GetGuid();
        using var incomplete = await Commit(client, id, "segment-2", "MERGE_BRANCH");
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);
        using var first = await CommitNew(client, preview);
        var firstBody = await Read(first);
        Assert.Equal(5, firstBody.GetProperty("summary").GetProperty("inserted").GetInt32());
        using var repeated = await Commit(client, id);
        Assert.Equal(firstBody.GetRawText(), (await Read(repeated)).GetRawText());
        await Fixture.QueryAsync(async db =>
        {
            var saved = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            Assert.Equal("0007", saved.LampCode);
            Assert.Equal("Road X", saved.LampModel);
            Assert.Equal(1, saved.LampCount);
            return true;
        });
    }

    [Fact]
    public async Task Replacing_an_occupied_lamp_keeps_history_and_a_second_old_preview_becomes_stale()
    {
        using var client = Client();
        var baseline = await Preview(client, [.. Full()[..4], Lamp("DEN-A", "2025-05-01", "Road X")]);
        using var inserted = await CommitNew(client, baseline);
        await Read(inserted);
        var next = Lamp("DEN-B", "2025-06-01", "Road X");
        var preview = await Preview(client, [next]);
        var stale = await Preview(client, [next]);
        var conflict = Assert.Single(preview.GetProperty("conflicts").EnumerateArray());
        Assert.Equal("LAMP_OCCUPANCY_CONFLICT", conflict.GetProperty("conflict_type").GetString());
        var choice = conflict.GetProperty("conflict_id").GetString();
        using var missing = await Commit(client, preview.GetProperty("import_session_id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var replaced = await Commit(client, preview.GetProperty("import_session_id").GetGuid(), choice, "REPLACE_LAMP");
        var replacedBody = await Read(replaced);
        Assert.Equal(1, replacedBody.GetProperty("summary").GetProperty("retired_fixtures").GetInt32());
        var item = Assert.Single(replacedBody.GetProperty("items").EnumerateArray());
        Assert.Equal("DEN-B", item.GetProperty("lamp_code").GetString());
        Assert.Equal("DEN-A", item.GetProperty("retired_lamp_code").GetString());
        using var staleResult = await Commit(client, stale.GetProperty("import_session_id").GetGuid(), choice, "REPLACE_LAMP");
        Assert.Equal(HttpStatusCode.Conflict, staleResult.StatusCode);
        await Fixture.QueryAsync(async db =>
        {
            var saved = await db.Set<Fixture>().IgnoreQueryFilters().Where(x => x.CommuneId == Commune)
                .OrderBy(x => x.InstallDate).ToListAsync();
            Assert.Equal(2, saved.Count);
            Assert.Equal("DEN-A", saved[0].LampCode);
            Assert.Equal(new DateOnly(2025, 6, 1), saved[0].RemovedDate);
            Assert.Equal("DEN-B", saved[1].LampCode);
            Assert.Null(saved[1].RemovedDate);
            return true;
        });
    }

    [Fact]
    public async Task Skipping_a_branch_excludes_its_child_lamp_but_keeps_other_new_assets()
    {
        using var client = Client();
        var baseline = await Preview(client, Full()[..4]);
        using var inserted = await CommitNew(client, baseline);
        await Read(inserted);
        var poles = new AssetWorkbookFile.Sheet("Cột điện", ["Mã cột", "Thuộc tuyến", "Thuộc mạch", "Ghi chú"],
            [(2, Row(("Mã cột", "008"), ("Thuộc tuyến", "TUYEN-A"), ("Thuộc mạch", "MACH-A"), ("Ghi chú", "New pole")))]);
        var cabinets = new AssetWorkbookFile.Sheet("Tủ điện", ["Mã tủ", "Tên tủ", "Vị trí tủ"],
            [(2, Row(("Mã tủ", "TU-B"), ("Tên tủ", "Another cabinet"), ("Vị trí tủ", "POINT(106.49 10.97)")))]);
        var preview = await Preview(client, [poles, cabinets, Lamp("DEN-B", "2025-06-01", "Road X", "008")]);
        using var result = await CommitNew(client, preview, "pole-2");
        var summary = (await Read(result)).GetProperty("summary");
        Assert.Equal(2, summary.GetProperty("skipped").GetInt32());
        Assert.Equal(1, summary.GetProperty("inserted").GetInt32());
    }

    [Fact]
    public async Task A_changed_cabinet_warranty_is_a_conflict_and_a_bad_date_is_rejected_at_preview()
    {
        using var client = Client();
        var baseline = await Preview(client, [Cabinet("2027-01-01")]);
        using var inserted = await CommitNew(client, baseline);
        await Read(inserted);

        var invalid = await Preview(client, [Cabinet("01/02/2028")]);
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        Assert.Equal("warranty_expiry", Assert.Single(invalid.GetProperty("errors").EnumerateArray())
            .GetProperty("field").GetString());

        var preview = await Preview(client, [Cabinet("2028-01-01")]);
        var conflict = Assert.Single(preview.GetProperty("conflicts").EnumerateArray());
        Assert.Equal("ATTRIBUTE_CONFLICT", conflict.GetProperty("conflict_type").GetString());
        using var updated = await Commit(client, preview.GetProperty("import_session_id").GetGuid(),
            conflict.GetProperty("conflict_id").GetString(), "USE_IMPORTED");
        await Read(updated);
        await Fixture.QueryAsync(async db =>
        {
            var saved = await db.Set<ElectricalCabinet>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            Assert.Equal(new DateOnly(2028, 1, 1), saved.WarrantyExpiry);
            return true;
        });
    }

    [Fact]
    public async Task Moving_a_cabinet_to_another_road_is_a_relation_conflict_applied_only_when_chosen()
    {
        using var client = Client();
        var roads = Full()[0];
        roads.Rows.Add((3, Row(("external_ref", "TUYEN-B"), ("segment_name", "Second"), ("road_class", "inter_village"))));
        using var inserted = await CommitNew(client, await Preview(client, [roads, Standing("TUYEN-A")]));
        await Read(inserted);

        var preview = await Preview(client, [roads, Standing("TUYEN-B")]);
        var conflict = Assert.Single(preview.GetProperty("conflicts").EnumerateArray());
        Assert.Equal("RELATION_CONFLICT", conflict.GetProperty("conflict_type").GetString());
        using var updated = await Commit(client, preview.GetProperty("import_session_id").GetGuid(),
            conflict.GetProperty("conflict_id").GetString(), "USE_IMPORTED");
        await Read(updated);

        await Fixture.QueryAsync(async db =>
        {
            var second = await db.Set<RoadSegment>().IgnoreQueryFilters()
                .SingleAsync(x => x.CommuneId == Commune && x.ExternalRef == "TUYEN-B");
            var cabinet = await db.Set<ElectricalCabinet>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            Assert.Equal(second.SegmentId, cabinet.SegmentId);
            return true;
        });

        static AssetWorkbookFile.Sheet Standing(string road)
        {
            string[] columns = ["Mã tủ", "Tên tủ", "Vị trí tủ", "Đặt trên tuyến"];
            return new("Tủ điện", columns, [(2, Row((columns[0], "TU-R"), (columns[1], "Roadside cabinet"),
                (columns[2], "POINT(106.49 10.97)"), (columns[3], road)))]);
        }
    }

    private static AssetWorkbookFile.Sheet Cabinet(string warranty)
    {
        string[] columns = ["Mã tủ", "Tên tủ", "Vị trí tủ", "Hết bảo hành"];
        return new("Tủ điện", columns, [(2, Row((columns[0], "TU-W"), (columns[1], "Warranty cabinet"),
            (columns[2], "POINT(106.49 10.97)"), (columns[3], warranty)))]);
    }

    [Theory]
    [InlineData("segment-2")]
    [InlineData("cabinet-2")]
    [InlineData("feeder-2")]
    public async Task Skipping_a_new_parent_keeps_the_other_rows_and_clears_only_its_link(string skippedConflict)
    {
        using var client = Client();
        var sheets = Full()[..4];
        sheets[1].Rows[0].Cells["segment_external_ref"] = "TUYEN-A";
        var preview = await Preview(client, [.. sheets, Lamp("DEN-A", "2025-05-01", "Road X")]);
        using var response = await CommitNew(client, preview, skippedConflict);
        var result = await Read(response);
        Assert.Equal(1, result.GetProperty("summary").GetProperty("skipped").GetInt32());
        Assert.Equal(4, result.GetProperty("summary").GetProperty("inserted").GetInt32());

        await Fixture.QueryAsync(async db =>
        {
            var pole = await db.Set<Pole>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            var lamp = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            Assert.Equal(pole.PoleId, lamp.PoleId);
            Assert.Equal(skippedConflict == "segment-2", pole.SegmentId is null);
            Assert.Equal(skippedConflict == "feeder-2", pole.FeederId is null);
            Assert.Equal(skippedConflict == "feeder-2", pole.FeederSource is null);
            if (skippedConflict != "cabinet-2")
            {
                var cabinet = await db.Set<ElectricalCabinet>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
                Assert.Equal(skippedConflict == "segment-2", cabinet.SegmentId is null);
            }
            if (skippedConflict != "feeder-2")
            {
                var feeder = await db.Set<Feeder>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
                Assert.Equal(skippedConflict == "cabinet-2", feeder.CabinetId is null);
                Assert.Equal(skippedConflict == "cabinet-2", feeder.CabinetSource is null);
            }
            return true;
        });
    }

    [Fact]
    public async Task Skipping_the_new_pole_does_not_require_a_decision_for_an_existing_lamp_moving_to_it()
    {
        using var client = Client();
        var baseline = await Preview(client, [.. Full()[..4], Lamp("DEN-A", "2025-05-01", "Road X")]);
        using var inserted = await CommitNew(client, baseline);
        await Read(inserted);

        var pole = Full()[3];
        pole.Rows[0].Cells["external_ref"] = "008";
        var preview = await Preview(client, [pole, Lamp("DEN-A", "2025-05-01", "Road X", "008")]);
        var lampConflict = preview.GetProperty("conflicts").EnumerateArray()
            .Single(x => x.GetProperty("asset_type").GetString() == "fixture");
        Assert.Equal("pole-2", Assert.Single(lampConflict.GetProperty("dependencies").EnumerateArray()).GetString());

        using var response = await Commit(client, preview.GetProperty("import_session_id").GetGuid(), "pole-2", "SKIP_BRANCH");
        var result = await Read(response);
        Assert.Equal(2, result.GetProperty("summary").GetProperty("skipped").GetInt32());
        await Fixture.QueryAsync(async db =>
        {
            var originalPole = await db.Set<Pole>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            var lamp = await db.Set<Fixture>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            Assert.Equal("007", originalPole.ExternalRef);
            Assert.Equal(originalPole.PoleId, lamp.PoleId);
            return true;
        });
    }

    [Fact]
    public async Task Skipping_the_proposed_new_feeder_keeps_the_existing_pole_link()
    {
        using var client = Client();
        var baseline = await Preview(client, Full()[..4]);
        using var inserted = await CommitNew(client, baseline);
        await Read(inserted);

        var feeder = Full()[2];
        feeder.Rows[0].Cells["external_ref"] = "MACH-B";
        var pole = Full()[3];
        pole.Rows[0].Cells["feeder_external_ref"] = "MACH-B";
        var preview = await Preview(client, [feeder, pole]);
        using var response = await client.PostAsJsonAsync(Endpoint + "/commit", new
        {
            import_session_id = preview.GetProperty("import_session_id").GetGuid(),
            decisions = new[]
            {
                new { conflict_id = "feeder-2", action = "SKIP_BRANCH" },
                new { conflict_id = "pole-2", action = "USE_IMPORTED" },
            },
        });
        await Read(response);
        await Fixture.QueryAsync(async db =>
        {
            var saved = await db.Set<Pole>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            var original = await db.Set<Feeder>().IgnoreQueryFilters().SingleAsync(x => x.CommuneId == Commune);
            Assert.Equal("MACH-A", original.ExternalRef);
            Assert.Equal(original.FeederId, saved.FeederId);
            Assert.NotNull(saved.FeederSource);
            return true;
        });
    }

    [Fact]
    public async Task An_error_names_the_excel_cell_and_what_is_typed_there()
    {
        using var client = Client();
        string[] columns = ["Mã tủ", "Tên tủ", "Vị trí tủ", "Hết bảo hành"];
        var preview = await Preview(client, [new("Tủ điện", columns, [(2, Row((columns[0], "TU-CELL"),
            (columns[2], "POINT(106.49 10.97)"), (columns[3], "31/12/2027")))])]);

        var errors = preview.GetProperty("errors").EnumerateArray().ToList();
        var typed = errors.First(e => e.GetProperty("field").GetString() == "warranty_expiry");
        Assert.Equal("D2", typed.GetProperty("cell").GetString());
        Assert.Equal("31/12/2027", typed.GetProperty("value").GetString());
        var empty = errors.First(e => e.GetProperty("field").GetString() == "cabinet_name");
        Assert.Equal("B2", empty.GetProperty("cell").GetString());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("value").ValueKind);
    }

    [Theory]
    [InlineData("LINESTRING(106.49 10.97, 107.20 10.50)", false)]
    [InlineData("LINESTRING(106.45 10.95, 106.45 10.97)", true)]
    public async Task Preview_checks_the_whole_line_and_allows_the_boundary_edge(string wkt, bool covered)
    {
        using var client = Client();
        var segment = Full()[0];
        segment.Rows[0].Cells["geom_wkt"] = wkt;
        var preview = await Preview(client, [segment]);
        Assert.Equal(covered ? "awaiting_decisions" : "invalid", preview.GetProperty("status").GetString());
        if (covered)
        {
            Assert.Empty(preview.GetProperty("errors").EnumerateArray());
            return;
        }
        var issue = Assert.Single(preview.GetProperty("errors").EnumerateArray());
        Assert.Equal("geom_wkt", issue.GetProperty("field").GetString());
        Assert.Equal("Tuyến đường", issue.GetProperty("sheet").GetString());
        Assert.Equal(2, issue.GetProperty("row").GetInt32());
    }

    [Fact]
    public async Task Commit_rechecks_the_route_if_the_boundary_changed_after_preview()
    {
        using var client = Client();
        var preview = await Preview(client, Full()[..4]);
        await Fixture.QueryAsync(async db =>
        {
            var commune = await db.Set<AdministrativeUnit>().SingleAsync(x => x.CommuneId == Commune);
            commune.Boundary = AssetImportFixture.Rectangles((106.48, 10.96, 106.495, 10.975));
            await db.SaveChangesAsync();
            return true;
        });

        using var response = await CommitNew(client, preview);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("geom_wkt", error.RootElement.GetProperty("error").GetProperty("details").GetProperty("field").GetString());
        Assert.Empty(await Snapshot());
    }

    private static AssetWorkbookFile.Sheet ManufacturerLamp(string? manufacturer, string label = "Nhà sản xuất", string code = "DEN-NSX")
    {
        var lamp = Lamp(code, "2025-05-01", "Road X");
        lamp = lamp with { Columns = [.. lamp.Columns, label] };
        lamp.Rows[0].Cells[label] = manufacturer;
        return lamp;
    }

    private Task<string?> SavedManufacturer() => Fixture.QueryAsync(db => db.Set<Fixture>().IgnoreQueryFilters()
        .Where(x => x.CommuneId == Commune && x.RemovedDate == null).Select(x => x.Manufacturer).SingleAsync());

    [Fact]
    public async Task Manufacturer_is_trimmed_compared_and_saved_only_for_the_selected_decision()
    {
        using var client = Client();
        var preview = await Preview(client, [.. Full()[..4], ManufacturerLamp("  Rạng Đông  ")]);
        using var inserted = await CommitNew(client, preview);
        await Read(inserted);
        Assert.Equal("Rạng Đông", await SavedManufacturer());
        var same = await Preview(client, [ManufacturerLamp("Rạng Đông")]);
        Assert.Equal("ready", same.GetProperty("status").GetString());
        var edited = await Preview(client, [ManufacturerLamp("Philips")]);
        var conflict = Assert.Single(edited.GetProperty("conflicts").EnumerateArray());
        Assert.Contains(conflict.GetProperty("changed_fields").EnumerateArray(), field => field.GetProperty("field").GetString() == "manufacturer");
        using var kept = await Commit(client, edited.GetProperty("import_session_id").GetGuid(), conflict.GetProperty("conflict_id").GetString(), "KEEP_EXISTING");
        await Read(kept);
        Assert.Equal("Rạng Đông", await SavedManufacturer());
        edited = await Preview(client, [ManufacturerLamp("Philips")]);
        conflict = Assert.Single(edited.GetProperty("conflicts").EnumerateArray());
        using var updated = await Commit(client, edited.GetProperty("import_session_id").GetGuid(), conflict.GetProperty("conflict_id").GetString(), "USE_IMPORTED");
        await Read(updated);
        Assert.Equal("Philips", await SavedManufacturer());
        foreach (var sheet in new[] { ManufacturerLamp(null), ManufacturerLamp("   "), Lamp("DEN-NSX", "2025-05-01", "Road X") })
        {
            var unchanged = await Preview(client, [sheet]);
            Assert.Equal("ready", unchanged.GetProperty("status").GetString());
            using var committed = await Commit(client, unchanged.GetProperty("import_session_id").GetGuid());
            await Read(committed);
            Assert.Equal("Philips", await SavedManufacturer());
        }
        var replacement = await Preview(client, [ManufacturerLamp("Osram", code: "DEN-NEW")]);
        var replace = Assert.Single(replacement.GetProperty("conflicts").EnumerateArray());
        using var replaced = await Commit(client, replacement.GetProperty("import_session_id").GetGuid(), replace.GetProperty("conflict_id").GetString(), "REPLACE_LAMP");
        await Read(replaced);
        Assert.Equal("Osram", await SavedManufacturer());
        Assert.Equal("Philips", await Fixture.QueryAsync(db => db.Set<Fixture>().IgnoreQueryFilters()
            .Where(x => x.CommuneId == Commune && x.RemovedDate != null).Select(x => x.Manufacturer).SingleAsync()));
    }

    [Theory]
    [InlineData("Nhà sản xuất")]
    [InlineData("manufacturer")]
    public async Task Manufacturer_header_aliases_accept_128_characters_and_reject_129_at_preview(string label)
    {
        using var client = Client();
        var valid = await Preview(client, [.. Full()[..4], ManufacturerLamp(new string('A', 128), label)]);
        Assert.Empty(valid.GetProperty("errors").EnumerateArray());
        var invalid = await Preview(client, [.. Full()[..4], ManufacturerLamp(new string('A', 129), label)]);
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        Assert.Contains(invalid.GetProperty("errors").EnumerateArray(), e => e.GetProperty("field").GetString() == "manufacturer" && e.GetProperty("row").GetInt32() == 2);
    }

    private async Task<JsonElement> Preview(HttpClient client, AssetWorkbookFile.Sheet[] sheets)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(AssetWorkbookFile.Create(sheets)), "file", "inventory.xlsx");
        form.Add(new StringContent(Commune), "commune_id");
        form.Add(new StringContent("field"), "data_source");
        using var response = await client.PostAsync(Endpoint + "/preview", form);
        return await Read(response);
    }

    private static Task<HttpResponseMessage> CommitNew(HttpClient client, JsonElement preview, params string[] skipped)
        => client.PostAsJsonAsync(Endpoint + "/commit", new
        {
            import_session_id = preview.GetProperty("import_session_id").GetGuid(),
            decisions = preview.GetProperty("conflicts").EnumerateArray()
                .Select(x => x.GetProperty("conflict_id").GetString())
                .Select(id => new { conflict_id = id, action = skipped.Contains(id) ? "SKIP_BRANCH" : "MERGE_BRANCH" })
                .ToArray(),
        });

    private static Task<HttpResponseMessage> Commit(HttpClient client, Guid id, string? conflict = null, string? action = null)
        => client.PostAsJsonAsync(Endpoint + "/commit", new
        {
            import_session_id = id,
            decisions = conflict is null ? [] : new[] { new { conflict_id = conflict, action } },
        });

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    private static AssetWorkbookFile.Sheet Lamp(string code, string date, string model, string pole = "007")
    {
        string[] columns = ["Gắn trên cột", "Mã đèn thực tế", "Nguồn điện", "Công suất (W)", "Ngày lắp", "Model đèn"];
        return new("Bóng đèn", columns, [(2, Row((columns[0], pole), (columns[1], code), (columns[2], "grid"),
            (columns[3], 100), (columns[4], date), (columns[5], model)))]);
    }
}
