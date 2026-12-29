using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NetCord.Hosting.Gateway;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace BdeDev.Discord.Tests;

public sealed class RegistrationTests
{
    private const string GlobalCommandTheAppAlreadyHas = "kept";
    private const string UndefinedScope = "3";

    private static readonly string _globalPath = $"/applications/{FakeDiscord.ApplicationId}/commands";
    private static readonly string _guildPath = $"/applications/{FakeDiscord.ApplicationId}/guilds/{FakeDiscord.GuildId}/commands";

    [Fact]
    public async Task CommandsAreRegisteredInTheGuildWhenNothingIsSet()
    {
        using var discord = new FakeDiscord();
        await using var host = await StartConnectedAsync(discord, registration: null);

        Assert.Equal(_guildPath, Assert.Single(discord.Registrations).Path);
        Assert.Equal(["ping"], discord.GuildCommands);
    }

    [Fact]
    public async Task CommandsReplaceTheGlobalOnesWhenTheSettingSaysGlobal()
    {
        using var discord = new FakeDiscord();
        discord.HoldGlobalCommands(GlobalCommandTheAppAlreadyHas);
        await using var host = await StartConnectedAsync(discord, nameof(CommandRegistration.Global));

        Assert.Equal(_globalPath, Assert.Single(discord.Registrations).Path);
        Assert.Equal(["ping"], discord.GlobalCommands);
        Assert.Empty(discord.GuildCommands);
    }

    [Fact]
    public async Task NoRegistrationCallIsMadeWhenTheSettingIsOff()
    {
        using var discord = new FakeDiscord();
        await using var host = await StartConnectedAsync(discord, nameof(CommandRegistration.Off));

        Assert.Empty(discord.Registrations);
    }

    [Fact]
    public async Task AScopeThatIsNotDefinedRefusesToStartNamingTheSettingAndItsValues()
    {
        using var discord = new FakeDiscord();

        var refusal = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
        {
            await using var host = await StartConnectedAsync(discord, UndefinedScope);
        });

