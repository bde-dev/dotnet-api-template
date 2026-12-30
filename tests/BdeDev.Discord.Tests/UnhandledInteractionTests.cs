using System.Diagnostics;
using System.Text.Json.Nodes;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Tests;

public sealed class UnhandledInteractionTests
{
    private const int LowestWarningSeverity = 13;
    private const string Unknown = "nobody-handles-this";
    private const string Unreadable = "not-a-number";

    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task AnInteractionNoModuleHandlesIsTracedLoggedAndAnswered(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => throw new UnreachableException());

        var sent = await SendUnknownAsync(discord, kind);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal(Unknown, root.Name);
        AssertTracedLoggedAndAnswered(discord, host, root);
    }

    [Fact]
    public async Task AnUnreadableParameterIsTracedLoggedAndAnswered()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Buttons<CountButton>());

        var sent = await discord.ButtonAsync($"count:{Unreadable}");
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal("count", root.Name);
        AssertTracedLoggedAndAnswered(discord, host, root);
        Assert.DoesNotContain(TelemetryText.Of(host), signal => signal.Contains(Unreadable, StringComparison.Ordinal));
    }

    private static Task<SentInteraction> SendUnknownAsync(FakeDiscord discord, InteractionKind kind) => kind switch
    {
        InteractionKind.SlashCommand => discord.SlashCommandAsync(Unknown),
        InteractionKind.Button => discord.ButtonAsync(Unknown),
        InteractionKind.Select => discord.SelectMenuAsync(Unknown, "value"),
        InteractionKind.UserSelect => discord.UserMenuAsync(Unknown),
        InteractionKind.RoleSelect => discord.RoleMenuAsync(Unknown),
        InteractionKind.MentionableSelect => discord.MentionableMenuAsync(Unknown),
        InteractionKind.ChannelSelect => discord.ChannelMenuAsync(Unknown),
        InteractionKind.Modal => discord.ModalAsync(Unknown, new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = "typed" }),
        _ => throw new UnreachableException(),
    };

    private static void AssertTracedLoggedAndAnswered(FakeDiscord discord, DiscordHost host, OtlpPayload.Span root)
    {
        Assert.True(root.IsError);
        Assert.Single(host.Telemetry.Logs, log => log.SeverityNumber >= LowestWarningSeverity && string.Equals(log.TraceId, root.TraceId, StringComparison.Ordinal));
        Assert.Equal(
            $"Something went wrong while handling that. Reference: {root.TraceId}",
            (string?)JsonNode.Parse(Assert.Single(InteractionScenario.SentAfterStart(discord)).Body)?["data"]?["content"]);
    }

    public sealed class CountButton : ComponentInteractionModule<ButtonInteractionContext>
    {
        [ComponentInteraction("count")]
        public static string Count(int amount) => $"counted {amount}";
    }
}
