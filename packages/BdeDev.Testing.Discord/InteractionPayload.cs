using System.Text.Json.Nodes;

namespace BdeDev.Testing.Discord;

internal static class InteractionPayload
{
    private const int ApplicationCommand = 2;
    private const int MessageComponent = 3;
    private const int ApplicationCommandAutocomplete = 4;
    private const int ModalSubmit = 5;
    private const int StringOption = 3;
    private const int DirectMessageChannel = 1;
    private const int DirectMessageContext = 1;
    private const int ButtonComponent = 2;
    private const int StringMenuComponent = 3;
    private const int TextInputComponent = 4;
    private const int UserMenuComponent = 5;
    private const int RoleMenuComponent = 6;
    private const int MentionableMenuComponent = 7;
    private const int ChannelMenuComponent = 8;
    private const int LabelComponent = 18;

    public static JsonObject SlashCommand(SentInteraction sent, string name, IEnumerable<KeyValuePair<string, string>> options) =>
        Interaction(sent, ApplicationCommand, new JsonObject
        {
            ["id"] = "1",
            ["name"] = name,
            ["type"] = 1,
            ["options"] = new JsonArray([.. options.Select(option => new JsonObject { ["name"] = option.Key, ["type"] = StringOption, ["value"] = option.Value })]),
        });

    public static JsonObject Autocomplete(SentInteraction sent, string command, string option, string typed) =>
        Interaction(sent, ApplicationCommandAutocomplete, new JsonObject
        {
            ["id"] = "1",
            ["name"] = command,
            ["type"] = 1,
            ["options"] = new JsonArray(new JsonObject { ["name"] = option, ["type"] = StringOption, ["value"] = typed, ["focused"] = true }),
        });

    public static JsonObject Button(SentInteraction sent, string customId) =>
        OnMessage(Interaction(sent, MessageComponent, new JsonObject { ["custom_id"] = customId, ["component_type"] = ButtonComponent }));

    public static JsonObject SelectMenu(SentInteraction sent, string customId, IEnumerable<string> values) =>
        OnMessage(Interaction(sent, MessageComponent, new JsonObject
        {
            ["custom_id"] = customId,
            ["component_type"] = StringMenuComponent,
            ["values"] = new JsonArray([.. values.Select(value => JsonValue.Create(value))]),
        }));

    public static JsonObject UserMenu(SentInteraction sent, string customId) =>
        EntityMenu(sent, customId, UserMenuComponent, [FakeDiscord.PickedUserId], PickedUser());

    public static JsonObject RoleMenu(SentInteraction sent, string customId) =>
        EntityMenu(sent, customId, RoleMenuComponent, [FakeDiscord.PickedRoleId], new JsonObject { ["roles"] = PickedRole() });

    public static JsonObject MentionableMenu(SentInteraction sent, string customId)
    {
        var resolved = PickedUser();
        resolved["roles"] = PickedRole();
        return EntityMenu(sent, customId, MentionableMenuComponent, [FakeDiscord.PickedUserId, FakeDiscord.PickedRoleId], resolved);
    }

    public static JsonObject ChannelMenu(SentInteraction sent, string customId) =>
        EntityMenu(sent, customId, ChannelMenuComponent, [FakeDiscord.PickedChannelId], new JsonObject
        {
            ["channels"] = new JsonObject { [Id(FakeDiscord.PickedChannelId)] = GuildChannel(FakeDiscord.PickedChannelId, FakeDiscord.PickedChannelName) },
        });

    public static JsonObject Modal(SentInteraction sent, string customId, IEnumerable<KeyValuePair<string, string>> inputs) =>
        Interaction(sent, ModalSubmit, new JsonObject
        {
            ["custom_id"] = customId,
            ["components"] = new JsonArray([.. inputs.Select((input, index) => Label(index, input.Key, input.Value))]),
        });

    public static JsonObject InDirectMessage(JsonObject interaction)
    {
        foreach (var guildOnly in new[] { "guild_id", "guild", "guild_locale", "member" })
        {
            interaction.Remove(guildOnly);
        }

        (interaction["data"]?["resolved"] as JsonObject)?.Remove("members");
        interaction["user"] = Person();
        interaction["channel"] = new JsonObject { ["id"] = Id(FakeDiscord.ChannelId), ["type"] = DirectMessageChannel, ["recipients"] = new JsonArray(Person()) };
        interaction["authorizing_integration_owners"] = new JsonObject { ["0"] = "0" };
        interaction["context"] = DirectMessageContext;
        return interaction;
    }

    public static JsonObject PressedBy(JsonObject interaction, ulong userId)
    {
        var person = (interaction["member"]?["user"] ?? interaction["user"])!;
        person["id"] = Id(userId);
        return interaction;
    }

