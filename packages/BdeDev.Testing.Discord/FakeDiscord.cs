using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using NetCord.Gateway.Compression;
using NetCord.Hosting.Gateway;
using NetCord.Rest;

namespace BdeDev.Testing.Discord;

/// <summary>
/// Discord faked in process: a gateway the bot connects to and a REST API that records every request it sends.
/// Give it to the bot with <see cref="DiscordExtensions.UseDiscord"/>, send what a person would do, and read what the bot answered.
/// It refuses a registration that breaks Discord's limits on names and descriptions, as Discord does: whole, so no command of the
/// bot's is new. Every interaction sent after that throws and names the limit.
/// One fake serves one bot, and is disposed after the bot's host.
/// </summary>
public sealed class FakeDiscord : IDisposable
{
    /// <summary>The bot's application id.</summary>
    public const ulong ApplicationId = 123456789012345678;

    /// <summary>The guild every interaction comes from, and the one <c>Discord:GuildId</c> is set to.</summary>
    public const ulong GuildId = 223456789012345678;

    /// <summary>The channel every interaction comes from.</summary>
    public const ulong ChannelId = 323456789012345678;

    /// <summary>The person who acts unless a call names another.</summary>
    public const ulong UserId = 423456789012345678;

    /// <summary>The user name of <see cref="UserId"/>.</summary>
    public const string UserName = "seeded-user-name";

    /// <summary>The display name of <see cref="UserId"/>.</summary>
    public const string DisplayName = "Seeded Display Name";

    /// <summary>The nickname <see cref="UserId"/> has in the guild.</summary>
    public const string Nickname = "Seeded Nickname";

    /// <summary>The name of <see cref="ChannelId"/>.</summary>
    public const string ChannelName = "seeded-channel-name";

    /// <summary>The user a user or mentionable menu picks.</summary>
    public const ulong PickedUserId = 523456789012345678;

    /// <summary>The role a role or mentionable menu picks.</summary>
    public const ulong PickedRoleId = 623456789012345678;

    /// <summary>The channel a channel menu picks.</summary>
    public const ulong PickedChannelId = 723456789012345678;

    /// <summary>The user name of <see cref="PickedUserId"/>.</summary>
    public const string PickedUserName = "picked-user-name";

    /// <summary>The display name of <see cref="PickedUserId"/>.</summary>
    public const string PickedDisplayName = "Picked Display Name";

    /// <summary>The nickname <see cref="PickedUserId"/> has in the guild.</summary>
    public const string PickedNickname = "Picked Nickname";

    /// <summary>The name of <see cref="PickedRoleId"/>.</summary>
    public const string PickedRoleName = "picked-role-name";

    /// <summary>The name of <see cref="PickedChannelId"/>.</summary>
    public const string PickedChannelName = "picked-channel-name";

    /// <summary>The text of the message a button or menu sits on.</summary>
    public const string MessageText = "Seeded message text";

    /// <summary>How long a wait lasts before it fails.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan _betweenLooks = TimeSpan.FromMilliseconds(20);
    private static readonly string _globalCommandsPath = $"/applications/{ApplicationId}/commands";
    private static readonly string _guildCommandsPath = $"/applications/{ApplicationId}/guilds/{GuildId}/commands";

    private readonly FakeDiscordApi _api = new();
    private readonly FakeGateway _gateway = new();
    private ulong _lastInteraction = 700;

    /// <summary>A well-formed token for <see cref="ApplicationId"/> that belongs to no bot.</summary>
    public static string BotToken { get; } =
        $"{Convert.ToBase64String(Encoding.UTF8.GetBytes(InteractionPayload.Id(ApplicationId)))}.offline.seeded-bot-token";

    /// <summary>An address on the fake that answers any request, for a handler that calls another service.</summary>
    public Uri OutboundAddress => new(_api.Address, "outbound");

    /// <summary>Every request the bot has sent, in order.</summary>
    public IReadOnlyList<DiscordRequest> Requests => _api.Requests;

    /// <summary>The names on the application's global command list now.</summary>
    public IReadOnlyList<string> GlobalCommands => _api.CommandsAt(_globalCommandsPath);

    /// <summary>The names on the guild's command list now.</summary>
    public IReadOnlyList<string> GuildCommands => _api.CommandsAt(_guildCommandsPath);

