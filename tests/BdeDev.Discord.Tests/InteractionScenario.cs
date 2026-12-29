using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using NetCord;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Tests;

public sealed record InteractionScenario(Func<Interaction, Task> Handle)
{
    public const string OptionValue = "seeded-option-value";
    public const string CustomIdArgument = "seeded-custom-id-argument";
    public const string SelectedValue = "seeded-selected-value";
    public const string ModalInput = "Seeded modal input";

    public static TheoryData<InteractionKind> EveryKind { get; } = [.. Enum.GetValues<InteractionKind>()];

    public static Task<DiscordHost> StartAsync(
        FakeDiscord discord,
        Func<Interaction, Task> handle,
        string logLevel = "Information",
        Action<IServiceCollection>? services = null,
        Action<IServiceCollection>? servicesBeforeTheBot = null,
        Action<DiscordBotModules>? alsoDeclare = null) =>
        DiscordHost.StartAsync(
            discord,
            bot =>
            {
                bot.Commands<ScenarioCommand>().Buttons<ScenarioButton>().SelectMenus<ScenarioMenu>().Modals<ScenarioModal>()
                    .UserMenus<ScenarioUserMenu>().RoleMenus<ScenarioRoleMenu>().MentionableMenus<ScenarioMentionableMenu>().ChannelMenus<ScenarioChannelMenu>();
                alsoDeclare?.Invoke(bot);
            },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["LOG_LEVEL"] = logLevel },
            collection =>
            {
                collection.AddSingleton(new InteractionScenario(handle));
                services?.Invoke(collection);
            },
            servicesBeforeTheBot);

    public static string NameOf(InteractionKind kind) => kind switch
    {
        InteractionKind.SlashCommand => "scenario-slash-command",
        InteractionKind.Button => "scenario-button",
        InteractionKind.Select => "scenario-select",
        InteractionKind.UserSelect => "scenario-user-select",
        InteractionKind.RoleSelect => "scenario-role-select",
        InteractionKind.MentionableSelect => "scenario-mentionable-select",
        InteractionKind.ChannelSelect => "scenario-channel-select",
        InteractionKind.Modal => "scenario-modal",
        _ => throw new UnreachableException(),
    };

    public static string KindTag(InteractionKind kind) => kind switch
    {
        InteractionKind.SlashCommand => "slash_command",
        InteractionKind.Button => "button",
        InteractionKind.Select or InteractionKind.UserSelect or InteractionKind.RoleSelect or InteractionKind.MentionableSelect or InteractionKind.ChannelSelect => "select",
        InteractionKind.Modal => "modal",
        _ => throw new UnreachableException(),
    };

    public static Task<SentInteraction> SendAsync(FakeDiscord discord, InteractionKind kind)
    {
        ArgumentNullException.ThrowIfNull(discord);
        return kind switch
        {
            InteractionKind.SlashCommand => discord.SlashCommandAsync(NameOf(kind), new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = OptionValue }),
            InteractionKind.Button => discord.ButtonAsync($"{NameOf(kind)}:{CustomIdArgument}"),
            InteractionKind.Select => discord.SelectMenuAsync(NameOf(kind), SelectedValue),
            InteractionKind.UserSelect => discord.UserMenuAsync(NameOf(kind)),
            InteractionKind.RoleSelect => discord.RoleMenuAsync(NameOf(kind)),
            InteractionKind.MentionableSelect => discord.MentionableMenuAsync(NameOf(kind)),
            InteractionKind.ChannelSelect => discord.ChannelMenuAsync(NameOf(kind)),
            InteractionKind.Modal => discord.ModalAsync(NameOf(kind), new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = ModalInput }),
            _ => throw new UnreachableException(),
        };
    }

    public static IReadOnlyList<DiscordRequest> SentAfterStart(FakeDiscord discord)
    {
        ArgumentNullException.ThrowIfNull(discord);
        return [.. discord.Requests.Except(discord.Registrations).Where(request => request.Path is not "/applications/@me")];
    }

    public static async Task<OtlpPayload.Span> FinishAsync(DiscordHost host, SentInteraction sent)
    {
        ArgumentNullException.ThrowIfNull(host);
        await OtlpReceiver.WaitForAsync(() => RootsOf(host, sent).Any(), FakeDiscord.Patience);
        await host.StopAndFlushAsync();
        return Assert.Single(RootsOf(host, sent));
    }

    private static IEnumerable<OtlpPayload.Span> RootsOf(DiscordHost host, SentInteraction sent) =>
        host.Telemetry.Spans.Where(span =>
            span.IsRoot
            && span.Attributes.TryGetValue("discord.interaction.id", out var id)
            && string.Equals(id, sent.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));

    public sealed class ScenarioCommand(InteractionScenario scenario) : ApplicationCommandModule<ApplicationCommandContext>
    {
        [SlashCommand("scenario-slash-command", "Runs the scenario.")]
        public Task RunAsync(string text) => text.Length > 0 ? scenario.Handle(Context.Interaction) : Task.CompletedTask;
    }

    public sealed class ScenarioButton(InteractionScenario scenario) : ComponentInteractionModule<ButtonInteractionContext>
    {
        [ComponentInteraction("scenario-button")]
        public Task RunAsync(string argument) => argument.Length > 0 ? scenario.Handle(Context.Interaction) : Task.CompletedTask;
    }

    public sealed class ScenarioMenu(InteractionScenario scenario) : ComponentInteractionModule<StringMenuInteractionContext>
    {
        [ComponentInteraction("scenario-select")]
        public Task RunAsync() => scenario.Handle(Context.Interaction);
    }

    public sealed class ScenarioUserMenu(InteractionScenario scenario) : ComponentInteractionModule<UserMenuInteractionContext>
    {
        [ComponentInteraction("scenario-user-select")]
        public Task RunAsync() => scenario.Handle(Context.Interaction);
    }

    public sealed class ScenarioRoleMenu(InteractionScenario scenario) : ComponentInteractionModule<RoleMenuInteractionContext>
    {
        [ComponentInteraction("scenario-role-select")]
        public Task RunAsync() => scenario.Handle(Context.Interaction);
    }

    public sealed class ScenarioMentionableMenu(InteractionScenario scenario) : ComponentInteractionModule<MentionableMenuInteractionContext>
    {
        [ComponentInteraction("scenario-mentionable-select")]
        public Task RunAsync() => scenario.Handle(Context.Interaction);
    }

    public sealed class ScenarioChannelMenu(InteractionScenario scenario) : ComponentInteractionModule<ChannelMenuInteractionContext>
    {
        [ComponentInteraction("scenario-channel-select")]
        public Task RunAsync() => scenario.Handle(Context.Interaction);
    }

    public sealed class ScenarioModal(InteractionScenario scenario) : ComponentInteractionModule<ModalInteractionContext>
    {
        [ComponentInteraction("scenario-modal")]
        public Task RunAsync() => scenario.Handle(Context.Interaction);
    }
}
