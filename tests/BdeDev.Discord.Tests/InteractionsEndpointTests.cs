using System.Net;

namespace BdeDev.Discord.Tests;

public sealed class InteractionsEndpointTests
{
    private const int WarningSeverity = 13;
    private const string Endpoint = "https://seeded-endpoint.example/interactions";
    private const string RecordPath = "/applications/@me";

    [Fact]
    public async Task AnEndpointThatTakesTheInteractionsIsOneWarningThatNeverShowsItsAddress()
    {
        using var discord = new FakeDiscord { InteractionsEndpointUrl = Endpoint };
        await using var host = await StartAsync(discord);
        Assert.True(await OtlpReceiver.WaitForAsync(() => Warnings(host).Any(), FakeDiscord.Patience), "Nothing said that the interactions go elsewhere.");
        Assert.True(await OtlpReceiver.WaitForAsync(() => IsReady(host), FakeDiscord.Patience), "The bot is not ready, though its session is sound.");

        discord.DropGateway();
        await discord.WaitUntilConnectedAsync();
        await host.StopAndFlushAsync();

        var warning = Assert.Single(Warnings(host));
        Assert.Contains("will receive no commands or clicks", warning.Body, StringComparison.Ordinal);
        Assert.Contains("General Information page", warning.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(TelemetryText.Of(host), text => text.Contains("seeded-endpoint", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task AnApplicationWithNoEndpointIsReadOnceAndWarnsOfNothing(string? endpoint)
    {
        using var discord = new FakeDiscord { InteractionsEndpointUrl = endpoint };
        await using var host = await StartAsync(discord);

        await discord.RequestAsync(request => string.Equals(request.Path, RecordPath, StringComparison.Ordinal));
        await host.StopAndFlushAsync();

        Assert.Single(discord.Requests, request => string.Equals(request.Path, RecordPath, StringComparison.Ordinal));
        Assert.Empty(Warnings(host));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ARecordThatCannotBeReadChangesNothing(HttpStatusCode refusal)
    {
        using var discord = new FakeDiscord { InteractionsEndpointUrl = Endpoint };
        discord.RefuseApplicationRecord(refusal);
        await using var host = await StartAsync(discord);
        Assert.True(await OtlpReceiver.WaitForAsync(() => host.Telemetry.Logs.Any(log => log.Body.Contains("own record could not be read", StringComparison.Ordinal)), FakeDiscord.Patience), "The unread record was not noted.");

        var answer = await discord.AnswerToAsync(await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.Equal("done", answer.Text);
        Assert.False(host.Stopping);
        await host.StopAndFlushAsync();
        Assert.DoesNotContain(host.Telemetry.Logs, log => log.SeverityNumber >= WarningSeverity);
    }

    private static Task<DiscordHost> StartAsync(FakeDiscord discord) => InteractionScenario.StartAsync(
        discord,
        interaction => interaction.SendResponseAsync(NetCord.Rest.InteractionCallback.Message("done")),
        logLevel: "Trace");

    private static bool IsReady(DiscordHost host) =>
        host.Telemetry.MetricPoints.LastOrDefault(point => string.Equals(point.Name, "discord.gateway.connected", StringComparison.Ordinal))?.Value > 0;

    private static IEnumerable<OtlpPayload.LogRecord> Warnings(DiscordHost host) =>
        host.Telemetry.Logs.Where(log => log.SeverityNumber == WarningSeverity && log.Category.EndsWith("InteractionsEndpointCheck", StringComparison.Ordinal));
}