        Assert.Equal($"{DiscordBotOptions.RegistrationKey} is not a registration scope: use Guild, Global or Off.", refusal.Message);
        Assert.Equal(0, discord.Connections);
        Assert.Empty(discord.Registrations);
    }

    [Fact]
    public async Task AScopeThatIsNotDefinedNeverReachesAWrite()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(
            discord,
            bot => bot.Commands<PingCommand>(),
            new Dictionary<string, string?>(StringComparer.Ordinal) { [DiscordBotOptions.RegistrationKey] = UndefinedScope },
            services => services.RemoveAll<IValidateOptions<DiscordBotOptions>>());
        await discord.WaitUntilConnectedAsync();

        Assert.Empty(discord.Registrations);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(nameof(CommandRegistration.Guild))]
    [InlineData(nameof(CommandRegistration.Off))]
    public async Task TheGlobalCommandsAreUntouchedByAStartAReconnectAndNetCordsOwnSettings(string? registration)
    {
        using var discord = new FakeDiscord();
        discord.HoldGlobalCommands(GlobalCommandTheAppAlreadyHas);
        await using var host = await StartConnectedAsync(
            discord,
            registration,
            new(StringComparer.Ordinal)
            {
                ["Discord:AutoRegisterCommands"] = "true",
                ["Discord:ApplicationCommands:AutoRegisterCommands"] = "true",
                ["Discord:AutoStartStop"] = "true",
            });

        discord.DropGateway();
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Resumes == 1, FakeDiscord.Patience));
        await discord.WaitUntilConnectedAsync();
        await host.StopAndFlushAsync();

        Assert.Equal([GlobalCommandTheAppAlreadyHas], discord.GlobalCommands);
        Assert.DoesNotContain(discord.Requests, request => string.Equals(request.Path, _globalPath, StringComparison.Ordinal));
        Assert.All(discord.Registrations, request => Assert.Equal(_guildPath, request.Path));
        Assert.Equal(string.Equals(registration, nameof(CommandRegistration.Off), StringComparison.Ordinal) ? 0 : 1, discord.Registrations.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(null)]
    public async Task ARefusedRegistrationLeavesTheHostRunning(HttpStatusCode? refusal)
    {
        using var discord = Refusing(refusal);
        await using var host = await StartConnectedAsync(discord, registration: null);

        Assert.Single(discord.Registrations);
        Assert.Empty(discord.GuildCommands);
        Assert.True(await BecomesReadyAsync(host), "The bot never became ready after its registration was refused.");
        Assert.False(host.Stopping);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(null)]
    public async Task ARefusedRegistrationIsLoggedAtError(HttpStatusCode? refusal)
    {
        using var discord = Refusing(refusal);
        await using var host = await StartConnectedAsync(discord, registration: null);
        await host.StopAndFlushAsync();

        var error = Assert.Single(ErrorLines.OfTheBot(host.Telemetry));
        Assert.StartsWith("The application commands could not be registered with scope Guild", error.Body, StringComparison.Ordinal);
        ErrorLines.AssertNoneCarry(FakeDiscord.BotToken, host.Telemetry.Logs);
    }

    [Fact]
    public async Task ARefusedRegistrationKeepsDiscordsCodesAndLeavesItsTextOut()
    {
        using var discord = Refusing(HttpStatusCode.Forbidden);
        await using var host = await StartConnectedAsync(discord, registration: null);
        await host.StopAndFlushAsync();

        var error = Assert.Single(ErrorLines.OfTheBot(host.Telemetry));
        Assert.Equal("NetCord.Rest.RestException", error.Attributes["exception.type"]);
        Assert.Equal("403", error.Attributes["http.response.status_code"]);
        Assert.Equal("50001", error.Attributes["discord.error.code"]);
        Assert.DoesNotContain(TelemetryText.Of(host), text => text.Contains("Missing Access", StringComparison.Ordinal));
    }

    private static async Task<bool> BecomesReadyAsync(DiscordHost host)
    {
        var giveUpAt = DateTime.UtcNow + FakeDiscord.Patience;
        while (DateTime.UtcNow < giveUpAt)
        {
            using var ready = await host.Http.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
            if (ready.StatusCode is HttpStatusCode.OK)
            {
                return true;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        return false;
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(null)]
    public async Task ARefusedGuildRegistrationIsNeverSentToTheGlobalCommands(HttpStatusCode? refusal)
    {
        using var discord = new FakeDiscord { RegistrationUnreachable = refusal is null };
        discord.HoldGlobalCommands(GlobalCommandTheAppAlreadyHas);
        if (refusal is { } status)
        {
            discord.RefuseGuildRegistration(status);
        }

        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>());
        Assert.True(await OtlpReceiver.WaitForAsync(() => discord.Registrations.Count > 0 && (discord.Connections > 0 || ErrorLines.OfTheBot(host.Telemetry).Count > 0), FakeDiscord.Patience));
        await host.StopAndFlushAsync();

        Assert.Equal(_guildPath, Assert.Single(discord.Registrations).Path);
        Assert.DoesNotContain(discord.Requests, request => string.Equals(request.Path, _globalPath, StringComparison.Ordinal));
        Assert.Equal([GlobalCommandTheAppAlreadyHas], discord.GlobalCommands);
    }

    [Fact]
    public async Task ARegistrationDiscordNeverAnswersIsGivenUpAfterThirtySeconds()
    {
        var clock = new SteppedClock();
        using var discord = new FakeDiscord();
        using var silence = new ApiThatNeverAnswers();
        await using var host = await DiscordHost.StartAsync(
            discord,
            bot => bot.Commands<PingCommand>(),
            services: services => services
                .AddSingleton<TimeProvider>(clock)
                .ConfigureDiscordGateway(options => options.RestClientConfiguration = new RestClientConfiguration { RequestHandler = silence }));
        await silence.Asked.WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken);

        clock.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
        Assert.Equal(0, discord.Connections);

        clock.Advance(TimeSpan.FromSeconds(1));
        await discord.WaitUntilConnectedAsync();
        Assert.True(await BecomesReadyAsync(host), "The bot never became ready after it gave the registration up.");
        await host.StopAndFlushAsync();
        Assert.StartsWith("The application commands could not be registered", Assert.Single(ErrorLines.OfTheBot(host.Telemetry)).Body, StringComparison.Ordinal);
    }

    private static FakeDiscord Refusing(HttpStatusCode? refusal)
    {
        var discord = new FakeDiscord { RegistrationUnreachable = refusal is null };
        if (refusal is { } status)
        {
            discord.RefuseRegistration(status);
        }

        return discord;
    }

    private static async Task<DiscordHost> StartConnectedAsync(FakeDiscord discord, string? registration, Dictionary<string, string?>? settings = null)
    {
        settings ??= [with(StringComparer.Ordinal)];
        if (registration is not null)
        {
            settings[DiscordBotOptions.RegistrationKey] = registration;
        }

        var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>(), settings);
        await discord.WaitUntilConnectedAsync();
        return host;
    }

    private sealed class ApiThatNeverAnswers : IRestRequestHandler
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Asked => _asked.Task;

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            _asked.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Only cancellation ends the wait.");
        }

        public void AddDefaultHeader(string name, IEnumerable<string> values)
        {
        }

        public void Dispose()
        {
        }
    }

    public sealed class PingCommand : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("ping", "Answers with pong.")]
        public static string Ping() => "pong";
    }
}
