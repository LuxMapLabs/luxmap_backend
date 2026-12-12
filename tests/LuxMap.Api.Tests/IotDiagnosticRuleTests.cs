using LuxMap.Modules.IOT;
using LuxMap.Modules.IOT.Jobs;
using LuxMap.Shared.Contracts.Enums;

namespace LuxMap.Api.Tests;

public sealed class IotDiagnosticRuleTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Voltage_alerts_require_five_samples(int count)
    {
        var profile = new NodeProfile { NominalVoltage = 5, NominalCurrentMa = 100 };
        var samples = Enumerable.Range(0, count).Select(_ => new IotMeasurement(DateTime.UtcNow, "ON", 0, 0, 0)).ToArray();
        var (window, anomalies) = ElectricalWindowEvaluator.Evaluate(samples, profile);
        Assert.Equal("insufficient_samples", window.Status);
        Assert.Equal(count, window.Samples);
        Assert.Equal(5, window.RequiredSamples);
        Assert.Null(window.VoltageAvg);
        Assert.False(window.CurrentEvaluationAvailable);
        Assert.Empty(anomalies);
    }

    [Fact]
    public void Current_uses_four_newest_measurements_and_voltage_still_uses_five()
    {
        var now = DateTime.UtcNow;
        var samples = new[] {
            new IotMeasurement(now, "ON", 5, 90, 450), new(now, "ON", 5, 90, 450),
            new(now, "ON", 5, 90, 450), new(now, "ON", 5, 90, 450), new(now, "ON", 4, 200, 800),
        };
        var (window, anomalies) = ElectricalWindowEvaluator.Evaluate(samples,
            new NodeProfile { NominalVoltage = 5, NominalCurrentMa = 100, VoltageTolerancePercent = 10 });
        Assert.Equal(90, window.CurrentMaAvg);
        Assert.Equal(4.8, window.VoltageAvg);
        Assert.True(window.CurrentEvaluationAvailable);
        Assert.Equal("current_drop", Assert.Single(anomalies).Code);
    }
    [Fact]
    public void Stale_electricity_with_fresh_contact_is_not_a_node_offline_fault()
    {
        var now = DateTime.UtcNow;
        var result = new IotDiagnosticResult("NODE-test", "FDR-test", "stale",
            new(now.AddMinutes(-5), "ON", 5, 100, 500), [new("telemetry_stale")])
        {
            ConnectionStatus = "online", ElectricalStatus = "stale",
            LastSeenAt = now, LastCommandAckAt = now, MeasurementKey = "s/1",
        };
        Assert.True(IotDiagnosticRules.IsActive(result, "telemetry_stale"));
        Assert.Equal(FaultType.IotHardwareFault, IotDiagnosticRules.TypeOf("telemetry_stale"));
        Assert.True(IotDiagnosticRules.TryObservation(result, "telemetry_stale", new(), now, out _));
        var offline = result with { ConnectionStatus = "offline", LastSeenAt = now.AddMinutes(-5) };
        Assert.True(IotDiagnosticRules.IsActive(offline, "telemetry_stale"));
        Assert.True(IotDiagnosticRules.TryObservation(offline, "telemetry_stale", new(), now, out _));
        Assert.False(IotDiagnosticRules.TryObservation(result with { LastSeenAt = now.AddMinutes(1) },
            "telemetry_stale", new(), now, out _));
    }

    [Fact]
    public void Hardware_is_ready_on_first_observation_and_retries_are_ignored()
    {
        var state = new DiagnosticCodeEvidence();
        var now = new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(state.Observe("session/1", true, null, now, "ina226_unavailable"));
        Assert.False(state.Observe("session/1", true, null, now.AddMinutes(6), "ina226_unavailable"));
        Assert.True(state.Ready("ina226_unavailable", now.AddMinutes(4)));
        Assert.True(state.Observe("session/2", true, null, now.AddMinutes(6), "ina226_unavailable"));
        Assert.True(state.Ready("ina226_unavailable", now.AddMinutes(6)));
    }

    [Theory]
    [InlineData(95, 95, false)]
    [InlineData(95, 94.9, true)]
    [InlineData(86.6, 86.6, true)]
    [InlineData(110, 110, false)]
    public void Mean_four_current_has_a_strict_five_percent_threshold(double first, double second, bool alert)
    {
        var now = DateTime.UtcNow;
        var profile = new NodeProfile { NominalVoltage = 5, NominalCurrentMa = 100, VoltageTolerancePercent = 10 };
        var (window, anomalies) = ElectricalWindowEvaluator.Evaluate(
            [new(now, "ON", 5, first, first * 5), new(now, "ON", 5, first, first * 5),
                new(now, "ON", 5, first, first * 5), new(now, "ON", 5, second, second * 5)], profile);
        Assert.Equal("insufficient_samples", window.Status);
        Assert.Equal(5, window.RequiredSamples);
        Assert.True(window.CurrentEvaluationAvailable);
        Assert.Equal((3 * first + second) / 4, window.CurrentMaAvg);
        Assert.Null(window.VoltageAvg);
        Assert.Equal(alert, anomalies.Any(a => a.Code == "current_drop"));
        if (alert) Assert.Equal(5, Assert.Single(anomalies).Limit);
    }

    [Fact]
    public void Voltage_uses_five_sample_mean_and_suppresses_current_drop_during_bad_supply()
    {
        var now = DateTime.UtcNow;
        var profile = new NodeProfile { NominalVoltage = 5, NominalCurrentMa = 100, VoltageTolerancePercent = 10 };
        IotMeasurement Sample(double v, double i = 0) => new(now, "ON", v, i, v * i);
        var missing = ElectricalWindowEvaluator.Evaluate([Sample(0)], profile);
        Assert.Equal("insufficient_samples", missing.Window.Status);
        Assert.Empty(missing.Anomalies);
        var loss = ElectricalWindowEvaluator.Evaluate([Sample(0.04), Sample(0.06), Sample(0.05), Sample(0.05), Sample(0.05)], profile);
        Assert.Equal("voltage_loss", Assert.Single(loss.Anomalies).Code);
        var deviation = ElectricalWindowEvaluator.Evaluate([Sample(4), Sample(4.4), Sample(4.2), Sample(4.2), Sample(4.2)], profile);
        Assert.Equal("voltage_deviation", Assert.Single(deviation.Anomalies).Code);
        Assert.Equal(4.2, deviation.Window.VoltageAvg);
        var mixed = ElectricalWindowEvaluator.Evaluate([Sample(4), Sample(6), Sample(5), Sample(5), Sample(5)], profile);
        Assert.Empty(mixed.Anomalies); // Mean 5 V, but neither individual voltage proves a valid load.
    }

    [Theory]
    [InlineData("current_drop")]
    [InlineData("voltage_loss")]
    [InlineData("voltage_deviation")]
    public void Valid_electrical_window_can_raise_a_fault_without_old_debounce(string code)
    {
        var evidence = new DiagnosticCodeEvidence();
        var now = DateTime.UtcNow;
        evidence.Observe("s/2", true, 2, now, code);
        Assert.True(evidence.Ready(code, now));
    }

    [Fact]
    public void Replay_cannot_prove_an_active_electrical_fault_or_recovery()
    {
        var now = DateTime.UtcNow;
        var reading = new IotDiagnosticResult("NODE-1", "FDR-1", "anomaly",
            new(now, "ON", 0, 0, 0), [new("voltage_loss")])
        {
            MeasuredAt = now.AddHours(-1), MeasurementKey = "s/1",
        };
        Assert.False(IotDiagnosticRules.TryObservation(reading, "voltage_loss", new(), now, out _));
        Assert.Equal(FaultType.IotHardwareFault, IotDiagnosticRules.TypeOf("bh1750_unavailable"));
    }

    [Theory]
    [InlineData("current_drop")]
    [InlineData("voltage_loss")]
    [InlineData("voltage_deviation")]
    public void Missing_samples_are_not_evidence_of_electrical_recovery(string code)
    {
        var now = DateTime.UtcNow;
        var result = new IotDiagnosticResult("NODE-test", "FDR-test", "insufficient_samples",
            new(now, "ON", 5, 100, 500), []) {
            MeasuredAt = now, MeasurementKey = "session/2750", MeasurementSequence = 2750,
            ConnectionStatus = "online", ElectricalStatus = "fresh",
            ElectricalWindow = new("insufficient_samples", 4, 5, null, null, null),
        };
        Assert.False(IotDiagnosticRules.TryObservation(result, code, new(), now, out _));
        var evidence = new DiagnosticCodeEvidence();
        evidence.Observe("session/2740", true, 2740, now, code);
        Assert.Null(evidence.HealthySince);
    }
}
