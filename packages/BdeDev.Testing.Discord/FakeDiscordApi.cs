using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace BdeDev.Testing.Discord;

internal sealed class FakeDiscordApi : IDisposable
{
    private const string VersionPrefix = "/api/v10";
    private const string ApplicationRecordPath = "/applications/@me";
    private const int MissingAccess = 50001;
    private const int InvalidFormBody = 50035;

    private readonly HttpListener _listener = new();
    private readonly Lock _gate = new();
    private readonly List<DiscordRequest> _requests = [];
    private readonly Dictionary<string, JsonArray> _commandLists = [with(StringComparer.Ordinal)];
    private readonly HashSet<string> _answered = [with(StringComparer.Ordinal)];
    private HttpStatusCode _followUpRefusal;
    private int _followUpsToRefuse;
    private int _lastCommandId = 500;
    private IReadOnlyList<string> _brokenCommandRules = [];

    public FakeDiscordApi()
    {
        Address = new Uri($"http://127.0.0.1:{FreePort()}/");
        _listener.Prefixes.Add(Address.AbsoluteUri);
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    public Uri Address { get; }

    public bool RejectsToken { get; set; }

    public HttpStatusCode? RegistrationRefusal { get; set; }

    public HttpStatusCode? GuildRegistrationRefusal { get; set; }

    public bool RegistrationUnreachable { get; set; }

    public HttpStatusCode? ReplyRefusal { get; set; }

    public HttpStatusCode? ApplicationRecordRefusal { get; set; }

    public string? InteractionsEndpointUrl { get; set; }

    public TimeSpan ReplyDelay { get; set; }

    public IReadOnlyList<DiscordRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public IReadOnlyList<string> BrokenCommandRules
    {
        get
        {
            lock (_gate)
            {
                return _brokenCommandRules;
            }
        }
    }

    public IReadOnlyList<string> CommandsAt(string path)
    {
        lock (_gate)
        {
            return _commandLists.TryGetValue(path, out var commands) ? [.. commands.Select(command => (string?)command?["name"] ?? "")] : [];
        }
    }

    public void HoldCommands(string path, IEnumerable<string> names)
    {
        lock (_gate)
        {
            _commandLists[path] = Registered([.. names.Select(name => new JsonObject { ["name"] = name, ["description"] = name })]);
        }
    }

    public void RefuseFollowUps(HttpStatusCode status, int times)
    {
        lock (_gate)
        {
            _followUpRefusal = status;
            _followUpsToRefuse = times;
        }
    }

    public void Dispose() => _listener.Close();

    internal static bool IsRegistration(DiscordRequest request) =>
        request.Method is not "GET" && request.Path.EndsWith("/commands", StringComparison.Ordinal);

    internal static bool IsChannelMessage(DiscordRequest request) =>
        request.Path.StartsWith("/channels/", StringComparison.Ordinal) && request.Path.Contains("/messages", StringComparison.Ordinal);

    private static async Task CutOffMidResponseAsync(HttpListenerResponse response)
    {
        response.ContentLength64 = 2;
        await response.OutputStream.WriteAsync("["u8.ToArray());
        response.Abort();
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static string PathWithoutVersion(Uri? url)
    {
        var path = url?.AbsolutePath ?? "";
        return path.StartsWith(VersionPrefix, StringComparison.Ordinal) ? path[VersionPrefix.Length..] : path;
    }

    private static Answer Refused(HttpStatusCode status, string message, int code = 0) =>
        new(status, new JsonObject { ["message"] = message, ["code"] = code }.ToJsonString());

    private async Task AcceptAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
            var request = new DiscordRequest(context.Request.HttpMethod, PathWithoutVersion(context.Request.Url), await reader.ReadToEndAsync());
            lock (_gate)
            {
                _requests.Add(request);
            }

            if (request.Path.EndsWith("/callback", StringComparison.Ordinal))
            {
                await Task.Delay(ReplyDelay);
            }

            if (RegistrationUnreachable && IsRegistration(request))
            {
                await CutOffMidResponseAsync(context.Response);
                return;
            }

            var answer = AnswerTo(request);
            context.Response.StatusCode = (int)answer.Status;
            context.Response.ContentType = "application/json";
            if (answer.Body.Length > 0)
            {
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer.Body));
            }

