using NetCord;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class InteractionTokenTests
{
    [Theory]
    [InlineData("Trace")]
    [InlineData("Information")]
    public async Task NeitherTokenReachesASpanOrALogRecordAtAnyLevel(string logLevel)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            DeferThenFailQuotingTheTokens,
            logLevel,
            alsoDeclare: bot => bot.AllowExceptionMessages<InvalidOperationException>());

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand);
        await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal([$"/interactions/{sent.Id}/{sent.Token}/callback", $"/webhooks/{FakeDiscord.ApplicationId}/{sent.Token}", $"/webhooks/{FakeDiscord.ApplicationId}/{sent.Token}"], discord.RepliesTo(sent).Select(reply => reply.Path), StringComparer.Ordinal);
        var signals = TelemetryText.Of(host);
        Assert.DoesNotContain(signals, signal => signal.Contains(sent.Token, StringComparison.Ordinal));
        Assert.DoesNotContain(signals, signal => signal.Contains(FakeDiscord.BotToken, StringComparison.Ordinal));
        Assert.Contains($"POST https://discord.com/api/v10/webhooks/{FakeDiscord.ApplicationId}/REDACTED failed", signals, StringComparer.Ordinal);
        Assert.Contains(signals, signal => signal.Contains("Bot REDACTED with REDACTED", StringComparison.Ordinal));
        Assert.Contains(signals, signal => signal.EndsWith($"/interactions/{sent.Id}/REDACTED/callback", StringComparison.Ordinal));
        Assert.Contains(signals, signal => signal.EndsWith($"/webhooks/{FakeDiscord.ApplicationId}/REDACTED", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Trace")]
    [InlineData("Information")]
    public async Task EditingAndDeletingRepliesKeepsTheTokenOutToo(string logLevel)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, EditAndDeleteEveryReply, logLevel);

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.False(root.IsError);
        var replies = $"/webhooks/{FakeDiscord.ApplicationId}/{sent.Token}";
        Assert.Equal(
            [
                $"POST {sent.CallbackPath}",
                $"PATCH {replies}/messages/@original",
                $"GET {replies}/messages/@original",
                $"POST {replies}",
                $"PATCH {replies}/messages/900",
                $"GET {replies}/messages/900",
                $"DELETE {replies}/messages/900",
                $"DELETE {replies}/messages/@original",
            ],
            InteractionScenario.SentAfterStart(discord).Select(request => $"{request.Method} {request.Path}"),
            StringComparer.Ordinal);
        var signals = TelemetryText.Of(host);
        Assert.DoesNotContain(signals, signal => signal.Contains(sent.Token, StringComparison.Ordinal));
        Assert.Contains(signals, signal => signal.EndsWith("/REDACTED/messages/@original", StringComparison.Ordinal));
        Assert.Contains(signals, signal => signal.EndsWith("/REDACTED/messages/900", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACallToAnotherServiceKeepsItsWholeAddress()
    {
        using var discord = new FakeDiscord();
        using var http = new HttpClient();
        var elsewhere = new Uri(discord.OutboundAddress, "/webhooks/42/not-a-discord-token");
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await http.GetStringAsync(elsewhere);
            await interaction.SendResponseAsync(InteractionCallback.Message("done"));
        });

        await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.Contains(host.Telemetry.Spans, span => span.IsClient && string.Equals(span.Attributes["url.full"], elsewhere.AbsoluteUri, StringComparison.Ordinal));
    }

    private static async Task EditAndDeleteEveryReply(Interaction interaction)
    {
        await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
        await interaction.ModifyResponseAsync(message => message.Content = "edited");
        await interaction.GetResponseAsync();
        var followUp = await interaction.SendFollowupMessageAsync("more");
        await interaction.ModifyFollowupMessageAsync(followUp.Id, message => message.Content = "edited more");
        await interaction.GetFollowupMessageAsync(followUp.Id);
        await interaction.DeleteFollowupMessageAsync(followUp.Id);
        await interaction.DeleteResponseAsync();
    }

    private static async Task DeferThenFailQuotingTheTokens(Interaction interaction)
    {
        await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
        await interaction.SendFollowupMessageAsync("still working");
        throw new InvalidOperationException(
            $"POST https://discord.com/api/v10/webhooks/{interaction.ApplicationId}/{interaction.Token} failed",
            new InvalidOperationException($"Bot {FakeDiscord.BotToken} with {interaction.Token}"));
    }
}
