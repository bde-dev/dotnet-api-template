using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Tests;

public sealed class OfflineDispatchTests
{
    [Fact]
    public async Task ASlashCommandIsAnsweredWithNoConnectionToDiscord()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>());

        var reply = await discord.ReplyToAsync(await discord.SlashCommandAsync("ping"));

        Assert.Contains("pong from the slash command", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AButtonIsAnsweredWithNoConnectionToDiscord()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Buttons<ApproveButton>());

        var reply = await discord.ReplyToAsync(await discord.ButtonAsync("approve"));

        Assert.Contains("approved by the button", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AButtonInADirectMessageIsAnswered()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Buttons<ApproveButton>());

        var reply = await discord.ReplyToAsync(await discord.ButtonAsync("approve", inGuild: false));

        Assert.Contains("approved by the button", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASlashCommandReadsItsOptions()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>());

        var reply = await discord.ReplyToAsync(await discord.SlashCommandAsync("echo", new Dictionary<string, string>(StringComparer.Ordinal) { ["words"] = "typed option" }));

        Assert.Contains("echoed typed option", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASuggestionRequestIsAnsweredWithWhatIsBeingTyped()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<FindCommand>());

        var reply = await discord.ReplyToAsync(await discord.AutocompleteAsync("find", "word", "app"));

        Assert.Contains("suggested for app", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASelectMenuIsAnsweredWithWhatWasPicked()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.SelectMenus<ColourMenu>());

        var reply = await discord.ReplyToAsync(await discord.SelectMenuAsync("colour", "red", "blue"));

        Assert.Contains("picked red and blue", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AUserMenuIsAnsweredWithWhoWasPicked()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.UserMenus<ReviewerMenu>());

        var reply = await discord.ReplyToAsync(await discord.UserMenuAsync("reviewer"));

        Assert.Contains($"asked {FakeDiscord.PickedUserName}", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AUserPickedInADirectMessageIsNoGuildMember()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.UserMenus<ReviewerMenu>());

        var inGuild = await discord.ReplyToAsync(await discord.UserMenuAsync("reviewer"));
        var direct = await discord.ReplyToAsync(await discord.UserMenuAsync("reviewer", inGuild: false));

        Assert.Contains($"asked {FakeDiscord.PickedUserName}, a member", inGuild.Body, StringComparison.Ordinal);
        Assert.Contains($"asked {FakeDiscord.PickedUserName}, no member", direct.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARoleMenuIsAnsweredWithTheRolePicked()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.RoleMenus<TeamMenu>());

        var reply = await discord.ReplyToAsync(await discord.RoleMenuAsync("team"));

        Assert.Contains($"asked {FakeDiscord.PickedRoleName}", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMentionableMenuIsAnsweredWithTheUserAndTheRolePicked()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.MentionableMenus<AudienceMenu>());

        var reply = await discord.ReplyToAsync(await discord.MentionableMenuAsync("audience"));

        Assert.Contains($"told user {FakeDiscord.PickedUserId} and role {FakeDiscord.PickedRoleId}", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChannelMenuIsAnsweredWithTheChannelPicked()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.ChannelMenus<DestinationMenu>());

        var reply = await discord.ReplyToAsync(await discord.ChannelMenuAsync("destination"));

        Assert.Contains($"posting in {FakeDiscord.PickedChannelId}", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModalIsAnsweredWithWhatWasTyped()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Modals<FeedbackModal>());

        var reply = await discord.ReplyToAsync(await discord.ModalAsync("feedback", new Dictionary<string, string>(StringComparer.Ordinal) { ["comment"] = "typed words" }));

        Assert.Contains("read typed words", reply.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReplyToAnInteractionReachesTheCollectorAsAClientSpan()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>());

        await discord.ReplyToAsync(await discord.SlashCommandAsync("ping"));
        await host.StopAndFlushAsync();

        var reply = Assert.Single(host.Telemetry.Spans, span => span.IsClient && string.Equals(span.Name, "POST", StringComparison.Ordinal));
        Assert.Equal("204", reply.Attributes["http.response.status_code"]);
        Assert.Equal(DiscordHost.ServiceName, reply.Resource["service.name"]);
    }

    [Fact]
    public async Task AModuleTheAppDidNotDeclareNeverRuns()
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>());

        var undeclared = await discord.ButtonAsync(UndeclaredButton.CustomId);
        await discord.ReplyToAsync(await discord.SlashCommandAsync("ping"));
        await host.StopAndFlushAsync();

        Assert.DoesNotContain(discord.RepliesTo(undeclared), reply => reply.Body.Contains(UndeclaredButton.Reply, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(DiscordBotOptions.TokenKey, null)]
    [InlineData(DiscordBotOptions.TokenKey, " ")]
    [InlineData(DiscordBotOptions.GuildIdKey, null)]
    [InlineData(DiscordBotOptions.GuildIdKey, "")]
    public async Task AHostMissingARequiredSettingRefusesToStartAndNamesIt(string key, string? value)
    {
        using var discord = new FakeDiscord();

        var refusal = await Assert.ThrowsAsync<OptionsValidationException>(
            () => DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>(), new Dictionary<string, string?>(StringComparer.Ordinal) { [key] = value }));

        Assert.StartsWith($"{key} is not set", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, discord.Connections);
    }

    [Fact]
    public async Task AMissingTokenNamesTheEnvironmentVariableToSet()
    {
        using var discord = new FakeDiscord();

        var refusal = await Assert.ThrowsAsync<OptionsValidationException>(
            () => DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>(), new Dictionary<string, string?>(StringComparer.Ordinal) { [DiscordBotOptions.TokenKey] = null }));

        Assert.Contains("Set the environment variable Discord__Token,", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DiscordBotOptions.GuildIdKey, "is not a server id")]
    [InlineData(DiscordBotOptions.RegistrationKey, "is not a registration scope")]
    public async Task AValueUnderTheWrongKeyRefusesToStartWithoutPrintingIt(string key, string reason)
    {
        const string pasted = "pasted-secret-value";
        using var discord = new FakeDiscord();

        var refusal = await Assert.ThrowsAsync<OptionsValidationException>(
            () => DiscordHost.StartAsync(discord, bot => bot.Commands<PingCommand>(), new Dictionary<string, string?>(StringComparer.Ordinal) { [key] = pasted }));

        Assert.StartsWith($"{key} {reason}", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(pasted, refusal.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, discord.Connections);
    }

    [Fact]
    public void ASecondCallIsRefusedNamingIt()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddDiscordBot(bot => bot.Commands<PingCommand>());

        var refusal = Assert.Throws<InvalidOperationException>(() => builder.AddDiscordBot(bot => bot.Commands<FindCommand>()));

        Assert.StartsWith("AddDiscordBot was called twice", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(nameof(CommandRegistration.Global))]
    [InlineData(nameof(CommandRegistration.Off))]
    public async Task AGuildIsNotNeededWhenCommandsAreNotRegisteredInOne(string registration)
    {
        using var discord = new FakeDiscord();
        await using var host = await DiscordHost.StartAsync(
            discord,
            bot => bot.Commands<PingCommand>(),
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [DiscordBotOptions.GuildIdKey] = null,
                [DiscordBotOptions.RegistrationKey] = registration,
            });

        await discord.WaitUntilConnectedAsync();

        Assert.Equal(1, discord.Connections);
    }

    public sealed class PingCommand : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("ping", "Answers with pong.")]
        public static string Ping() => "pong from the slash command";

        [SlashCommand("echo", "Answers with what was typed.")]
        public static string Echo(string words) => $"echoed {words}";
    }

    public sealed class FindCommand : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("find", "Finds a word.")]
        public static string Find([SlashCommandParameter(AutocompleteProviderType = typeof(WordSuggestions))] string word) => word;
    }

    public sealed class WordSuggestions : IAutocompleteProvider<AutocompleteInteractionContext>
    {
        public ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option, AutocompleteInteractionContext context) =>
            new([new ApplicationCommandOptionChoiceProperties($"suggested for {option.Value}", "apple")]);
    }

    public sealed class ApproveButton : ComponentInteractionModule<ButtonInteractionContext>
    {
        [ComponentInteraction("approve")]
        public static string Approve() => "approved by the button";
    }

    public sealed class ColourMenu : ComponentInteractionModule<StringMenuInteractionContext>
    {
        [ComponentInteraction("colour")]
        public string Pick() => $"picked {string.Join(" and ", Context.SelectedValues)}";
    }

    public sealed class ReviewerMenu : ComponentInteractionModule<UserMenuInteractionContext>
    {
        [ComponentInteraction("reviewer")]
        public string Pick() => $"asked {Context.SelectedValues.Single().Username}, {(Context.SelectedValues.Single() is GuildUser or GuildInteractionUser ? "a" : "no")} member";
    }

    public sealed class TeamMenu : ComponentInteractionModule<RoleMenuInteractionContext>
    {
        [ComponentInteraction("team")]
        public string Pick() => $"asked {Context.SelectedValues.Single().Name}";
    }

    public sealed class AudienceMenu : ComponentInteractionModule<MentionableMenuInteractionContext>
    {
        [ComponentInteraction("audience")]
        public string Pick() => $"told {string.Join(" and ", Context.SelectedValues.Select(picked => picked is Mentionable.User ? $"user {picked.Id}" : $"role {picked.Id}"))}";
    }

    public sealed class DestinationMenu : ComponentInteractionModule<ChannelMenuInteractionContext>
    {
        [ComponentInteraction("destination")]
        public string Pick() => $"posting in {Context.SelectedValues.Single().Id}";
    }

    public sealed class FeedbackModal : ComponentInteractionModule<ModalInteractionContext>
    {
        [ComponentInteraction("feedback")]
        public string Read() => $"read {Context.Components.OfType<Label>().Select(label => label.Component).OfType<TextInput>().Single().Value}";
    }
}