            context.Response.Close();
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
        {
            context.Response.Abort();
        }
    }

    private Answer AnswerTo(DiscordRequest request) => request.Path switch
    {
        _ when RejectsToken => Refused(HttpStatusCode.Unauthorized, "401: Unauthorized"),
        var path when path.EndsWith("/callback", StringComparison.Ordinal) && ReplyRefusal is { } refusal => Refused(refusal, "The fake refuses replies."),
        var path when path.StartsWith("/webhooks/", StringComparison.Ordinal) && RefusalOfThisFollowUp() is { } refusal => Refused(refusal, "The fake refuses follow-ups."),
        var path when path.EndsWith("/callback", StringComparison.Ordinal) => IsFirstAnswer(path)
            ? new Answer(HttpStatusCode.NoContent, "")
            : Refused(HttpStatusCode.BadRequest, "Interaction has already been acknowledged."),
        var path when path.StartsWith("/webhooks/", StringComparison.Ordinal) => new Answer(HttpStatusCode.OK, InteractionPayload.Message("").ToJsonString()),
        _ when IsChannelMessage(request) => new Answer(HttpStatusCode.OK, InteractionPayload.Message("").ToJsonString()),
        var path when path.EndsWith("/commands", StringComparison.Ordinal) => AnswerAboutCommands(request),
        ApplicationRecordPath => ApplicationRecordRefusal is { } refusal
            ? Refused(refusal, "The fake refuses the application's record.")
            : new Answer(HttpStatusCode.OK, ApplicationRecord().ToJsonString()),
        _ => new Answer(HttpStatusCode.OK, "{}"),
    };

    private JsonObject ApplicationRecord() => new()
    {
        ["id"] = InteractionPayload.Id(FakeDiscord.ApplicationId),
        ["name"] = "bot",
        ["icon"] = null,
        ["description"] = "",
        ["bot_public"] = false,
        ["bot_require_code_grant"] = false,
        ["verify_key"] = "",
        ["team"] = null,
        ["flags"] = 0,
        ["interactions_endpoint_url"] = InteractionsEndpointUrl,
    };

    private bool IsFirstAnswer(string callbackPath)
    {
        lock (_gate)
        {
            return _answered.Add(callbackPath);
        }
    }

    private HttpStatusCode? RefusalOfThisFollowUp()
    {
        lock (_gate)
        {
            if (_followUpsToRefuse == 0)
            {
                return null;
            }

            _followUpsToRefuse--;
            return _followUpRefusal;
        }
    }

    private HttpStatusCode? RefusalOf(DiscordRequest registration) =>
        registration.Path.Contains("/guilds/", StringComparison.Ordinal) ? GuildRegistrationRefusal ?? RegistrationRefusal : RegistrationRefusal;

    private Answer AnswerAboutCommands(DiscordRequest request)
    {
        if (IsRegistration(request) && RefusalOf(request) is { } refusal)
        {
            return Refused(refusal, "Missing Access", MissingAccess);
        }

        lock (_gate)
        {
            if (request.Method is "PUT")
            {
                _brokenCommandRules = CommandRules.Broken(request.Body);
                if (_brokenCommandRules.Count > 0)
                {
                    return Refused(HttpStatusCode.BadRequest, "Invalid Form Body", InvalidFormBody);
                }

                _commandLists[request.Path] = Registered(JsonNode.Parse(request.Body)?.AsArray() ?? []);
            }

            return new Answer(HttpStatusCode.OK, _commandLists.TryGetValue(request.Path, out var commands) ? commands.ToJsonString() : "[]");
        }
    }

    private JsonArray Registered(JsonArray commands)
    {
        foreach (var command in commands.OfType<JsonObject>())
        {
            command["id"] = (++_lastCommandId).ToString(CultureInfo.InvariantCulture);
            command["application_id"] = InteractionPayload.Id(FakeDiscord.ApplicationId);
            command["version"] = "1";
            command["default_member_permissions"] = null;
            command["type"] ??= 1;
        }

        return commands;
    }

    private sealed record Answer(HttpStatusCode Status, string Body);
}