    /// <summary>The requests that wrote a command list, the global one or a guild's.</summary>
    public IReadOnlyList<DiscordRequest> Registrations =>
        [.. Requests.Where(FakeDiscordApi.IsRegistration)];

    /// <summary>The requests about messages in a channel outside any interaction: posts, edits, reads and deletions.</summary>
    public IReadOnlyList<DiscordRequest> ChannelMessages =>
        [.. Requests.Where(FakeDiscordApi.IsChannelMessage)];

    /// <summary>How many times the bot has opened the gateway.</summary>
    public int Connections => _gateway.Connections;

    /// <summary>How many heartbeats the bot has sent.</summary>
    public int Heartbeats => _gateway.Heartbeats;

    /// <summary>How many times the bot has asked for a new session.</summary>
    public int Identifies => _gateway.Identifies;

    /// <summary>How many times the bot has asked to resume a session.</summary>
    public int Resumes => _gateway.Resumes;

    /// <summary>The heartbeat interval the next connection is told.</summary>
    public TimeSpan HeartbeatInterval
    {
        get => _gateway.HeartbeatInterval;
        set => _gateway.HeartbeatInterval = value;
    }

    /// <summary>Whether heartbeats are acknowledged; true unless set.</summary>
    public bool AcknowledgesHeartbeats
    {
        get => _gateway.AcknowledgesHeartbeats;
        set => _gateway.AcknowledgesHeartbeats = value;
    }

    /// <summary>Whether a session the bot asks for waits for <see cref="ReleaseSession"/>.</summary>
    public bool HoldsSessions
    {
        get => _gateway.HoldsSessions;
        set => _gateway.HoldsSessions = value;
    }

    /// <summary>Whether a resume is refused, so the bot has to identify again.</summary>
    public bool RefusesResumes
    {
        get => _gateway.RefusesResumes;
        set => _gateway.RefusesResumes = value;
    }

    /// <summary>Whether a command registration is cut off before it is answered.</summary>
    public bool RegistrationUnreachable
    {
        get => _api.RegistrationUnreachable;
        set => _api.RegistrationUnreachable = value;
    }

    /// <summary>Whether opening the gateway fails.</summary>
    public bool GatewayUnreachable
    {
        get => _gateway.Unreachable;
        set => _gateway.Unreachable = value;
    }

    /// <summary>The Interactions Endpoint URL on the application's own record, null for none. The fake still sends every interaction over the gateway.</summary>
    public string? InteractionsEndpointUrl
    {
        get => _api.InteractionsEndpointUrl;
        set => _api.InteractionsEndpointUrl = value;
    }

    /// <summary>How long the first answer to an interaction takes to be accepted.</summary>
    public TimeSpan ReplyDelay
    {
        get => _api.ReplyDelay;
        set => _api.ReplyDelay = value;
    }

    /// <summary>Puts commands on the application's global list, as another program would have.</summary>
    /// <param name="names">The commands' names.</param>
    public void HoldGlobalCommands(params IEnumerable<string> names) => _api.HoldCommands(_globalCommandsPath, names);

    /// <summary>Refuses every command registration.</summary>
    /// <param name="status">The status it is refused with.</param>
    public void RefuseRegistration(HttpStatusCode status) => _api.RegistrationRefusal = status;

    /// <summary>Refuses command registration in a guild alone.</summary>
    /// <param name="status">The status it is refused with.</param>
    public void RefuseGuildRegistration(HttpStatusCode status) => _api.GuildRegistrationRefusal = status;

    /// <summary>Refuses to show the application's own record.</summary>
    /// <param name="status">The status it is refused with.</param>
    public void RefuseApplicationRecord(HttpStatusCode status) => _api.ApplicationRecordRefusal = status;

    /// <summary>Refuses the first answer to every interaction.</summary>
    /// <param name="status">The status it is refused with.</param>
    public void RefuseReplies(HttpStatusCode status) => _api.ReplyRefusal = status;

    /// <summary>Refuses every answer after the first: edits and follow-up messages.</summary>
    /// <param name="status">The status it is refused with.</param>
    /// <param name="times">How many are refused before they are accepted again; all of them unless given.</param>
    public void RefuseFollowUps(HttpStatusCode status, int times = int.MaxValue) => _api.RefuseFollowUps(status, times);

