using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetCord.Gateway;
using NetCord.Gateway.ReconnectStrategies;
using NetCord.Hosting.Gateway;

namespace BdeDev.Discord.Tests;

public sealed class ConnectionStateTests
{
    private const string Metric = "discord.gateway.connected";
    private const int WarningSeverity = 13;
    private const int RoundsThatCatchTheRace = 30;

    [StringSyntax(StringSyntaxAttribute.Json)]
    private const string NestedIdentify = """{"d":{"op":2}}""";

    [StringSyntax(StringSyntaxAttribute.Json)]
    private const string PresenceHoldingAnIdentify = """{"op":3,"d":{"op":2}}""";

    private static readonly TimeSpan _steppedByTheTwoReadingsOfAssertBothSay = 2 * DiscordHost.ReadinessIsSharedFor;
    private static readonly TimeSpan _secondsReadinessMayLag = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _betweenHeartbeats = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task BothSayDisconnectedBeforeTheFirstConnection()
    {
        using var discord = new FakeDiscord { GatewayUnreachable = true };
        await using var host = await DiscordHost.StartAsync(discord, _ => { });

        await AssertBothSayAsync(host, connected: false);
    }

    [Fact]
    public async Task BothSayDisconnectedUntilDiscordAcceptsTheSession()
    {
        using var discord = new FakeDiscord { HoldsSessions = true };
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Identifies == 1, FakeDiscord.Patience));

        await AssertBothSayAsync(host, connected: false);
        discord.ReleaseSession();
        await discord.WaitUntilConnectedAsync();
        await AssertBothSayAsync(host, connected: true);
    }

    [Fact]
    public async Task BothSayDisconnectedWhileTheGatewayIsGone()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        await discord.WaitUntilConnectedAsync();
        await AssertBothSayAsync(host, connected: true);

        discord.GatewayUnreachable = true;
        discord.DropGateway();

        await AssertBothSayAsync(host, connected: false);
    }

    [Fact]
    public async Task BothSayDisconnectedDuringAResumeAndConnectedAfterIt()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        await discord.WaitUntilConnectedAsync();

        discord.HoldsSessions = true;
        discord.DropGateway();
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Resumes == 1, FakeDiscord.Patience));
        await AssertBothSayAsync(host, connected: false);

        discord.ReleaseSession();
        await discord.WaitUntilConnectedAsync();
        await AssertBothSayAsync(host, connected: true);
        Assert.Equal(1, discord.Identifies);
    }

    [Fact]
    public async Task ABotStartedWhileDiscordIsUnreachableConnectsOnceItIsBack()
    {
        using var discord = new FakeDiscord { GatewayUnreachable = true };
        await using var host = await DiscordHost.StartAsync(
            discord,
            _ => { },
            services: services => services.ConfigureDiscordGateway(options => options.ReconnectStrategy = new RetryEveryTenthOfASecond()));
        await AssertBothSayAsync(host, connected: false);

        discord.GatewayUnreachable = false;

        await discord.WaitUntilConnectedAsync();
        await AssertBothSayAsync(host, connected: true);
    }

    [Fact]
    public async Task ABotWhoseStrategyAllowsNoRetryStillConnectsOnce()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(
            discord,
            _ => { },
            services: services => services.ConfigureDiscordGateway(options => options.ReconnectStrategy = new NeverRetry()));

        await AssertBothSayAsync(host, connected: true);

        Assert.Equal(1, discord.Connections);
    }

    [Fact]
    public async Task ABotThatMayNotRetryAfterAFailedConnectionSaysItStaysOffline()
    {
        using var discord = new FakeDiscord { GatewayUnreachable = true };
        await using var host = await DiscordHost.StartAsync(
            discord,
            _ => { },
            services: services => services.ConfigureDiscordGateway(options => options.ReconnectStrategy = new NeverRetry()));
        Assert.True(await OtlpReceiver.WaitForAsync(() => ErrorLines.OfTheBot(host.Telemetry).Count > 0, FakeDiscord.Patience), "Nothing said that the bot stays offline.");

        await host.StopAndFlushAsync();

        Assert.Contains("allows no further attempt", Assert.Single(ErrorLines.OfTheBot(host.Telemetry)).Body, StringComparison.Ordinal);
        Assert.Single(Warnings(host));
    }

    [Fact]
    public async Task AFailedFirstConnectionIsLoggedByItsTypeAndCodesWithoutItsMessage()
    {
        using var discord = new FakeDiscord { GatewayUnreachable = true };
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        Assert.True(await OtlpReceiver.WaitForAsync(() => Warnings(host).Any(), FakeDiscord.Patience));

        var line = Warnings(host).First();

        Assert.StartsWith("The first connection to the Discord gateway failed", line.Body, StringComparison.Ordinal);
        Assert.Equal("System.Net.WebSockets.WebSocketException", line.Attributes["exception.type"]);
        Assert.Equal("Faulted", line.Attributes["websocket.error"]);
        Assert.Equal("none", line.Attributes["CloseCode"]);
        Assert.DoesNotContain(TelemetryText.Of(host), text => text.Contains("The fake gateway is unreachable.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASessionDiscordEndsForGoodIsOneErrorAndStaysDisconnected()
    {
        const int disallowedIntents = 4014;
        var clock = new SteppedClock();
        using var discord = new FakeDiscord();
        await using var host = await StartAsync(discord, clock);
        await discord.WaitUntilConnectedAsync();

        discord.CloseGateway(disallowedIntents, "Disallowed intent(s).");

        await AssertBothSayAsync(host, connected: false);
        clock.Advance(TimeSpan.FromSeconds(90));
        Assert.False(host.Stopping);
        Assert.Equal(1, discord.Connections);
        await host.StopAndFlushAsync();
        Assert.Contains("4014", Assert.Single(ErrorLines.OfTheBot(host.Telemetry)).Body, StringComparison.Ordinal);
        Assert.Empty(Warnings(host));
    }

    [Fact]
    public async Task AnOpenConnectionThatStopsAnsweringIsDisconnectedAfterNinetySecondsAndResumed()
    {
        var clock = new SteppedClock();
        using var discord = new FakeDiscord { HeartbeatInterval = _betweenHeartbeats };
        await using var host = await StartAsync(discord, clock);
        await discord.WaitUntilConnectedAsync();
        discord.AcknowledgesHeartbeats = false;
        await AssertMoreHeartbeatsArriveAsync(discord);

        clock.Advance(TimeSpan.FromSeconds(89) - _steppedByTheTwoReadingsOfAssertBothSay);
        await AssertBothSayAsync(host, connected: true);
        Assert.Equal(1, discord.Connections);

        discord.HoldsSessions = true;
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Resumes == 1, FakeDiscord.Patience), "The silent connection was never reopened.");
        await AssertBothSayAsync(host, connected: false);

        discord.AcknowledgesHeartbeats = true;
        discord.ReleaseSession();
        await AssertBothSayAsync(host, connected: true);
        Assert.Equal(1, discord.Identifies);
        Assert.Equal(2, discord.Connections);
        Assert.Single(discord.Registrations);
        await host.StopAndFlushAsync();
        Assert.Single(Warnings(host));
    }

    [Fact]
    public async Task AConnectionThatGoesSilentAgainIsDroppedAgain()
    {
        var clock = new SteppedClock();
        using var discord = new FakeDiscord { HeartbeatInterval = _betweenHeartbeats };
        await using var host = await StartAsync(discord, clock);
        await AssertBothSayAsync(host, connected: true);

        for (var silence = 1; silence <= 2; silence++)
        {
            discord.AcknowledgesHeartbeats = false;
            await AssertMoreHeartbeatsArriveAsync(discord);
            clock.Advance(TimeSpan.FromSeconds(90));
            Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Resumes == silence, FakeDiscord.Patience), $"Silence {silence} did not reopen the connection.");

            discord.AcknowledgesHeartbeats = true;
            await AssertBothSayAsync(host, connected: true);
        }

        await host.StopAndFlushAsync();
        Assert.Equal(2, Warnings(host).Count());
    }

    [Fact]
    public async Task AReconnectDiscordAsksForResumesTheSession()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        await AssertBothSayAsync(host, connected: true);

        discord.HoldsSessions = true;
        discord.RequestReconnect();
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Resumes == 1, FakeDiscord.Patience), "The bot never resumed.");
        await AssertBothSayAsync(host, connected: false);

        discord.ReleaseSession();
        await AssertBothSayAsync(host, connected: true);
        Assert.Equal(1, discord.Identifies);
        Assert.Equal(2, discord.Connections);
        Assert.Single(discord.Registrations);
    }

    [Fact]
    public async Task ARefusedResumeStartsANewSession()
    {
        using var discord = new FakeDiscord { RefusesResumes = true };
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        await AssertBothSayAsync(host, connected: true);

        discord.HoldsSessions = true;
        discord.DropGateway();
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Identifies == 2, FakeDiscord.Patience), "The bot never identified anew.");
        await AssertBothSayAsync(host, connected: false);

        discord.ReleaseSession();
        await AssertBothSayAsync(host, connected: true);
        Assert.Equal(1, discord.Resumes);
        Assert.Equal(2, discord.Connections);
        Assert.Single(discord.Registrations);
    }

    [Fact]
    public async Task AnInvalidatedSessionIsDisconnectedUntilDiscordAcceptsANewOne()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        await AssertBothSayAsync(host, connected: true);

        discord.HoldsSessions = true;
        discord.InvalidateSession(resumable: false);
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Identifies == 2, FakeDiscord.Patience), "The bot never identified anew.");
        await AssertBothSayAsync(host, connected: false);

        discord.ReleaseSession();
        await AssertBothSayAsync(host, connected: true);
        Assert.Equal(1, discord.Connections);
        Assert.Single(discord.Registrations);
    }

    [Fact]
    public async Task ASessionDiscordNeverAcceptsStaysDisconnectedWhileHeartbeatsAreAcknowledged()
    {
        var clock = new SteppedClock();
        using var discord = new FakeDiscord { HeartbeatInterval = _betweenHeartbeats };
        await using var host = await StartAsync(discord, clock);
        await AssertBothSayAsync(host, connected: true);

        discord.HoldsSessions = true;
        discord.InvalidateSession(resumable: false);
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Identifies == 2, FakeDiscord.Patience), "The bot never identified anew.");
        for (var step = 0; step < 10; step++)
        {
            await AssertMoreHeartbeatsArriveAsync(discord);
            clock.Advance(TimeSpan.FromSeconds(30));
        }

        await AssertBothSayAsync(host, connected: false);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData(NestedIdentify)]
    [InlineData(PresenceHoldingAnIdentify)]
    public async Task AMessageThatAsksForNoSessionLeavesTheBotConnected(string message)
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, _ => { });
        await AssertBothSayAsync(host, connected: true);

        await host.Services.GetRequiredService<GatewayClient>().SendMessageAsync(Encoding.UTF8.GetBytes(message), cancellationToken: TestContext.Current.CancellationToken);

        await AssertBothSayAsync(host, connected: true);
    }

    [Fact]
    public async Task AHostStoppedByTwoCallersAtOnceStopsCleanly()
    {
        for (var round = 0; round < RoundsThatCatchTheRace; round++)
        {
            using var discord = new FakeDiscord();
            await using var host = await DiscordHost.StartAsync(discord, _ => { });
            await discord.WaitUntilConnectedAsync();
            using var together = new Barrier(participantCount: 2);

            await Task.WhenAll(StopAsync(host, together), StopAsync(host, together));
        }
    }

    [Fact]
    public async Task AConnectionThatNeverAnswersIsReopened()
    {
        var clock = new SteppedClock();
        using var discord = new FakeDiscord { HeartbeatInterval = _betweenHeartbeats, HoldsSessions = true, AcknowledgesHeartbeats = false };
        await using var host = await StartAsync(discord, clock);
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Identifies == 1, FakeDiscord.Patience));

        clock.Advance(TimeSpan.FromSeconds(90));

        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Connections == 2, FakeDiscord.Patience), "The silent connection was never reopened.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConnectionWhoseHeartbeatsAreAcknowledgedIsKept(bool discordIsSlowToAcceptTheSession)
    {
        var clock = new SteppedClock();
        using var discord = new FakeDiscord { HeartbeatInterval = _betweenHeartbeats, HoldsSessions = discordIsSlowToAcceptTheSession };
        await using var host = await StartAsync(discord, clock);
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Identifies == 1, FakeDiscord.Patience));

        for (var step = 0; step < 10; step++)
        {
            await AssertMoreHeartbeatsArriveAsync(discord);
            clock.Advance(TimeSpan.FromSeconds(30));
        }

        await AssertMoreHeartbeatsArriveAsync(discord);
        await AssertBothSayAsync(host, connected: !discordIsSlowToAcceptTheSession);
        Assert.Equal(1, discord.Connections);
    }

    private static Task<DiscordHost> StartAsync(FakeDiscord discord, SteppedClock clock) =>
        DiscordHost.StartAsync(discord, _ => { }, services: services => services.AddSingleton<TimeProvider>(clock));

    private static async Task AssertMoreHeartbeatsArriveAsync(FakeDiscord discord)
    {
        var seen = discord.Heartbeats;
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Heartbeats >= seen + 2, FakeDiscord.Patience));
    }

    private static IEnumerable<OtlpPayload.LogRecord> Warnings(DiscordHost host) =>
        host.Telemetry.Logs.Where(log => log.SeverityNumber == WarningSeverity);

    private static Task StopAsync(DiscordHost host, Barrier together) => Task.Run(async () =>
    {
        together.SignalAndWait();
        await host.Services.GetRequiredService<IHost>().StopAsync();
    });

    private static async Task AssertBothSayAsync(DiscordHost host, bool connected)
    {
        var expected = connected ? 1 : 0;
        Assert.True(
            await OtlpReceiver.WaitForAsync(() => Exported(host) is [.., var latest] && latest.Value == expected, FakeDiscord.Patience),
            $"{Metric} never became {expected}.");
        var readiness = connected ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
        Assert.True(await host.BecomesAsync(readiness, _secondsReadinessMayLag), $"Readiness never became {readiness}.");

        var seen = Exported(host).Count;
        Assert.True(await OtlpReceiver.WaitForAsync(() => Exported(host).Count >= seen + 2, FakeDiscord.Patience));
        Assert.All(Exported(host).Skip(seen), point => Assert.Equal(expected, point.Value));
        Assert.Equal(readiness, await host.ReadinessAsync());
    }

    private static IReadOnlyList<OtlpPayload.MetricPoint> Exported(DiscordHost host) =>
        [.. host.Telemetry.MetricPoints.Where(point => string.Equals(point.Name, Metric, StringComparison.Ordinal))];

    private sealed class NeverRetry : IReconnectStrategy
    {
        public IEnumerable<TimeSpan> GetDelays() => [];
    }

    private sealed class RetryEveryTenthOfASecond : IReconnectStrategy
    {
        public IEnumerable<TimeSpan> GetDelays()
        {
            while (true)
            {
                yield return TimeSpan.FromMilliseconds(100);
            }
        }
    }
}
