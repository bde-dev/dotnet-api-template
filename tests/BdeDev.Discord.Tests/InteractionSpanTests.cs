using System.Diagnostics;
using System.Globalization;
using NetCord;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class InteractionSpanTests
{
    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task AnInteractionRunsInsideOneRootSpanThatNamesItAndHoldsItsOutboundCalls(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        using var http = new HttpClient();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await http.GetStringAsync(discord.OutboundAddress);
            await interaction.SendResponseAsync(InteractionCallback.Message("done"));
        });

        var sent = await InteractionScenario.SendAsync(discord, kind);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal(InteractionScenario.NameOf(kind), root.Name);
        Assert.Equal(InteractionScenario.KindTag(kind), root.Attributes["discord.interaction.kind"]);
        Assert.Equal(FakeDiscord.UserId.ToString(CultureInfo.InvariantCulture), root.Attributes["discord.user.id"]);
        Assert.Equal(FakeDiscord.GuildId.ToString(CultureInfo.InvariantCulture), root.Attributes["discord.guild.id"]);
        Assert.Equal(FakeDiscord.ChannelId.ToString(CultureInfo.InvariantCulture), root.Attributes["discord.channel.id"]);
        Assert.False(root.IsError);
        var calls = host.Telemetry.Spans.Where(span => string.Equals(span.TraceId, root.TraceId, StringComparison.Ordinal) && span.IsClient).ToList();
        Assert.All(calls, call => Assert.Equal(root.SpanId, call.ParentSpanId));
        Assert.Equal(["GET", "POST"], calls.Select(call => call.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public async Task AnInteractionStartsItsOwnTraceEvenWhenTheBotStartedInsideAnother()
    {
        using var discord = new FakeDiscord();
        using var startup = new Activity("startup").Start();
        await using var host = await InteractionScenario.StartAsync(discord, Answer);

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.NotEqual(startup.TraceId.ToHexString(), root.TraceId, StringComparer.Ordinal);
    }

    [Fact]
    public async Task AnInteractionInADirectMessageHasNoGuild()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, Answer);

        var root = await InteractionScenario.FinishAsync(host, await discord.ButtonAsync("scenario-button:argument", inGuild: false));

        Assert.Equal(FakeDiscord.UserId.ToString(CultureInfo.InvariantCulture), root.Attributes["discord.user.id"]);
        Assert.False(root.Attributes.ContainsKey("discord.guild.id"));
    }

    [Fact]
    public async Task TwoInteractionsAreTwoTraces()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, Answer);

        var first = await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        var second = await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand);
        await discord.ReplyToAsync(first);
        await discord.ReplyToAsync(second);
        await InteractionScenario.FinishAsync(host, second);

        Assert.Equal(2, host.Telemetry.Spans.Where(span => span.IsRoot && span.Attributes.ContainsKey("discord.interaction.id")).Select(span => span.TraceId).Distinct(StringComparer.Ordinal).Count());
    }

    private static Task Answer(Interaction interaction) => interaction.SendResponseAsync(InteractionCallback.Message("done"));
}