    /// <summary>Rejects the bot's token from now on, on the gateway and the REST API.</summary>
    public void RejectToken()
    {
        _api.RejectsToken = true;
        _gateway.RejectsToken = true;
    }

    /// <summary>Closes the gateway connection from Discord's side.</summary>
    /// <param name="status">The close code.</param>
    /// <param name="description">The reason given.</param>
    public void CloseGateway(int status, string description) => _gateway.Close(status, description);

    /// <summary>Asks the bot to reconnect.</summary>
    public void RequestReconnect() => _gateway.RequestReconnect();

    /// <summary>Invalidates the bot's session on the open connection.</summary>
    /// <param name="resumable">Whether the bot may resume it.</param>
    public void InvalidateSession(bool resumable) => _gateway.InvalidateSession(resumable);

    /// <summary>Drops the gateway connection with no close code.</summary>
    public void DropGateway() => _gateway.Close(status: null, description: null);

    /// <summary>Accepts the session held by <see cref="HoldsSessions"/>, and holds no more.</summary>
    public void ReleaseSession() => _gateway.ReleaseSession();

    /// <summary>Waits until the bot holds a ready session; every interaction waits for this itself.</summary>
    public Task WaitUntilConnectedAsync() => _gateway.ReadyConnectionAsync();

    /// <summary>Runs a slash command.</summary>
    /// <param name="name">The command's name.</param>
    /// <param name="options">The text options typed, by name.</param>
    public Task<SentInteraction> SlashCommandAsync(string name, IReadOnlyDictionary<string, string>? options = null) =>
        SendAsync(sent => InteractionPayload.SlashCommand(sent, name, options ?? new Dictionary<string, string>(StringComparer.Ordinal)));

    /// <summary>Asks for suggestions while an option is typed.</summary>
    /// <param name="command">The command's name.</param>
    /// <param name="option">The option being typed.</param>
    /// <param name="typed">What has been typed so far.</param>
    public Task<SentInteraction> AutocompleteAsync(string command, string option, string typed) =>
        SendAsync(sent => InteractionPayload.Autocomplete(sent, command, option, typed));

    /// <summary>Presses a button.</summary>
    /// <param name="customId">The button's custom id, as <see cref="DiscordRequest.Components"/> reads it.</param>
    /// <param name="inGuild">False for a press in a direct message.</param>
    /// <param name="pressedBy">The person who presses it.</param>
    public Task<SentInteraction> ButtonAsync(string customId, bool inGuild = true, ulong pressedBy = UserId) =>
        SendAsync(sent => InteractionPayload.PressedBy(inGuild ? InteractionPayload.Button(sent, customId) : InteractionPayload.InDirectMessage(InteractionPayload.Button(sent, customId)), pressedBy));

    /// <summary>Picks from a text select menu.</summary>
    /// <param name="customId">The menu's custom id.</param>
    /// <param name="values">The values picked.</param>
    public Task<SentInteraction> SelectMenuAsync(string customId, params IEnumerable<string> values) =>
        SendAsync(sent => InteractionPayload.SelectMenu(sent, customId, values));

    /// <summary>Picks <see cref="PickedUserId"/> from a user menu.</summary>
    /// <param name="customId">The menu's custom id.</param>
    /// <param name="inGuild">False for a pick in a direct message.</param>
    public Task<SentInteraction> UserMenuAsync(string customId, bool inGuild = true) =>
        SendAsync(sent => inGuild ? InteractionPayload.UserMenu(sent, customId) : InteractionPayload.InDirectMessage(InteractionPayload.UserMenu(sent, customId)));

    /// <summary>Picks <see cref="PickedRoleId"/> from a role menu.</summary>
    /// <param name="customId">The menu's custom id.</param>
    public Task<SentInteraction> RoleMenuAsync(string customId) =>
        SendAsync(sent => InteractionPayload.RoleMenu(sent, customId));

    /// <summary>Picks <see cref="PickedUserId"/> and <see cref="PickedRoleId"/> from a mentionable menu.</summary>
    /// <param name="customId">The menu's custom id.</param>
    public Task<SentInteraction> MentionableMenuAsync(string customId) =>
        SendAsync(sent => InteractionPayload.MentionableMenu(sent, customId));