    public static JsonObject Message(string content) => new()
    {
        ["id"] = "900",
        ["channel_id"] = Id(FakeDiscord.ChannelId),
        ["author"] = Person(),
        ["content"] = content,
        ["timestamp"] = "2026-01-01T00:00:00+00:00",
        ["edited_timestamp"] = null,
        ["tts"] = false,
        ["mention_everyone"] = false,
        ["mentions"] = new JsonArray(),
        ["mention_roles"] = new JsonArray(),
        ["attachments"] = new JsonArray(),
        ["embeds"] = new JsonArray(),
        ["pinned"] = false,
        ["type"] = 0,
        ["components"] = new JsonArray(),
    };

    public static string Id(ulong id) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{id}");

    private static JsonObject OnMessage(JsonObject interaction)
    {
        interaction["message"] = Message(FakeDiscord.MessageText);
        return interaction;
    }

    private static JsonObject Label(int index, string customId, string value) => new()
    {
        ["type"] = LabelComponent,
        ["id"] = (index * 2) + 1,
        ["component"] = new JsonObject
        {
            ["type"] = TextInputComponent,
            ["id"] = (index * 2) + 2,
            ["custom_id"] = customId,
            ["value"] = value,
        },
    };

    private static JsonObject EntityMenu(SentInteraction sent, string customId, int component, IReadOnlyList<ulong> picked, JsonObject resolved) =>
        OnMessage(Interaction(sent, MessageComponent, new JsonObject
        {
            ["custom_id"] = customId,
            ["component_type"] = component,
            ["values"] = new JsonArray([.. picked.Select(id => JsonValue.Create(Id(id)))]),
            ["resolved"] = resolved,
        }));

    private static JsonObject PickedUser() => new()
    {
        ["users"] = new JsonObject { [Id(FakeDiscord.PickedUserId)] = User(FakeDiscord.PickedUserId, FakeDiscord.PickedUserName, FakeDiscord.PickedDisplayName) },
        ["members"] = new JsonObject { [Id(FakeDiscord.PickedUserId)] = Membership(FakeDiscord.PickedNickname) },
    };

    private static JsonObject PickedRole() => new()
    {
        [Id(FakeDiscord.PickedRoleId)] = new JsonObject
        {
            ["id"] = Id(FakeDiscord.PickedRoleId),
            ["name"] = FakeDiscord.PickedRoleName,
            ["color"] = 0,
            ["colors"] = new JsonObject { ["primary_color"] = 0, ["secondary_color"] = null, ["tertiary_color"] = null },
            ["hoist"] = false,
            ["position"] = 1,
            ["permissions"] = "0",
            ["managed"] = false,
            ["mentionable"] = true,
            ["flags"] = 0,
        },
    };

    private static JsonObject GuildChannel(ulong id, string name) => new()
    {
        ["id"] = Id(id),
        ["type"] = 0,
        ["guild_id"] = Id(FakeDiscord.GuildId),
        ["name"] = name,
        ["position"] = 0,
        ["permission_overwrites"] = new JsonArray(),
    };

    private static JsonObject Membership(string nickname) => new()
    {
        ["nick"] = nickname,
        ["roles"] = new JsonArray(),
        ["joined_at"] = "2026-01-01T00:00:00+00:00",
        ["deaf"] = false,
        ["mute"] = false,
        ["flags"] = 0,
        ["permissions"] = "0",
    };

    private static JsonObject Member()
    {
        var member = Membership(FakeDiscord.Nickname);
        member["user"] = Person();
        return member;
    }

    private static JsonObject Person() => User(FakeDiscord.UserId, FakeDiscord.UserName, FakeDiscord.DisplayName);

    private static JsonObject User(ulong id, string userName, string displayName) => new()
    {
        ["id"] = Id(id),
        ["username"] = userName,
        ["discriminator"] = "0",
        ["global_name"] = displayName,
        ["avatar"] = null,
    };

    private static JsonObject Interaction(SentInteraction sent, int type, JsonObject data) => new()
    {
        ["id"] = Id(sent.Id),
        ["application_id"] = Id(FakeDiscord.ApplicationId),
        ["type"] = type,
        ["data"] = data,
        ["guild_id"] = Id(FakeDiscord.GuildId),
        ["guild"] = new JsonObject { ["id"] = Id(FakeDiscord.GuildId), ["features"] = new JsonArray(), ["locale"] = "en-GB" },
        ["channel_id"] = Id(FakeDiscord.ChannelId),
        ["channel"] = GuildChannel(FakeDiscord.ChannelId, FakeDiscord.ChannelName),
        ["member"] = Member(),
        ["token"] = sent.Token,
        ["version"] = 1,
        ["app_permissions"] = "0",
        ["locale"] = "en-GB",
        ["guild_locale"] = "en-GB",
        ["entitlements"] = new JsonArray(),
        ["authorizing_integration_owners"] = new JsonObject { ["0"] = Id(FakeDiscord.GuildId) },
        ["context"] = 0,
        ["attachment_size_limit"] = 1000,
    };
}
