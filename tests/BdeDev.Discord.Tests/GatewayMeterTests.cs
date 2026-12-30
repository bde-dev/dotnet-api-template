namespace BdeDev.Discord.Tests;

public sealed class GatewayMeterTests
{
    private static readonly string[] _tagsNetCordSets = ["op", "event", "entity", "shard_id"];

    [Fact]
    public async Task GatewayLatencyAndTheMessageCountersArriveUnderTheServicesName()
    {
        using var discord = new FakeDiscord { HeartbeatInterval = TimeSpan.FromMilliseconds(100) };
        await using var host = await DiscordHost.StartAsync(discord, _ => { });

        var arrived = await OtlpReceiver.WaitForAsync(
            () => Points(host, "gateway.sent.messages", "Heartbeat").Any()
                && Points(host, "gateway.received.messages", "HeartbeatACK").Any()
                && Points(host, "gateway.latency").Any(latency => latency.Value > 1),
            FakeDiscord.Patience);

        Assert.True(arrived, $"Metrics that arrived: {string.Join(", ", host.Telemetry.MetricNames.Distinct(StringComparer.Ordinal))}");
        Assert.All(
            host.Telemetry.MetricPoints.Where(point => point.Name.StartsWith("gateway.", StringComparison.Ordinal)),
            point =>
            {
                Assert.Equal(DiscordHost.ServiceName, point.Resource["service.name"]);
                Assert.All(point.Attributes.Keys, key => Assert.Contains(key, _tagsNetCordSets, StringComparer.Ordinal));
            });
    }

    private static IEnumerable<OtlpPayload.MetricPoint> Points(DiscordHost host, string name, string? operation = null) =>
        host.Telemetry.MetricPoints.Where(point => string.Equals(point.Name, name, StringComparison.Ordinal)
            && (operation is null || string.Equals(point.Attributes["op"], operation, StringComparison.Ordinal)));
}
