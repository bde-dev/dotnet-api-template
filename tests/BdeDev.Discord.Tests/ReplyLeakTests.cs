using System.Net;
using NetCord;
using NetCord.Hosting.Services.ComponentInteractions;
using NetCord.Rest;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Tests;

public sealed class ReplyLeakTests
{
    private const string SeededMessage = "seeded exception message";
    private const string InternalAddress = "http://10.20.30.40:8080/internal";

    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task NothingAboutTheFailureReachesDiscord(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, Fail);

        var sent = await InteractionScenario.SendAsync(discord, kind);
        await InteractionScenario.FinishAsync(host, sent);

        AssertNothingLeaked(discord, sent);
    }

    [Fact]
    public async Task NothingAboutTheFailureReachesDiscordAfterADeferredAnswer()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
            await Fail(interaction);
        });

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand);
        await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal(2, InteractionScenario.SentAfterStart(discord).Count);
        AssertNothingLeaked(discord, sent);
    }

    [Fact]
    public async Task AnArgumentReaderThatThrowsLeaksNothingEither()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => Task.CompletedTask,
            services: services => services.ConfigureComponentInteractions<ButtonInteraction, ButtonInteractionContext>(
                options => options.TypeReaders[typeof(string)] = new ThrowingReader()));

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal("System.InvalidOperationException", Assert.Single(root.Events).Attributes["exception.type"]);
        AssertNothingLeaked(discord, sent);
    }

    private static Task Fail(Interaction interaction) => throw new InvalidOperationException(
        $"{SeededMessage} at {InternalAddress} with {interaction.Token} and {FakeDiscord.BotToken}",
        new WebException($"{SeededMessage} inside"));

    private static void AssertNothingLeaked(FakeDiscord discord, SentInteraction sent)
    {
        Assert.NotEmpty(discord.RepliesTo(sent));
        foreach (var leak in new[] { SeededMessage, InternalAddress, "10.20.30.40", sent.Token, FakeDiscord.BotToken, "Exception", "   at ", nameof(ReplyLeakTests) })
        {
            Assert.DoesNotContain(discord.Requests, request => request.Body.Contains(leak, StringComparison.OrdinalIgnoreCase));
        }
    }

    private sealed class ThrowingReader : ComponentInteractionTypeReader<ButtonInteractionContext>
    {
        public override ValueTask<ComponentInteractionTypeReaderResult> ReadAsync(
            ReadOnlyMemory<char> input,
            ButtonInteractionContext context,
            ComponentInteractionParameter<ButtonInteractionContext> parameter,
            ComponentInteractionServiceConfiguration<ButtonInteractionContext> configuration,
            IServiceProvider? serviceProvider) => throw new InvalidOperationException($"{SeededMessage} at {InternalAddress}");
    }
}
