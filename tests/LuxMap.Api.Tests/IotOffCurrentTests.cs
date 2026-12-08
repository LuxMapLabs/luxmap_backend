using System.Net.Http.Json;
using System.Text.Json;
using LuxMap.Modules.IOT;
using LuxMap.Modules.IOT.Jobs;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Api.Tests;

public sealed class OffElectricalRuleTests
{
    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(1, 10, null)]
    [InlineData(0, 10.01, "current_ma")]
    [InlineData(1.01, 0, "voltage")]
    [InlineData(5, 65, "current_ma")]
    public void One_off_sample_has_strict_or_thresholds(double voltage, double current, string? metric)
    {
        var (window, alerts) = ElectricalWindowEvaluator.EvaluateOff(new(DateTime.UtcNow, "OFF", voltage, current, voltage * current));
        Assert.Equal(1, window.Samples);
        Assert.Equal(1, window.RequiredSamples);
        if (metric is null) Assert.Empty(alerts);
        else
        {
            var alert = Assert.Single(alerts);
            Assert.Equal("current_when_off", alert.Code);
            Assert.Equal(metric, alert.Metric);
            Assert.Equal(metric == "voltage" ? "V" : "mA", alert.Unit);
            Assert.Equal(metric == "voltage" ? 1 : 10, alert.Limit);
            Assert.Equal(0, alert.Reference);
            Assert.Null(alert.DeviationPercent);
        }
    }

    [Fact]
    public void Missing_invalid_or_on_sample_is_not_an_off_assessment()
    {
        foreach (var sample in new IotMeasurement?[] { null, new(DateTime.UtcNow, "ON", 5, 100, 500), new(DateTime.UtcNow, "OFF", double.NaN, 100, 500) })
        {
            var result = ElectricalWindowEvaluator.EvaluateOff(sample);
            Assert.Equal("insufficient_samples", result.Window.Status);
            Assert.Empty(result.Anomalies);
        }
    }

    [Fact]
    public void Off_evidence_uses_measurement_identity_and_no_hardware_debounce()
    {
        var now = DateTime.UtcNow;
        var result = new IotDiagnosticResult("n", "f", "anomaly", new(now, "OFF", 5, 0, 0), [new("current_when_off")]) {
            MeasuredAt = now, MeasurementKey = "s/1", MeasurementSequence = 1, ElectricalStatus = "fresh", ConnectionStatus = "online",
            ElectricalWindow = new("evaluated", 1, 1, 5, 0, 0),
        };
        Assert.True(IotDiagnosticRules.TryObservation(result, "current_when_off", new(), now, out var key));
        Assert.Equal("s/1", key);
        var evidence = new DiagnosticCodeEvidence();
        evidence.Observe(key, true, 1, now, "current_when_off");
        Assert.True(evidence.Ready("current_when_off", now));
        Assert.Equal(FaultType.CurrentAnomaly, IotDiagnosticRules.TypeOf("current_when_off"));
        Assert.Equal(FeederHealthState.Incident, FeederHealthClassifier.Classify(result));
        Assert.False(IotDiagnosticRules.TryObservation(result with { ElectricalWindow = new("insufficient_samples", 0, 1, null, null, null) }, "current_when_off", new(), now, out _));
        Assert.False(IotDiagnosticRules.TryObservation(result with { MeasuredAt = now.AddMinutes(-5) }, "current_when_off", new(), now, out _));
    }
}

public sealed partial class IotDiagnosticsTests
{
    [Fact]
    public Task Off_voltage_or_current_is_reported_from_one_live_sample_but_not_replay_or_sensor_failure()
    {
        var bridge = new ReportedPowerBridge();
        return WithSharedCabinetAsync(async (client, rig, services, sourceAdmin) =>
        {
            using var source = await sourceAdmin.PutAsJsonAsync($"/api/v1/iot/nodes/{rig.First}", SourceBody(rig));
            source.EnsureSuccessStatusCode();
            var path = $"/api/v1/iot/feeders/{rig.Feeder}/diagnostics";
            foreach (var (voltage, current, metric) in new[] { (0d, 11d, "current_ma"), (5d, 0d, "voltage"), (5d, 65d, "current_ma") })
            {
                bridge.DiagnosticDevice = DiagnosticTelemetry([current], voltage, "OFF");
                var result = await client.GetFromJsonAsync<JsonElement>(path);
                Assert.Equal("anomaly", result.GetProperty("status").GetString());
                var anomaly = Assert.Single(result.GetProperty("anomalies").EnumerateArray());
                Assert.Equal("current_when_off", anomaly.GetProperty("code").GetString());
                Assert.Equal(metric, anomaly.GetProperty("metric").GetString());
                Assert.Equal(1, result.GetProperty("electrical_window").GetProperty("required_samples").GetInt32());
            }
            bridge.DiagnosticDevice = DiagnosticTelemetry([10d], 1, "OFF");
            var healthy = await client.GetFromJsonAsync<JsonElement>(path);
            Assert.Empty(healthy.GetProperty("anomalies").EnumerateArray());
            bridge.DiagnosticDevice = DiagnosticTelemetry([65d], 5, "OFF", backfillSequence: 1);
            var replay = await client.GetFromJsonAsync<JsonElement>(path);
            Assert.Empty(replay.GetProperty("anomalies").EnumerateArray());
            Assert.Equal("insufficient_samples", replay.GetProperty("status").GetString());
            bridge.DiagnosticDevice = DiagnosticTelemetry([65d], 5, "OFF", staleDelivery: true);
            var stale = await client.GetFromJsonAsync<JsonElement>(path);
            Assert.DoesNotContain(stale.GetProperty("anomalies").EnumerateArray(), a => a.GetProperty("code").GetString() == "current_when_off");
            var failed = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(DiagnosticTelemetry([65d], 5, "OFF")))!;
            failed["sensorHealth"] = JsonSerializer.SerializeToNode(new { receivedAt = DateTimeOffset.UtcNow,
                data = new { deviceId = "probe", sessionId = "health", sequenceNumber = 1, firmwareVersion = "off-test",
                    codes = new[] { "ina226_unavailable" } } });
            bridge.DiagnosticDevice = failed;
            var failure = await client.GetFromJsonAsync<JsonElement>(path);
            Assert.Contains(failure.GetProperty("anomalies").EnumerateArray(), a => a.GetProperty("code").GetString() == "ina226_unavailable");
            Assert.DoesNotContain(failure.GetProperty("anomalies").EnumerateArray(), a => a.GetProperty("code").GetString() == "current_when_off");
        }, bridge);
    }
}
