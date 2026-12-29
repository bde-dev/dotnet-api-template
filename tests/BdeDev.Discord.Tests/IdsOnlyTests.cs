using NetCord;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class IdsOnlyTests
{
    private static readonly string[] _personal =
    [
        FakeDiscord.UserName,
        FakeDiscord.DisplayName,
        FakeDiscord.Nickname,
        FakeDiscord.ChannelName,
        FakeDiscord.PickedUserName,
        FakeDiscord.PickedDisplayName,
        FakeDiscord.PickedNickname,
        FakeDiscord.PickedRoleName,
        FakeDiscord.PickedChannelName,
        FakeDiscord.MessageText,
        InteractionScenario.OptionValue,
        InteractionScenario.CustomIdArgument,
        InteractionScenario.SelectedValue,
        InteractionScenario.ModalInput,
    ];

    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task AHandledInteractionLeavesNothingPersonalInAnySignal(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            interaction => interaction.SendResponseAsync(InteractionCallback.Message("done")),
            logLevel: "Trace");

        await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, kind));

        AssertNothingPersonal(host);
    }

    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task AnExceptionThatQuotesThePersonIsRecordedWithoutTheQuote(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            interaction => throw new InvalidOperationException(
                $"Cannot read '{QuotedBy(interaction)}' from {interaction.User.Username}",
                new FormatException($"{interaction.User.GlobalName} in {FakeDiscord.ChannelName}{AlsoQuotedBy(interaction)}")),
            logLevel: "Trace");

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, kind));

        Assert.Equal("Cannot read 'REDACTED' from REDACTED", Assert.Single(root.Events).Attributes["exception.message"]);
        AssertNothingPersonal(host);
    }

    [Fact]
    public async Task SomeonePickedInADirectMessageIsNotNamedEither()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new InvalidOperationException($"Cannot ask {FakeDiscord.PickedUserName} or {FakeDiscord.PickedDisplayName}"),
            logLevel: "Trace");

        var sent = await discord.UserMenuAsync(InteractionScenario.NameOf(InteractionKind.UserSelect), inGuild: false);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal("Cannot ask REDACTED or REDACTED", Assert.Single(root.Events).Attributes["exception.message"]);
        AssertNothingPersonal(host);
    }

    [Theory]
    [InlineData("Seeded Mixed Case Answer")]
    [InlineData("Zqx")]
    public async Task TypedTextIsRemovedWhateverCaseTheHandlerQuotesItIn(string typed)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new InvalidOperationException($"No answer '{typed.ToLowerInvariant()}' or '{typed.ToUpperInvariant()}'"),
            logLevel: "Trace");

        var sent = await discord.ModalAsync(InteractionScenario.NameOf(InteractionKind.Modal), new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = typed });
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal("No answer 'REDACTED' or 'REDACTED'", Assert.Single(root.Events).Attributes["exception.message"]);
        Assert.DoesNotContain(TelemetryText.Of(host), signal => signal.Contains(typed, StringComparison.OrdinalIgnoreCase));
    }

    private static string QuotedBy(Interaction interaction) => interaction switch
    {
        SlashCommandInteraction => InteractionScenario.OptionValue,
        ButtonInteraction => InteractionScenario.CustomIdArgument,
        StringMenuInteraction => InteractionScenario.SelectedValue,
        UserMenuInteraction => FakeDiscord.PickedUserName,
        RoleMenuInteraction => FakeDiscord.PickedRoleName,
        MentionableMenuInteraction => FakeDiscord.PickedRoleName,
        ChannelMenuInteraction => FakeDiscord.PickedChannelName,
        _ => InteractionScenario.ModalInput,
    };

    private static string AlsoQuotedBy(Interaction interaction) => interaction is UserMenuInteraction or MentionableMenuInteraction
        ? $" for {FakeDiscord.PickedUserName}, {FakeDiscord.PickedDisplayName} and {FakeDiscord.PickedNickname}"
        : "";

    private static void AssertNothingPersonal(DiscordHost host)
    {
        var signals = TelemetryText.Of(host);
        Assert.NotEmpty(host.Telemetry.Logs);
        Assert.NotEmpty(host.Telemetry.MetricPoints);
        foreach (var text in _personal)
        {
            Assert.DoesNotContain(signals, signal => signal.Contains(text, StringComparison.OrdinalIgnoreCase));
        }
    }
}
