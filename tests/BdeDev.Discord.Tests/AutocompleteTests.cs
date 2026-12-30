using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace BdeDev.Discord.Tests;

public sealed class AutocompleteTests
{
    private const int LowestErrorSeverity = 17;
    private const string Typed = "seeded-half-typed-word";

    [Fact]
    public async Task ASuggestionRequestRunsInItsOwnRootSpan()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<SuggestingLookup>());

        var sent = await discord.AutocompleteAsync("lookup", "word", Typed);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Equal("lookup", root.Name);
        Assert.Equal("autocomplete", root.Attributes["discord.interaction.kind"]);
        Assert.False(root.IsError);
        Assert.Contains("suggestion", Assert.Single(InteractionScenario.SentAfterStart(discord)).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedSuggestionIsOneErrorLineWithoutWhatWasTypedAndNoReply()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<FailingLookup>());

        var sent = await discord.AutocompleteAsync("lookup", "word", Typed);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.True(root.IsError);
        Assert.Equal(root.TraceId, Assert.Single(host.Telemetry.Logs, log => log.SeverityNumber >= LowestErrorSeverity).TraceId);
        Assert.DoesNotContain(TelemetryText.Of(host), signal => signal.Contains(Typed, StringComparison.Ordinal));
        Assert.Empty(InteractionScenario.SentAfterStart(discord));
    }

    public sealed class SuggestingLookup : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("lookup", "Looks a word up.")]
        public static string Run([SlashCommandParameter(AutocompleteProviderType = typeof(Suggesting))] string word) => word;
    }

    public sealed class FailingLookup : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("lookup", "Looks a word up.")]
        public static string Run([SlashCommandParameter(AutocompleteProviderType = typeof(Failing))] string word) => word;
    }

    public sealed class Suggesting : IAutocompleteProvider<AutocompleteInteractionContext>
    {
        public ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option, AutocompleteInteractionContext context) =>
            new([new ApplicationCommandOptionChoiceProperties("suggestion", "suggestion")]);
    }

    public sealed class Failing : IAutocompleteProvider<AutocompleteInteractionContext>
    {
        public ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option, AutocompleteInteractionContext context) =>
            throw new InvalidOperationException($"Cannot suggest for {option.Value}");
    }
}
