using NetCord;
using NetCord.JsonModels;

namespace BdeDev.Discord.Interactions;

internal static class PersonalText
{
    public static IReadOnlyList<string> In(Interaction interaction, char? customIdSeparator)
    {
        var json = ((IJsonModel<JsonInteraction>)interaction).JsonModel;
        return
        [
            .. Everything(json, customIdSeparator)
                .OfType<string>()
                .SelectMany(text => text.Split('\n', StringSplitOptions.TrimEntries).Append(text))
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(text => text.Length),
        ];
    }

    private static IEnumerable<string?> Everything(JsonInteraction json, char? customIdSeparator) =>
    [
        .. Names(json.User),
        .. Names(json.GuildUser),
        .. Texts(json.Message),
        .. Inputs(json.Data, customIdSeparator),
        json.Channel?.Name,
    ];

    private static IEnumerable<string?> Names(JsonUser? user) =>
        user is null ? [] : [user.Username, user.GlobalName, user.Email];

    private static IEnumerable<string?> Names(JsonGuildUser? member) =>
        member is null ? [] : [member.Nickname, .. Names(member.User)];

    private static IEnumerable<string?> Texts(JsonMessage? message) =>
        message is null ? [] : [message.Content, .. Names(message.Author)];

    private static IEnumerable<string?> Inputs(JsonInteractionData? data, char? customIdSeparator) =>
        data is null
            ? []
            :
            [
                .. CustomIdArguments(data.CustomId, customIdSeparator),
                .. (data.Options ?? []).SelectMany(OptionValues),
                .. data.SelectedValues ?? [],
                .. (data.Components ?? []).SelectMany(ComponentValues),
                .. Resolved(data.ResolvedData),
            ];

    private static IEnumerable<string?> CustomIdArguments(string? customId, char? separator) =>
        customId is not null && separator is { } character ? customId.Split(character).Skip(1) : [];

    private static IEnumerable<string?> OptionValues(JsonApplicationCommandInteractionDataOption option) =>
        [option.Value, .. (option.Options ?? []).SelectMany(OptionValues)];

    private static IEnumerable<string?> ComponentValues(JsonComponent component) => component switch
    {
        JsonActionRowComponent row => (row.Components ?? []).SelectMany(ComponentValues),
        JsonLabelComponent label => ComponentValues(label.Component),
        JsonTextInputComponent input => [input.Value],
        JsonStringMenuComponent menu => menu.SelectedValues ?? [],
        JsonRadioGroupComponent radio => [radio.SelectedValue],
        JsonCheckboxGroupComponent checkboxes => checkboxes.CheckedValues ?? [],
        _ => [],
    };

    private static IEnumerable<string?> Resolved(JsonInteractionResolvedData? resolved) =>
        resolved is null
            ? []
            :
            [
                .. (resolved.Users?.Values ?? Enumerable.Empty<JsonUser>()).SelectMany(Names),
                .. (resolved.GuildUsers?.Values ?? Enumerable.Empty<JsonGuildUser>()).SelectMany(Names),
                .. (resolved.Roles?.Values ?? Enumerable.Empty<JsonRole>()).Select(role => role.Name),
                .. (resolved.Channels?.Values ?? Enumerable.Empty<JsonChannel>()).Select(channel => channel.Name),
                .. (resolved.Messages?.Values ?? Enumerable.Empty<JsonMessage>()).SelectMany(Texts),
                .. (resolved.Attachments?.Values ?? Enumerable.Empty<JsonAttachment>()).Select(attachment => attachment.FileName),
            ];
}
