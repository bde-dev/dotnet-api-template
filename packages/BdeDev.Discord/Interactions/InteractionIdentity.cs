using System.Diagnostics;
using System.Globalization;
using NetCord;

namespace BdeDev.Discord.Interactions;

internal static class InteractionIdentity
{
    public static string NameOf(Interaction interaction, char? customIdSeparator) => interaction switch
    {
        ApplicationCommandInteraction command => command.Data.Name,
        AutocompleteInteraction autocomplete => autocomplete.Data.Name,
        ComponentInteraction component => WithoutArguments(component.Data.CustomId, customIdSeparator),
        _ => KindOf(interaction),
    };

    public static string KindOf(Interaction interaction) => interaction switch
    {
        SlashCommandInteraction => "slash_command",
        UserCommandInteraction => "user_command",
        MessageCommandInteraction => "message_command",
        AutocompleteInteraction => "autocomplete",
        ButtonInteraction => "button",
        StringMenuInteraction or EntityMenuInteraction => "select",
        ModalInteraction => "modal",
        _ => "other",
    };

    public static ActivityTagsCollection TagsOf(Interaction interaction)
    {
        var tags = new ActivityTagsCollection
        {
            { "discord.interaction.id", Text(interaction.Id) },
            { "discord.interaction.kind", KindOf(interaction) },
            { "discord.user.id", Text(interaction.User.Id) },
            { "discord.channel.id", Text(interaction.Channel.Id) },
        };
        if (interaction.GuildId is { } guildId)
        {
            tags.Add("discord.guild.id", Text(guildId));
        }

        return tags;
    }

    private static string WithoutArguments(string customId, char? separator) =>
        separator is { } character ? customId.Split(character)[0] : customId;

    private static string Text(ulong id) => id.ToString(CultureInfo.InvariantCulture);
}
