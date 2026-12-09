using LuxMap.Modules.IOT;

namespace LuxMap.Api.Tests;

public sealed class IotFeederWindowTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 7, 0, 0, TimeSpan.Zero);

    private static FeederTelemetryBinding Window(string node, int from, int? until, string device = "NODE-001") =>
        new(node, "default", device, T0.AddMinutes(from), until is { } end ? T0.AddMinutes(end) : null);

    [Fact]
    public void Back_to_back_windows_of_one_node_and_device_reach_the_bridge_as_one()
    {
        var merged = IotDiagnosticsService.Contiguous([
            Window("NODE-035", 20, null), Window("NODE-035", 0, 10), Window("NODE-035", 10, 20),
            Window("NODE-034", 30, 40), Window("NODE-034", 41, 50),
            Window("NODE-033", 0, 10), Window("NODE-033", 10, 20, device: "NODE-002"),
        ]);

        Assert.Equal([
            Window("NODE-033", 0, 10), Window("NODE-033", 10, 20, device: "NODE-002"),
            Window("NODE-034", 30, 40), Window("NODE-034", 41, 50),
            Window("NODE-035", 0, null),
        ], merged);
    }
}