    /// <summary>Picks <see cref="PickedChannelId"/> from a channel menu.</summary>
    /// <param name="customId">The menu's custom id.</param>
    public Task<SentInteraction> ChannelMenuAsync(string customId) =>
        SendAsync(sent => InteractionPayload.ChannelMenu(sent, customId));

    /// <summary>Submits a modal.</summary>
    /// <param name="customId">The modal's custom id.</param>
    /// <param name="inputs">What was typed, by each text input's custom id.</param>
    public Task<SentInteraction> ModalAsync(string customId, IReadOnlyDictionary<string, string> inputs) =>
        SendAsync(sent => InteractionPayload.Modal(sent, customId, inputs));

    /// <summary>Everything the bot has sent about an interaction so far: the first answer, its edits and the follow-up messages.</summary>
    /// <param name="sent">The interaction the bot answers.</param>
    public IReadOnlyList<DiscordRequest> RepliesTo(SentInteraction sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        return [.. Requests.Where(request => string.Equals(request.Path, sent.CallbackPath, StringComparison.Ordinal) || request.Path.StartsWith(sent.FollowUpPath, StringComparison.Ordinal))];
    }

    /// <summary>The bot's first answer to an interaction, a deferral included, once it has arrived.</summary>
    /// <param name="sent">The interaction the bot answers.</param>
    /// <exception cref="TimeoutException">No answer arrived within <see cref="Patience"/>.</exception>
    public Task<DiscordRequest> ReplyToAsync(SentInteraction sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        return FirstAsync(() => RepliesTo(sent), _ => true, $"The bot sent no reply to interaction {sent.Id}");
    }

    /// <summary>The first answer to an interaction that shows a person something, so the one after a deferral, once it has arrived.</summary>
    /// <param name="sent">The interaction the bot answers.</param>
    /// <exception cref="TimeoutException">No such answer arrived within <see cref="Patience"/>.</exception>
    public Task<DiscordRequest> AnswerToAsync(SentInteraction sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        return FirstAsync(
            () => RepliesTo(sent),
            reply => reply.Text.Length > 0 || reply.Components.Count > 0,
            $"The bot showed nothing in answer to interaction {sent.Id}");
    }

    /// <summary>The first recorded request that <paramref name="wanted"/> accepts, once it has arrived.</summary>
    /// <param name="wanted">Picks the request.</param>
    /// <exception cref="TimeoutException">No such request arrived within <see cref="Patience"/>.</exception>
    public Task<DiscordRequest> RequestAsync(Func<DiscordRequest, bool> wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        return FirstAsync(() => Requests, wanted, "The bot sent no such request");
    }

    /// <summary>Stops the REST API.</summary>
    public void Dispose() => _api.Dispose();

    internal void Impersonate(GatewayClientOptions options)
    {
        options.WebSocketConnectionProvider = _gateway;
        options.Compression = new UncompressedGatewayCompression();
        options.RestClientConfiguration = new RestClientConfiguration
        {
            RequestHandler = new RestRequestHandler(new LoopbackTransport(_api.Address)),
        };
    }

    private static async Task<DiscordRequest> FirstAsync(Func<IReadOnlyList<DiscordRequest>> requests, Func<DiscordRequest, bool> wanted, string missing)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            if (requests().FirstOrDefault(wanted) is { } found)
            {
                return found;
            }

            if (Stopwatch.GetElapsedTime(started) > Patience)
            {
                throw new TimeoutException($"{missing} within {Patience}.");
            }

            await Task.Delay(_betweenLooks);
        }
    }

    private async Task<SentInteraction> SendAsync(Func<SentInteraction, JsonObject> payload)
    {
        var connection = await _gateway.ReadyConnectionAsync();
        if (_api.BrokenCommandRules is { Count: > 0 } broken)
        {
            throw new InvalidOperationException($"Discord refuses the bot's commands, all of them, so nobody could do this: {string.Join("; ", broken)}.");
        }

        var id = Interlocked.Increment(ref _lastInteraction);
        var sent = new SentInteraction(id, $"seeded-interaction-token-{id}");
        connection.Dispatch("INTERACTION_CREATE", payload(sent));
        return sent;
    }
}
