using NetCord.Services.ApplicationCommands;

namespace BdeDev.Discord.Tests;

public sealed class CommandLimitTests
{
    private const string TenLetters = "abcdefghij";
    private const string Longest32 = TenLetters + TenLetters + TenLetters + "ab";
    private const string Fifty = TenLetters + TenLetters + TenLetters + TenLetters + TenLetters;
    private const string Longest100 = Fifty + Fifty;

    public static TheoryData<Action<DiscordBotModules>, string> Refused { get; } = new()
    {
        { bot => bot.Commands<LongName>(), "has a name that is not 1 to 32" },
        { bot => bot.Commands<CapitalInTheName>(), "has a name that is not 1 to 32" },
        { bot => bot.Commands<SpaceInTheName>(), "has a name that is not 1 to 32" },
        { bot => bot.Commands<LongDescription>(), "has a description of 101 characters" },
        { bot => bot.Commands<EmptyDescription>(), "has a description of 0 characters" },
        { bot => bot.Commands<LongOptionDescription>(), "the option 'words' of the command 'long-option' has a description of 101 characters" },
        { bot => bot.Commands<CapitalInTheOption>(), "the option 'Words' of the command 'capital-option' has a name that is not 1 to 32" },
        { bot => bot.Commands<LongChoice>(), "characters, not 1 to 100" },
    };

    [Theory]
    [MemberData(nameof(Refused), DisableDiscoveryEnumeration = true)]
    public async Task ACommandDiscordWouldRefuseLeavesNoCommandAndFailsTheTestThatUsesAny(Action<DiscordBotModules> declare, string reason)
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot =>
        {
            bot.Commands<Plain>();
            declare(bot);
        });

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => discord.SlashCommandAsync("plain"));

        Assert.StartsWith("Discord refuses the bot's commands, all of them", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
        Assert.Empty(discord.GuildCommands);
        await host.StopAndFlushAsync();
        Assert.Equal("50035", Assert.Single(ErrorLines.OfTheBot(host.Telemetry)).Attributes["discord.error.code"]);
    }

    [Fact]
    public async Task CommandsAtTheLimitsAreRegistered()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<Plain>().Commands<AtTheLimits>().Commands<OnAUser>());

        Assert.Equal("plain", (await discord.AnswerToAsync(await discord.SlashCommandAsync("plain"))).Text);
        Assert.Equal(3, discord.GuildCommands.Count);
    }

    public sealed class Plain : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("plain", "Fits.")]
        public static string Run() => "plain";
    }

    public sealed class AtTheLimits : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand(Longest32, Longest100)]
        public static string Run([SlashCommandParameter(Name = Longest32, Description = Longest100)] string words) => words;
    }

    public sealed class OnAUser : ApplicationCommandModule<ApplicationCommandContext>
    {
        [UserCommand("Say Hello")]
        public static string Run() => "hello";
    }

    public sealed class LongName : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand(Longest32 + "c", "Too long a name.")]
        public static string Run() => "never";
    }

    public sealed class CapitalInTheName : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("Capital", "A capital letter.")]
        public static string Run() => "never";
    }

    public sealed class SpaceInTheName : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("two words", "A space.")]
        public static string Run() => "never";
    }

    public sealed class LongDescription : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("long", Longest100 + "a")]
        public static string Run() => "never";
    }

    public sealed class EmptyDescription : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("empty", "")]
        public static string Run() => "never";
    }

    public sealed class LongOptionDescription : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("long-option", "Too long an option.")]
        public static string Run([SlashCommandParameter(Description = Longest100 + "a")] string words) => words;
    }

    public sealed class CapitalInTheOption : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("capital-option", "A capital letter in an option.")]
        public static string Run([SlashCommandParameter(Name = "Words")] string words) => words;
    }

    public sealed class LongChoice : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("choice", "Too long a choice.")]
        public static string Run(Size size) => size.ToString();
    }

    public enum Size
    {
        [SlashCommandChoice(Name = Longest100 + "a")]
        Small,
    }
}
