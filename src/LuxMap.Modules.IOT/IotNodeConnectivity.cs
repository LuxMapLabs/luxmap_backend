using System.Collections.Concurrent;
using LuxMap.Shared.Http;

namespace LuxMap.Modules.IOT;

public sealed partial class IotDiagnosticsService
{
    private sealed record NodeContact(string Status, string ElectricalStatus, DateTime? LastSeenAt, DateTime? LastCommandAckAt);

    private Func<Uri, string, CancellationToken, Task<string>> GatewayStatusProbe()
    {
        var checks = new ConcurrentDictionary<(Uri, string), Lazy<Task<string>>>();
        return (uri, id, ct) => checks.GetOrAdd((uri, id),
            key => new Lazy<Task<string>>(() => ServerStatusAsync(key.Item1, key.Item2, ct))).Value;
    }

    private async Task<(PrototypeDevice? Device, bool GatewayOffline)> ReadNodeConnectionAsync(
        Uri uri, string serverId, string deviceId, CancellationToken ct,
        Func<Uri, string, CancellationToken, Task<string>>? readGatewayStatus = null)
    {
        var gateway = (readGatewayStatus ?? ServerStatusAsync)(uri, serverId, ct);
        var device = ReadDeviceAsync(uri, deviceId, ct);
        try
        {
            await Task.WhenAll(gateway, device);
            return (await device, await gateway == "offline");
        }
        catch (LuxMapException ex) when (gateway.IsCompletedSuccessfully && gateway.Result == "offline" &&
            ex.Code == "IOT_SOURCE_UNAVAILABLE")
        {
            return (null, true);
        }
    }

    private static NodeContact ContactOf(PrototypeDevice? device, IotMeasurement? measurement,
        NodeProfile profile, DateTimeOffset now, bool gatewayOffline = false)
    {
        static DateTimeOffset? Max(IEnumerable<DateTimeOffset?> times) =>
            times.Where(time => time.HasValue).Max();
        bool Received(DateTimeOffset? time) => time is { } value && value != default && value <= now;
        bool Fresh(DateTimeOffset? time) => Received(time) && now - time!.Value <= TimeSpan.FromSeconds(profile.MaxSilenceSeconds);
        var ack = device?.LastCommandAck;
        var oldAck = ack?.Data?.LampCommand is "ON" or "OFF" ? ack.ReceivedAt : (DateTimeOffset?)null;
        var ackAt = Max(new[] { device?.LastCommandAckAt, oldAck }.Where(Received));
        var health = device?.SensorHealth is { } report && report.Data?.IsValidFor(profile.DeviceId) == true
            ? report.ReceivedAt : (DateTimeOffset?)null;
        var seen = Max(new DateTimeOffset?[]
        {
            device?.LastSeenAt, ackAt, health,
            measurement is { } sample ? new DateTimeOffset(sample.ReceivedAt) : null,
        }.Where(Received));
        var measuredAt = MeasuredAt(device?.LatestTelemetry?.Data?.Timestamp);
        // Old Bridge records without RTC use the receipt time. A malformed/future RTC
        // must not make an electrical reading fresh.
        var hasRtc = !string.IsNullOrWhiteSpace(device?.LatestTelemetry?.Data?.Timestamp);
        var electrical = measurement is null ? "no_data"
            : Fresh(new DateTimeOffset(measurement.ReceivedAt)) &&
              (hasRtc ? Fresh(measuredAt) : true) ? "fresh" : "stale";
        var status = gatewayOffline ? "offline" : seen is null ? "no_data" : Fresh(seen) ? "online" : "offline";
        return new(status,
            electrical, seen?.UtcDateTime, ackAt?.UtcDateTime);
    }
}
