using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Modules.Assets.Import;
using LuxMap.Modules.Citizen.Entities;
using LuxMap.Modules.Notifications.Entities;
using LuxMap.Persistence.Audit;
using Microsoft.EntityFrameworkCore;

namespace LuxMap.Api.Tests;

[Collection(nameof(AssetDatabaseCollection))]
public sealed class AssetImportWorkbookSyncTests(AssetImportFixture fixture) : AssetWorkbookTestContext(fixture)
{
    private static AssetWorkbookFile.Sheet Delete(ImportKind kind, string reference)
        => AssetWorkbookFile.Asset(kind, Row(("external_ref", reference), ("action", " DeLeTe ")))
            with { Columns = ["external_ref", "action"] };

    private async Task<JsonElement> Preview(params AssetWorkbookFile.Sheet[] sheets)
    {
        using var response = await Upload(AssetWorkbookFile.Create(sheets), commune: Commune, dryRun: true);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        using var json = JsonDocument.Parse(text);
        return json.RootElement.Clone();
    }

    private Task<(int Audit, int Notifications)> SideEffects() => Fixture.QueryAsync(async db => (
        await db.Set<AuditEvent>().IgnoreQueryFilters().CountAsync(e => e.CommuneId == Commune),
        await db.Set<Notification>().IgnoreQueryFilters().CountAsync(e => e.CommuneId == Commune)));

    [Fact]
    public async Task Preview_rolls_back_QR_cleanup_and_its_audit_while_real_delete_reuses_both()
    {
        Committed(await Import(Full()));
        var pole = await Fixture.QueryAsync(db => db.Set<Pole>().IgnoreQueryFilters()
            .Where(p => p.CommuneId == Commune).Select(p => p.PoleId).SingleAsync());
        try
        {
            using var client = Client();
            using var issued = await client.PostAsJsonAsync("/api/v1/qr-codes", new { pole_id = pole });
            Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
            var before = await SideEffects();
            var result = await Preview(Delete(ImportKind.Poles, "007"));
            Assert.Equal(1, result.GetProperty("poles").GetProperty("deleted").GetInt32());
            Assert.True(await Fixture.QueryAsync(db => db.Set<QrCode>().IgnoreQueryFilters().AnyAsync(q => q.PoleId == pole)));
            Assert.Equal(before, await SideEffects());
            Committed(await Import(Delete(ImportKind.Poles, "007")));
            Assert.False(await Fixture.QueryAsync(db => db.Set<QrCode>().IgnoreQueryFilters().AnyAsync(q => q.PoleId == pole)));
            Assert.True(await Fixture.QueryAsync(db => db.Set<AuditEvent>().IgnoreQueryFilters()
                .AnyAsync(e => e.CommuneId == Commune && e.Action == AuditAction.Deleted)));
        }
        finally
        {
            await Fixture.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM qr_code WHERE commune_id = {Commune}"));
        }
    }

    [Fact]
    public async Task Preview_reports_inserts_and_leaves_no_assets_audit_or_notifications()
    {
        var before = await SideEffects();
        var result = await Preview(Full());
        Assert.False(result.GetProperty("committed").GetBoolean());
        Assert.True(result.GetProperty("dry_run").GetBoolean());
        Assert.Equal(0, result.GetProperty("total_errors").GetInt32());
        foreach (var kind in new[] { "segments", "cabinets", "feeders", "poles", "fixtures" })
            Assert.Equal(kind == "fixtures" ? 2 : 1, result.GetProperty(kind).GetProperty("inserted").GetInt32());
        Assert.Empty(await Snapshot());
        Assert.Equal(before, await SideEffects());
    }

    [Fact]
    public async Task Preview_preserves_stamps_and_reports_updates_unchanged_deletes_and_warnings()
    {
        Committed(await Import(Full()));
        var before = await Snapshot(); var effects = await SideEffects();
        var sheets = Full();
        sheets[0].Rows[0].Cells["segment_name"] = "Preview only";
        sheets[3].Rows[0].Cells["note"] = "Preview note";
        sheets[3].Rows.Add((9, Row(("external_ref", "NEAR"), ("geom_wkt", "POINT(106.49002 10.97002)"))));
        var result = await Preview(sheets);
        Assert.Equal(1, result.GetProperty("segments").GetProperty("updated").GetInt32());
        Assert.Equal(1, result.GetProperty("poles").GetProperty("updated").GetInt32());
        Assert.Equal(1, result.GetProperty("poles").GetProperty("inserted").GetInt32());
        Assert.Equal(1, result.GetProperty("feeders").GetProperty("unchanged").GetInt32());
        Assert.True(result.GetProperty("total_warnings").GetInt32() > 0);
        Assert.Equal(before, await Snapshot()); Assert.Equal(effects, await SideEffects());
        result = await Preview(Delete(ImportKind.Poles, "007"));
        Assert.Equal(1, result.GetProperty("poles").GetProperty("deleted").GetInt32());
        Assert.Equal(before, await Snapshot()); Assert.Equal(effects, await SideEffects());
    }

