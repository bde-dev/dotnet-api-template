using System.Text.Json.Nodes;
using NetCord;
using NetCord.Services;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Tests;

public sealed class RefusedPreconditionTests
{
    private const int LowestWarningSeverity = 13;
    private const string Refused = "refused";
    private const string Broken = "broken";
    private const string Reason = "You need the Manage Messages permission to do that.";
    private const string ExceptionText = "the permission table is missing";

    [Theory]
    [InlineData(InteractionKind.SlashCommand)]
    [InlineData(InteractionKind.Button)]
    public async Task ThePersonReadsWhyTheyWereRefused(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await StartAsync(discord);

        await InteractionScenario.FinishAsync(host, await SendAsync(discord, kind, Refused));

        AssertOnlyReplyIs(Reason, discord);
    }

    [Theory]
    [InlineData(InteractionKind.SlashCommand)]
    [InlineData(InteractionKind.Button)]
    public async Task ThePersonReadsWhyTheyWereRefusedButNeverAnExceptionThrownByThePrecondition(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await StartAsync(discord);

        var root = await InteractionScenario.FinishAsync(host, await SendAsync(discord, kind, Broken));

        Assert.True(root.IsError);
        AssertOnlyReplyIs($"Something went wrong while handling that. Reference: {root.TraceId}", discord);
    }

    [Theory]
    [InlineData(InteractionKind.SlashCommand)]
    [InlineData(InteractionKind.Button)]
    public async Task ARefusalIsNotedOnItsSpanWithoutAnError(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await StartAsync(discord);

        var root = await InteractionScenario.FinishAsync(host, await SendAsync(discord, kind, Refused));

        Assert.False(root.IsError);
        Assert.Equal(nameof(PreconditionFailResult), root.Attributes["discord.interaction.refused"]);
        Assert.DoesNotContain(TelemetryText.Of(host), signal => signal.Contains(Reason, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(InteractionKind.SlashCommand)]
    [InlineData(InteractionKind.Button)]
    public async Task ARefusalWritesNoWarning(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await StartAsync(discord);

        await InteractionScenario.FinishAsync(host, await SendAsync(discord, kind, Refused));

        Assert.DoesNotContain(host.Telemetry.Logs, log => log.SeverityNumber >= LowestWarningSeverity);
    }

    private static Task<DiscordHost> StartAsync(FakeDiscord discord) =>
        DiscordHost.StartAsync(discord, bot => bot.Commands<GuardedCommands>().Buttons<GuardedButtons>());

    private static Task<SentInteraction> SendAsync(FakeDiscord discord, InteractionKind kind, string name) =>
        kind is InteractionKind.SlashCommand ? discord.SlashCommandAsync(name) : discord.ButtonAsync(name);

    private static void AssertOnlyReplyIs(string sentence, FakeDiscord discord)
    {
        var message = JsonNode.Parse(Assert.Single(InteractionScenario.SentAfterStart(discord)).Body)?["data"];
        Assert.Equal(sentence, (string?)message?["content"]);
        Assert.Equal((int)MessageFlags.Ephemeral, (int?)message?["flags"]);
    }

    public sealed class GuardedCommands : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand(Refused, "Refuses everyone.")]
        [RefusesEveryone<ApplicationCommandContext>]
        public static string Refuse() => "never sent";

        [SlashCommand(Broken, "Has a check that throws.")]
        [ThrowsWhenChecked<ApplicationCommandContext>]
        public static string Break() => "never sent";
    }

    public sealed class GuardedButtons : ComponentInteractionModule<ButtonInteractionContext>
    {
        [ComponentInteraction(Refused)]
        [RefusesEveryone<ButtonInteractionContext>]
        public static string Refuse() => "never sent";

        [ComponentInteraction(Broken)]
        [ThrowsWhenChecked<ButtonInteractionContext>]
        public static string Break() => "never sent";
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class RefusesEveryoneAttribute<TContext> : PreconditionAttribute<TContext>
    {
        public override ValueTask<PreconditionResult> EnsureCanExecuteAsync(TContext context, IServiceProvider? serviceProvider) =>
            new(PreconditionResult.Fail(Reason));
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class ThrowsWhenCheckedAttribute<TContext> : PreconditionAttribute<TContext>
    {
        public override ValueTask<PreconditionResult> EnsureCanExecuteAsync(TContext context, IServiceProvider? serviceProvider) =>
            throw new InvalidOperationException(ExceptionText);
    }
}
