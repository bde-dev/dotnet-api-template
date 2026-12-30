using System.Net;

namespace BdeDev.Discord.Tests;

public sealed class InvalidTokenTests
{
    private const string Secret = "seeded-secret-part";
    private const int ReadinessProbes = 3;

    private static readonly TimeSpan _longerThanAReadinessResultIsShared = TimeSpan.FromMilliseconds(1100);
    private static readonly TimeSpan _longEnoughForNetCordsImmediateReconnect = TimeSpan.FromSeconds(1);

    [Theory]
    [InlineData($"not-a-token-{Secret}")]
    [InlineData($"{{id}}.offline.{Secret}\n")]
    [InlineData($"Bearer {{id}}.offline.{Secret}")]
    [InlineData($"Unknown {Secret}")]
    public async Task AMalformedTokenIsOneErrorAndNothingIsSentToDiscord(string shape)
    {
        var token = shape.Replace("{id}", FakeDiscord.BotToken.Split('.')[0], StringComparison.Ordinal);
        using var discord = new FakeDiscord();
        await using var host = await StartAsync(discord, token, CommandRegistration.Guild);

        await AssertOneClearFailureAsync(host, Secret);

        Assert.Empty(discord.Requests);
        Assert.Equal(0, discord.Connections);
    }

    [Fact]
    public async Task ATokenTheApiRejectsIsOneErrorAndNoConnection()
    {
        using var discord = new FakeDiscord();
        discord.RejectToken();
        await using var host = await StartAsync(discord, FakeDiscord.BotToken, CommandRegistration.Guild);

        await AssertOneClearFailureAsync(host, FakeDiscord.BotToken);

        Assert.Single(discord.Requests);
        Assert.Equal(0, discord.Connections);
    }

    [Fact]
    public async Task ATokenTheGatewayRejectsIsOneErrorAndOneConnection()
    {
        using var discord = new FakeDiscord();
        discord.RejectToken();
        await using var host = await StartAsync(discord, FakeDiscord.BotToken, CommandRegistration.Off);

        await AssertOneClearFailureAsync(host, FakeDiscord.BotToken);

        Assert.Empty(discord.Requests);
        Assert.Equal(1, discord.Connections);
    }

    [Fact]
    public async Task ATokenRevokedWhileTheBotRunsIsOneErrorAndNoNewConnection()
    {
        using var discord = new FakeDiscord();
        await using var host = await StartAsync(discord, FakeDiscord.BotToken, CommandRegistration.Guild);
        Assert.True(await OtlpReceiver.WaitForAsync(
            () => host.Telemetry.MetricPoints.Any(point => string.Equals(point.Name, "discord.gateway.connected", StringComparison.Ordinal) && point.Value > 0),
            FakeDiscord.Patience));

        discord.RejectToken();
        discord.CloseGateway(4004, "Authentication failed.");

        await AssertOneClearFailureAsync(host, FakeDiscord.BotToken);
        Assert.Equal(1, discord.Connections);
    }

    [Fact]
    public async Task TheTokenStaysOutOfTelemetryWhenTheBotIdentifiesAnew()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, _ => { }, new Dictionary<string, string?>(StringComparer.Ordinal) { ["LOG_LEVEL"] = "Trace" });
        await discord.WaitUntilConnectedAsync();

        discord.InvalidateSession(resumable: false);
        await discord.WaitUntilConnectedAsync();
        await host.StopAndFlushAsync();

        Assert.Equal(2, discord.Identifies);
        var telemetry = TelemetryText.Of(host);
        Assert.Contains(telemetry, text => text.Contains("The session has been invalidated.", StringComparison.Ordinal));
        Assert.Contains(telemetry, text => text.Contains("Sending a message.", StringComparison.Ordinal));
        Assert.DoesNotContain(telemetry, text => text.Contains(FakeDiscord.BotToken, StringComparison.Ordinal));
        Assert.DoesNotContain(telemetry, text => text.Contains("seeded-bot-token", StringComparison.Ordinal));
    }

    private static Task<DiscordHost> StartAsync(FakeDiscord discord, string token, CommandRegistration registration) =>
        DiscordHost.StartAsync(
            discord,
            _ => { },
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [DiscordBotOptions.TokenKey] = token,
                [DiscordBotOptions.RegistrationKey] = registration.ToString(),
            });

    private static async Task AssertOneClearFailureAsync(DiscordHost host, string secret)
    {
        await OtlpReceiver.WaitForAsync(() => ErrorLines.OfTheBot(host.Telemetry).Count > 0, FakeDiscord.Patience);
        await Task.Delay(_longEnoughForNetCordsImmediateReconnect, TestContext.Current.CancellationToken);

        for (var probe = 1; probe <= ReadinessProbes; probe++)
        {
            await Task.Delay(_longerThanAReadinessResultIsShared, TestContext.Current.CancellationToken);
            using var ready = await host.Http.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
            Assert.True(await OtlpReceiver.WaitForAsync(() => ErrorLines.OfTheProbes(host.Telemetry).Count == probe, FakeDiscord.Patience));
            Assert.Single(ErrorLines.OfTheBot(host.Telemetry));
        }

        using var live = await host.Http.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.False(host.Stopping);

        await host.StopAndFlushAsync();
        Assert.Contains(DiscordBotOptions.TokenKey, Assert.Single(ErrorLines.OfTheBot(host.Telemetry)).Body, StringComparison.Ordinal);
        var probes = ErrorLines.OfTheProbes(host.Telemetry);
        Assert.Equal(ReadinessProbes, probes.Count);
        ErrorLines.AssertNoneCarry(secret, probes);
        ErrorLines.AssertNoneCarry(secret, host.Telemetry.Logs);
    }
}