    [Fact]
    public async Task Deletes_run_in_reverse_order_after_new_tree_upserts_and_cascade_fittings()
    {
        Committed(await Import(Full()));
        var sheets = Full().Take(4).ToArray();
        foreach (var sheet in sheets)
        {
            var old = (string)sheet.Rows[0].Cells["external_ref"]!;
            foreach (var column in sheet.Rows[0].Cells.Keys.Where(k => k.EndsWith("external_ref", StringComparison.Ordinal)).ToArray())
                sheet.Rows[0].Cells[column] += "-NEW";
            sheet.Rows.Add((8, Row(("external_ref", old), ("action", "delete"))));
        }
        var result = await Import(sheets.Reverse().ToArray()); Committed(result);
        Assert.False(result.GetProperty("dry_run").GetBoolean());
        foreach (var kind in new[] { "segments", "cabinets", "feeders", "poles" })
        {
            Assert.Equal(1, result.GetProperty(kind).GetProperty("deleted").GetInt32());
            Assert.Equal(1, result.GetProperty(kind).GetProperty("inserted").GetInt32());
        }
        Assert.Equal(4, (await Snapshot()).Length);
        Assert.False(await Fixture.QueryAsync(db => db.Set<Fixture>().IgnoreQueryFilters().AnyAsync(f => f.CommuneId == Commune)));
    }

    [Theory]
    [InlineData(ImportKind.Segments, "TUYEN-A", "pole")]
    [InlineData(ImportKind.Cabinets, "TU-A", "feeder")]
    [InlineData(ImportKind.Feeders, "MACH-A", "pole")]
    public async Task Blocked_delete_is_a_row_error_and_rolls_back_other_changes(ImportKind kind, string reference, string blocker)
    {
        Committed(await Import(Full())); var before = await Snapshot();
        var insert = AssetWorkbookFile.Asset(ImportKind.Poles, Row(("external_ref", "ROLLBACK"), ("note", "Bridge")));
        var result = await Import(insert, Delete(kind, reference)); Rejected(result);
        Error(result, WorkbookSheets.Name(kind), 2, "external_ref", blocker);
        Assert.Equal(0, result.GetProperty("poles").GetProperty("deleted").GetInt32());
        Assert.Equal(before, await Snapshot());
    }

