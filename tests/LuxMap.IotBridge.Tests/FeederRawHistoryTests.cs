using System.Globalization;

namespace LuxMap.IotBridge.Tests;

public sealed class FeederRawHistoryTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "luxmap-raw-history-" + Guid.NewGuid().ToString("N"));
    private readonly DateTimeOffset start = DateTimeOffset.Parse("2026-11-25T07:00:00Z", CultureInfo.InvariantCulture);
    private readonly TelemetryArchive archive;
    public FeederRawHistoryTests() { Directory.CreateDirectory(directory); archive = new(directory, []); }
    private FeederTelemetryWindow Window() => new("NODE-test", "server", "probe", start.AddDays(-1), null);
    private TelemetryReading Sample(int second, int receipt, string? type) => new(new("probe", "MANUAL", "ON",
        10, 5, 90 + second, 450 + second * 5, start.AddSeconds(second).ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-ddTHH:mm:ss"),
        "session", second + 1, ReceptionType: type), start.AddSeconds(receipt));

    [Fact]
    public void Raw_history_keeps_each_second_and_filters_before_pagination_in_both_time_bases()
    {
        for (var second = 0; second < 32; second++) archive.Save("probe", Sample(second, 100 - second, second % 2 == 0 ? "live" : "backfill"));
        var measured = archive.ReadFeederHistory([Window()], 0, 2, true);
        Assert.Equal(32, measured.Total);
        Assert.Equal(32L, measured.Items[0].Reading.Data.SequenceNumber);
        Assert.Equal(31L, measured.Items[1].Reading.Data.SequenceNumber);
        var received = archive.ReadFeederHistory([Window()], 0, 2, false);
        Assert.Equal(1L, received.Items[0].Reading.Data.SequenceNumber);
        Assert.Equal("live", received.Items[0].Reading.Data.ReceptionType);
        var subset = archive.ReadFeederHistory([Window()], 1, 1, true, start.AddSeconds(2), start.AddSeconds(5));
        Assert.Equal(3, subset.Total);
        Assert.Equal(4L, Assert.Single(subset.Items).Reading.Data.SequenceNumber);
        var receiptSubset = archive.ReadFeederHistory([Window()], 0, 20, false, start.AddSeconds(99), start.AddSeconds(101));
        Assert.Equal(2, receiptSubset.Total);
        Assert.Empty(archive.ReadFeederHistory([Window()], 32, 20, true).Items);
    }

    [Fact]
    public void Duplicate_replay_keeps_original_receipt_type_and_time_across_restart()
    {
        var first = Sample(0, 1, "live");
        archive.Save("probe", first);
        var duplicate = first with { Data = first.Data with { ReceptionType = "backfill" }, ReceivedAt = start.AddHours(1) };
        Assert.Equal(first, archive.Save("probe", duplicate));
        var reopened = new TelemetryArchive(directory, []);
        var row = Assert.Single(reopened.ReadFeederHistory([Window()], 0, 20, false).Items);
        Assert.Equal(first, row.Reading);
        Assert.Equal(1, reopened.ReadFeederHistory([Window()], 0, 20, false).Total);
    }

    [Fact]
    public void Legacy_type_stays_null_and_invalid_type_is_rejected()
    {
        var legacy = Sample(0, 0, null);
        Assert.Null(DeviceRules.ValidateTelemetry("probe", legacy.Data));
        archive.Save("probe", legacy);
        Assert.Null(Assert.Single(archive.ReadFeederHistory([Window()], 0, 20, true).Items).Reading.Data.ReceptionType);
        Assert.NotNull(DeviceRules.ValidateTelemetry("probe", legacy.Data with { ReceptionType = "guessed" }));
    }

    [Fact]
    public void Each_window_keeps_its_own_samples_and_node_and_missing_rtc_falls_back_to_receipt()
    {
        void Save(string device, int? second, int receipt, long sequence) => archive.Save(device, new(new(device, "MANUAL", "ON",
            10, 5, 90, 450, second is { } s ? start.AddSeconds(s).ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-ddTHH:mm:ss") : null,
            "session", sequence), start.AddSeconds(receipt)));
        Save("probe", -5, -5, 1); Save("probe", 3, 3, 2); Save("probe", 12, 12, 3);
        Save("probe", null, 5, 4); Save("probe", null, -20, 5); Save("other", 4, 4, 1);
        FeederTelemetryWindow[] windows = [new("NODE-a", "server", "probe", start, start.AddSeconds(10)),
            new("NODE-b", "server", "probe", start.AddSeconds(10), null)];

        var page = archive.ReadFeederHistory(windows, 0, 20, true);

        Assert.Equal(3, page.Total);
        Assert.Equal([(3L, "NODE-b", true), (2L, "NODE-a", false), (4L, "NODE-a", false)],
            page.Items.Select(item => (item.Reading.Data.SequenceNumber!.Value, item.NodeId, item.Active)));
    }

    [Fact]
    public void Every_window_branch_is_an_index_range_on_the_device_samples()
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(directory, "telemetry.sqlite"));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + TelemetryArchive.FeederReadingsSql + "SELECT count(*) FROM readings;";
        command.Parameters.AddWithValue("$bounds", "[]");
        var plan = new List<string>();
        using (var reader = command.ExecuteReader()) while (reader.Read()) plan.Add(reader.GetString(3));

        // One branch per closed, open and RTC-less window read; a SCAN of telemetry would cost every sample once per window.
        Assert.DoesNotContain(plan, step => step.StartsWith("SCAN t", StringComparison.Ordinal));
        Assert.Equal(3, plan.Count(step => step.StartsWith("SEARCH t USING INDEX telemetry_device_measured_at", StringComparison.Ordinal)));
        Assert.Contains(plan, step => step.Contains("<expr>>? AND <expr><?", StringComparison.Ordinal));
    }

    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}
