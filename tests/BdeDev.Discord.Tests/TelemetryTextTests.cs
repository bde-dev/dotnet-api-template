using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BdeDev.Discord.Tests;

public sealed class TelemetryTextTests
{
    private const string Service = "seeded-service-name";
    private const string Category = "Seeded.Category";

    [Fact]
    public async Task TheTextALeakCheckReadsHoldsEveryResourceAndLogCategory()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, _ => { }, new Dictionary<string, string?>(StringComparer.Ordinal) { ["OTEL_SERVICE_NAME"] = Service });
        await discord.WaitUntilConnectedAsync();
        Assert.True(await OtlpReceiver.WaitForAsync(() => host.Telemetry.MetricPoints.Count > 0, FakeDiscord.Patience));
        host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(Category).Log(LogLevel.Information, default, "a line", exception: null, static (line, _) => line);
        await host.StopAndFlushAsync();

        var text = TelemetryText.Of(host);

        Assert.Contains(Category, text, StringComparer.Ordinal);
        Assert.Equal(
            host.Telemetry.Spans.Count + host.Telemetry.Logs.Count + host.Telemetry.MetricPoints.Count,
            text.Count(part => string.Equals(part, Service, StringComparison.Ordinal)));
    }
}
