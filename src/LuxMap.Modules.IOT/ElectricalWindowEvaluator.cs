namespace LuxMap.Modules.IOT;

public sealed record ElectricalWindowAssessment(
    string Status, int Samples, int RequiredSamples,
    double? VoltageAvg, double? CurrentMaAvg, double? PowerMwAvg)
{
    public bool CurrentEvaluationAvailable { get; init; }
}

internal static class ElectricalWindowEvaluator
{
    internal const int WindowSize = 5;
    internal const int CurrentWindowSize = 4;
    internal const int OffWindowSize = 4;
    internal const double CurrentDropLimit = 5;
    internal const double VoltageLossLimit = 0.1;
    internal const string Version = "electrical-current4-voltage5-off4-v5";

    internal static (ElectricalWindowAssessment Window, IReadOnlyList<IotAnomaly> Anomalies)
        EvaluateOff(IReadOnlyList<IotMeasurement> samples)
    {
        if (samples.Count < OffWindowSize)
            return (new("insufficient_samples", samples.Count, OffWindowSize, null, null, null), []);

        var current = samples.Average(sample => sample.CurrentMa);
        var voltage = samples.Average(sample => sample.Voltage);
        var power = samples.Average(sample => sample.PowerMw);
        IotAnomaly[] anomalies = current > 10
            ? [new("current_when_off", current, 0, null, 10) { Metric = "current_ma", Unit = "mA" }]
            : voltage > 1
                ? [new("current_when_off", voltage, 0, null, 1) { Metric = "voltage", Unit = "V" }] : [];
        return (new("evaluated", OffWindowSize, OffWindowSize, voltage, current, power) {
            CurrentEvaluationAvailable = true,
        }, anomalies);
    }

    internal static bool ValidCurrentVoltage(double voltage, NodeProfile profile) =>
        double.IsFinite(voltage) && voltage > VoltageLossLimit &&
        Math.Abs(voltage - profile.NominalVoltage) <= profile.NominalVoltage * profile.VoltageTolerancePercent / 100;

    internal static (ElectricalWindowAssessment Window, IReadOnlyList<IotAnomaly> Anomalies)
        Evaluate(IReadOnlyList<IotMeasurement> samples, NodeProfile profile)
    {
        // The service supplies distinct live ON measurements, newest first.
        var currentSamples = samples.Take(CurrentWindowSize).ToArray();
        double? current = currentSamples.Length == CurrentWindowSize ? currentSamples.Average(s => s.CurrentMa) : null;
        var currentAvailable = current.HasValue && currentSamples.All(s => ValidCurrentVoltage(s.Voltage, profile));
        var anomalies = new List<IotAnomaly>();
        if (currentAvailable && current is double currentMa && currentMa < profile.NominalCurrentMa * 0.95)
            anomalies.Add(new("current_drop", currentMa, profile.NominalCurrentMa,
                Math.Round((currentMa - profile.NominalCurrentMa) / profile.NominalCurrentMa * 100, 2), CurrentDropLimit));

        if (samples.Count != WindowSize)
            return (new("insufficient_samples", samples.Count, WindowSize, null, current, null) {
                CurrentEvaluationAvailable = currentAvailable,
            }, anomalies);

        var voltage = samples.Average(s => s.Voltage);
        var power = samples.Average(s => s.PowerMw);
        if (Math.Abs(voltage) <= VoltageLossLimit)
            anomalies.Add(new("voltage_loss", voltage, null, null, VoltageLossLimit));
        else
        {
            var voltageDeviation = (voltage - profile.NominalVoltage) / profile.NominalVoltage * 100;
            if (Math.Abs(voltage - profile.NominalVoltage) > profile.NominalVoltage * profile.VoltageTolerancePercent / 100)
                anomalies.Add(new("voltage_deviation", voltage, profile.NominalVoltage,
                    Math.Round(voltageDeviation, 2), profile.VoltageTolerancePercent));
        }
        return (new("evaluated", WindowSize, WindowSize, voltage, current, power) {
            CurrentEvaluationAvailable = currentAvailable,
        }, anomalies);
    }
}
