using System.Text.Json.Nodes;
using NetCord;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class FailureReplyTests
{
    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task ThePersonIsAnsweredOnceWithOneSentenceAndTheTraceId(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => throw new InvalidOperationException("the shelf is empty"));

        var sent = await InteractionScenario.SendAsync(discord, kind);
        var root = await InteractionScenario.FinishAsync(host, sent);

        var reply = Assert.Single(InteractionScenario.SentAfterStart(discord));
        Assert.Equal(sent.CallbackPath, reply.Path);
        AssertSentenceAndReference(JsonNode.Parse(reply.Body)?["data"], root);
        AssertPrivate(JsonNode.Parse(reply.Body)?["data"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandlerThatAnsweredBeforeItThrewIsFollowedByTheSentenceAndTheTraceId(bool deferred)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await interaction.SendResponseAsync(deferred ? InteractionCallback.DeferredMessage() : InteractionCallback.Message("working on it"));
            throw new InvalidOperationException("the shelf is empty");
        });

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal([sent.CallbackPath, sent.FollowUpPath], InteractionScenario.SentAfterStart(discord).Select(reply => reply.Path), StringComparer.Ordinal);
        AssertSentenceAndReference(JsonNode.Parse(InteractionScenario.SentAfterStart(discord)[1].Body), root);
    }

    [Fact]
    public async Task AFollowUpToAnAnswerThatWasNoDeferralIsSentAsPrivate()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await interaction.SendResponseAsync(InteractionCallback.Message("working on it"));
            throw new InvalidOperationException("the shelf is empty");
        });

        await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand));

        AssertPrivate(JsonNode.Parse(InteractionScenario.SentAfterStart(discord)[1].Body));
    }

    [Fact]
    public async Task AnInteractionWithNoHandlerIsAnsweredTheSameWay()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => Task.CompletedTask);

        var sent = await discord.ButtonAsync("nobody-handles-this");
        var root = await InteractionScenario.FinishAsync(host, sent);

        var message = JsonNode.Parse(Assert.Single(InteractionScenario.SentAfterStart(discord)).Body)?["data"];
        AssertSentenceAndReference(message, root);
        AssertPrivate(message);
    }

    private static void AssertPrivate(JsonNode? message) => Assert.Equal((int)MessageFlags.Ephemeral, (int?)message?["flags"]);

    private static void AssertSentenceAndReference(JsonNode? message, OtlpPayload.Span root) =>
        Assert.Equal($"Something went wrong while handling that. Reference: {root.TraceId}", (string?)message?["content"]);
}
