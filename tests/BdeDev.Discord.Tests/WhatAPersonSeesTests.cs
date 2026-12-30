using System.Net;
using Microsoft.Extensions.DependencyInjection;
using NetCord;
using NetCord.Gateway;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class WhatAPersonSeesTests
{
    private const ulong AnotherUserId = 823456789012345678;

    [Fact]
    public async Task TheAnswerAfterADeferralReadsAsAPersonSeesItAndItsButtonsCanBePressed()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
            await interaction.ModifyResponseAsync(message =>
            {
                message.Content = "It's ready — <all> of it";
                message.Embeds = [new EmbedProperties().WithTitle("A title").AddFields(new EmbedFieldProperties().WithName("A field").WithValue("Its value"))];
                message.Components = [new ActionRowProperties([new ButtonProperties("go:1", "Go", ButtonStyle.Primary), new ButtonProperties("stop:1", "Stop", ButtonStyle.Danger) { Disabled = true }])];
            });
        });

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand);
        var acknowledgement = await discord.ReplyToAsync(sent);
        var answer = await discord.AnswerToAsync(sent);

        Assert.Equal(sent.CallbackPath, acknowledgement.Path);
        Assert.Equal("", acknowledgement.Text);
        Assert.Empty(acknowledgement.Components);
        Assert.Equal("PATCH", answer.Method);
        Assert.Equal(["It's ready — <all> of it", "A title", "A field", "Its value", "Go", "Stop"], answer.Text.Split('\n'));
        Assert.Equal([new DiscordComponent("go:1", "Go", Disabled: false), new DiscordComponent("stop:1", "Stop", Disabled: true)], answer.Components);
    }

    [Fact]
    public async Task AMessageTheBotPostsInAChannelIsRead()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => Task.CompletedTask);
        var rest = host.Services.GetRequiredService<GatewayClient>().Rest;

        var posted = await rest.SendMessageAsync(FakeDiscord.ChannelId, "a line in the channel", cancellationToken: TestContext.Current.CancellationToken);
        await rest.ModifyMessageAsync(FakeDiscord.ChannelId, posted.Id, message => message.Content = "a better line", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["POST a line in the channel", "PATCH a better line"], discord.ChannelMessages.Select(message => $"{message.Method} {message.Text}"), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AButtonIsPressedByWhoeverTheTestNames(bool inGuild)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            interaction => interaction.SendResponseAsync(InteractionCallback.Message($"pressed by {interaction.User.Id}")));

        var sent = await discord.ButtonAsync($"{InteractionScenario.NameOf(InteractionKind.Button)}:x", inGuild, AnotherUserId);

        Assert.Equal($"pressed by {AnotherUserId}", (await discord.AnswerToAsync(sent)).Text);
    }

    [Fact]
    public async Task ASecondAnswerToOneInteractionIsRefusedAsDiscordRefusesIt()
    {
        using var discord = new FakeDiscord();
        var refusal = new TaskCompletionSource<RestException>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
            refusal.SetResult(await Assert.ThrowsAsync<RestException>(() => interaction.SendResponseAsync(InteractionCallback.Message("again"), cancellationToken: TestContext.Current.CancellationToken)));
        });

        await InteractionScenario.SendAsync(discord, InteractionKind.Button);

        Assert.Equal(HttpStatusCode.BadRequest, (await refusal.Task.WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task AnAnswerCountsForItsOwnInteractionAloneWhenItsTokenBeginsLikeAnothers()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
            await interaction.ModifyResponseAsync(message => message.Content = "edited");
            await interaction.SendFollowupMessageAsync("more");
        });
        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        await InteractionScenario.FinishAsync(host, sent);
        var beginsAlike = new SentInteraction(sent.Id / 10, sent.Token[..^1]);

        Assert.Equal(3, discord.RepliesTo(sent).Count);
        Assert.Empty(discord.RepliesTo(beginsAlike));
    }

    [Fact]
    public async Task NothingCanBeSentToABotThatClosedItsConnection()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => Task.CompletedTask);
        await discord.WaitUntilConnectedAsync();
        await host.StopAndFlushAsync();

        var refusal = await Assert.ThrowsAsync<TimeoutException>(() => InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.StartsWith("No bot held a ready session", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FollowUpsAreAcceptedAgainAfterTheNumberRefused()
    {
        using var discord = new FakeDiscord();
        var accepted = new TaskCompletionSource<RestMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
            discord.RefuseFollowUps(HttpStatusCode.Forbidden, times: 2);
            await Assert.ThrowsAsync<RestException>(() => interaction.SendFollowupMessageAsync("one", cancellationToken: TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<RestException>(() => interaction.SendFollowupMessageAsync("two", cancellationToken: TestContext.Current.CancellationToken));
            accepted.SetResult(await interaction.SendFollowupMessageAsync("three"));
        });

        await InteractionScenario.SendAsync(discord, InteractionKind.Button);

        Assert.NotNull(await accepted.Task.WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken));
    }
}
