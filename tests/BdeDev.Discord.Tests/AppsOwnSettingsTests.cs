using Microsoft.Extensions.DependencyInjection;
using NetCord;
using NetCord.Hosting.Gateway;
using NetCord.Hosting.Services.ApplicationCommands;
using NetCord.Hosting.Services.ComponentInteractions;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Tests;

public sealed class AppsOwnSettingsTests
{
    private const string FailureText = "the shelf is empty";
    private const string CommandHeldGlobally = "held-globally";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestSettingsOfItsOwnCostABotNeitherRedactionNorSpansNorTheFollowUp(bool setBeforeTheBot)
    {
        using var discord = new FakeDiscord();
        var transport = new CountingTransport();
        void SetRest(IServiceCollection services) => services.ConfigureDiscordGateway(options => options.RestClientConfiguration = new RestClientConfiguration
        {
            RequestHandler = transport.InFrontOf(options.RestClientConfiguration!.RequestHandler!),
        });
        await using var host = await InteractionScenario.StartAsync(
            discord,
            DeferThenFail,
            logLevel: "Trace",
            services: setBeforeTheBot ? null : SetRest,
            servicesBeforeTheBot: setBeforeTheBot ? SetRest : null);

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        await InteractionScenario.FinishAsync(host, sent);

        Assert.True(transport.Requests >= 2);
        Assert.Equal([sent.CallbackPath, sent.FollowUpPath], discord.RepliesTo(sent).Select(reply => reply.Path), StringComparer.Ordinal);
        Assert.DoesNotContain(TelemetryText.Of(host), text => text.Contains(sent.Token, StringComparison.Ordinal));
        Assert.Contains(host.Telemetry.Spans, span => IsCallTo(span, $"/interactions/{sent.Id}/REDACTED/callback"));
        Assert.Contains(host.Telemetry.Spans, span => IsCallTo(span, $"/webhooks/{FakeDiscord.ApplicationId}/REDACTED"));
    }

    [Fact]
    public async Task NetCordsOwnRegistrationStaysOffWhenTheAppTurnsItOn()
    {
        using var discord = new FakeDiscord();
        discord.HoldGlobalCommands(CommandHeldGlobally);
        await using var host = await InteractionScenario.StartAsync(discord, _ => Task.CompletedTask, services: services =>
            services.ConfigureApplicationCommands<ApplicationCommandInteraction, ApplicationCommandContext, AutocompleteInteractionContext>(options => options.AutoRegisterCommands = true));
        await discord.WaitUntilConnectedAsync();

        Assert.Equal([CommandHeldGlobally], discord.GlobalCommands);
        Assert.Single(discord.Registrations);
    }

    [Fact]
    public async Task ABotWhoseAppTurnsNetCordsStartOnStillStartsWhileDiscordIsUnreachable()
    {
        using var discord = new FakeDiscord { GatewayUnreachable = true };

        await using var host = await InteractionScenario.StartAsync(discord, _ => Task.CompletedTask, services: services =>
            services.ConfigureDiscordGateway(options => options.AutoStartStop = true));

        Assert.False(host.Stopping);
    }

    [Theory]
    [InlineData(InteractionKind.SlashCommand)]
    [InlineData(InteractionKind.Button)]
    public async Task NetCordsOwnResultHandlersPutBackPostNoExceptionText(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => throw new InvalidOperationException(FailureText), services: services => services
            .ConfigureApplicationCommands<ApplicationCommandInteraction, ApplicationCommandContext, AutocompleteInteractionContext>(options =>
            {
                options.ResultHandler = null;
                options.PreExecutionHandler = null;
            })
            .ConfigureComponentInteractions<ButtonInteraction, ButtonInteractionContext>(options =>
            {
                options.ResultHandler = null;
                options.PreExecutionHandler = null;
            }));

        var answer = await discord.AnswerToAsync(await InteractionScenario.SendAsync(discord, kind));

        Assert.DoesNotContain(FailureText, answer.Text, StringComparison.Ordinal);
        Assert.StartsWith("Something went wrong", answer.Text, StringComparison.Ordinal);
    }

    private static bool IsCallTo(OtlpPayload.Span span, string path) =>
        span.IsClient && span.Attributes.TryGetValue("url.full", out var address) && address.EndsWith(path, StringComparison.Ordinal);

    private static async Task DeferThenFail(Interaction interaction)
    {
        await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
        throw new InvalidOperationException(FailureText);
    }

    private sealed class CountingTransport : IRestRequestHandler
    {
        private IRestRequestHandler? _next;
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        public CountingTransport InFrontOf(IRestRequestHandler next)
        {
            _next = next;
            return this;
        }

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _requests);
            return _next!.SendAsync(request, cancellationToken);
        }

        public void AddDefaultHeader(string name, IEnumerable<string> values) => _next!.AddDefaultHeader(name, values);

        public void Dispose() => _next?.Dispose();
    }
}