    [Fact]
    public async Task Pole_with_lux_reading_cannot_be_deleted_and_other_writes_roll_back()
    {
        Committed(await Import(Full()));
        await Fixture.QueryAsync(async db =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO lux_reading (client_op_id, pole_id, commune_id, measured_at, lux_value, meter_model, data_source, measured_by) SELECT {Guid.NewGuid().ToString()}, pole_id, commune_id, now(), 10, 'sync-test', 'public_imagery', {Fixture.ManagerUserId} FROM pole WHERE commune_id = {Commune}");
            return 0;
        });
        try
        {
            var before = await Snapshot();
            var update = Full()[0]; update.Rows[0].Cells["segment_name"] = "Rollback";
            var result = await Import(update, Delete(ImportKind.Poles, "007")); Rejected(result);
            Error(result, "Cột điện", 2, "external_ref", "lux_reading");
            Assert.Equal(before, await Snapshot());
        }
        finally
        {
            await Fixture.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM lux_reading WHERE commune_id = {Commune}"));
        }
    }

    [Theory]
    [InlineData(ImportKind.Segments)]
    [InlineData(ImportKind.Cabinets)]
    [InlineData(ImportKind.Feeders)]
    [InlineData(ImportKind.Poles)]
    public async Task Delete_unknown_ref_is_an_error_without_demanding_upsert_columns(ImportKind kind)
    {
        var result = await Import(Delete(kind, "MISSING")); Rejected(result);
        Error(result, WorkbookSheets.Name(kind), 2, "external_ref", "matches nothing");
        Assert.Single(result.GetProperty("rows").EnumerateArray());
        Assert.Empty(await Snapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Upsert_and_delete_same_ref_reports_the_later_row(bool deleteFirst)
    {
        var upsert = Row(("external_ref", "SAME"), ("note", "School"));
        var delete = Row(("external_ref", "SAME"), ("action", "delete"));
        var sheet = AssetWorkbookFile.Asset(ImportKind.Poles, deleteFirst ? delete : upsert, deleteFirst ? upsert : delete);
        var result = await Import(sheet); Rejected(result);
        Error(result, "Cột điện", 3, "external_ref", "row 2");
        Assert.Empty(await Snapshot());
    }

    [Fact]
    public async Task Bad_action_is_a_row_error_and_blank_or_mixed_case_upsert_is_accepted()
    {
        var sheet = AssetWorkbookFile.Asset(ImportKind.Poles, Row(("external_ref", "A"), ("note", "School"), ("action", "remove")));
        var result = await Import(sheet); Rejected(result); Error(result, "Cột điện", 2, "action", "upsert or delete");
        sheet.Rows[0].Cells["action"] = " UpSeRt "; Committed(await Import(sheet));
        sheet.Rows[0].Cells["action"] = " "; Committed(await Import(sheet));
    }

    [Fact]
    public async Task Invalid_action_with_minimal_headers_and_preview_failure_are_row_errors_with_zero_counts()
    {
        var sheet = Delete(ImportKind.Cabinets, "MISSING");
        sheet.Rows[0].Cells["action"] = "remove";
        var result = await Preview(sheet); Rejected(result);
        Assert.True(result.GetProperty("dry_run").GetBoolean());
        Error(result, "Tủ điện", 2, "action", "upsert or delete");
        Assert.Empty(await Snapshot());
    }

    [Fact]
    public async Task Delete_requires_external_ref_and_upserts_still_require_their_headers()
    {
        var sheet = Delete(ImportKind.Cabinets, "MISSING");
        sheet.Rows[0].Cells.Remove("external_ref");
        var result = await Import(sheet); Rejected(result); Error(result, "Tủ điện", 2, "external_ref", "Required");
        sheet.Rows[0].Cells["action"] = "upsert";
        result = await Import(sheet); Rejected(result); Error(result, "Tủ điện", 1, "cabinet_name, geom_wkt", "missing");
    }

    [Fact]
    public async Task Fixture_action_retains_unknown_header_rules()
    {
        var sheet = AssetWorkbookFile.Asset(ImportKind.Fixtures);
        sheet = sheet with { Columns = [.. sheet.Columns, "action"] };
        Committed(await Import(sheet));
        var fitting = Fitting("2022-03-24"); fitting["action"] = "delete";
        sheet.Rows.Add((2, fitting));
        var result = await Import(sheet); Rejected(result); Error(result, "Bóng đèn", 1, "action", "not supported");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task Nearby_warning_covers_database_and_file_neighbours_only_within_three_metres(bool sameFile, bool nearby)
    {
        var first = Row(("external_ref", "FIRST"), ("geom_wkt", "POINT(106.49 10.97)"));
        var second = Row(("external_ref", "SECOND"), ("geom_wkt", nearby ? "POINT(106.49001 10.97)" : "POINT(106.4901 10.97)"));
        if (!sameFile) Committed(await Import(AssetWorkbookFile.Asset(ImportKind.Poles, first)));
        var result = await Import(sameFile ? AssetWorkbookFile.Asset(ImportKind.Poles, first, second)
            : AssetWorkbookFile.Asset(ImportKind.Poles, second));
        Committed(result);
        Assert.Equal(nearby ? sameFile ? 2 : 1 : 0, result.GetProperty("total_warnings").GetInt32());
        if (nearby)
        {
            ErrorWarning(result, "FIRST");
            Assert.All(result.GetProperty("warnings").EnumerateArray(), w => Assert.Equal("pole_lat", w.GetProperty("column").GetString()));
        }
    }

    [Fact]
    public async Task Own_ref_other_commune_and_poles_without_positions_do_not_warn()
    {
        var sheet = AssetWorkbookFile.Asset(ImportKind.Poles, Row(("external_ref", "A"), ("geom_wkt", "POINT(106.49 10.97)")),
            Row(("external_ref", "NO-GPS"), ("note", "School")));
        Committed(await Import(sheet));
        using (var response = await Upload(AssetWorkbookFile.Create(sheet), commune: OtherCommune, scope: [OtherCommune]))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await Import(sheet); Committed(result);
        Assert.Equal(0, result.GetProperty("total_warnings").GetInt32());
    }

    [Fact]
    public async Task Nearby_warnings_are_capped_but_total_is_real_across_batches()
    {
        var sheet = AssetWorkbookFile.Asset(ImportKind.Poles,
            Enumerable.Range(0, 105).Select(i => Row(("external_ref", "NEAR-" + i), ("geom_wkt", "POINT(106.49 10.97)"))).ToArray());
        var result = await Preview(sheet);
        Assert.Equal(105, result.GetProperty("total_warnings").GetInt32());
        Assert.Equal(100, result.GetProperty("warnings").GetArrayLength());
        Assert.Empty(await Snapshot());
    }

    private static void ErrorWarning(JsonElement result, string reference)
        => Assert.Contains(result.GetProperty("warnings").EnumerateArray(), w => w.GetProperty("message").GetString()!.Contains(reference, StringComparison.Ordinal));
}
