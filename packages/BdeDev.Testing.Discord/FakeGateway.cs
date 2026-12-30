using System.Net.WebSockets;
using System.Text.Json.Nodes;
using NetCord.Gateway.WebSockets;

namespace BdeDev.Testing.Discord;

internal sealed class FakeGateway : IWebSocketConnectionProvider
{
    private const int AuthenticationFailed = 4004;

    private readonly Lock _gate = new();
    private TaskCompletionSource<FakeGatewayConnection> _ready = NextReady();
    private Action? _heldSession;
    private bool _holdsSessions;
    private int _connections;
    private int _heartbeats;
    private int _identifies;
    private int _resumes;

    public bool RejectsToken { get; set; }

    public bool RefusesResumes { get; set; }

    public bool Unreachable { get; set; }

    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(45);

    public bool AcknowledgesHeartbeats { get; set; } = true;

    public bool HoldsSessions
    {
        get
        {
            lock (_gate)
            {
                return _holdsSessions;
            }
        }

        set
        {
            lock (_gate)
            {
                _holdsSessions = value;
            }
        }
    }

    public int Heartbeats => Volatile.Read(ref _heartbeats);

    public int Identifies => Volatile.Read(ref _identifies);

    public int Resumes => Volatile.Read(ref _resumes);

    public int Connections => Volatile.Read(ref _connections);

    public IWebSocketConnection CreateConnection() => new FakeGatewayConnection(this);

    public void ReleaseSession()
    {
        Action? start;
        lock (_gate)
        {
            _holdsSessions = false;
            start = _heldSession;
            _heldSession = null;
        }

        start?.Invoke();
    }

    public void Close(int? status, string? description) => EndSession().CloseFromDiscord(status, description);

    public void RequestReconnect() => EndSession().RequestReconnect();

    public void InvalidateSession(bool resumable) => EndSession().InvalidateSession(resumable);

    internal async Task<FakeGatewayConnection> ReadyConnectionAsync()
    {
        Task<FakeGatewayConnection> ready;
        lock (_gate)
        {
            ready = _ready.Task;
        }

        try
        {
            return await ready.WaitAsync(FakeDiscord.Patience);
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException($"No bot held a ready session within {FakeDiscord.Patience}, so nothing can be sent to one.", exception);
        }
    }

    internal void Closed(FakeGatewayConnection connection)
    {
        lock (_gate)
        {
            if (_ready.Task.IsCompletedSuccessfully && ReferenceEquals(_ready.Task.Result, connection))
            {
                _ready = NextReady();
            }
        }
    }

    internal void Opening()
    {
        if (Unreachable)
        {
            throw new WebSocketException(WebSocketError.Faulted, "The fake gateway is unreachable.");
        }

        Interlocked.Increment(ref _connections);
    }

    internal bool AcknowledgesHeartbeat()
    {
        Interlocked.Increment(ref _heartbeats);
        return AcknowledgesHeartbeats;
    }

    internal void Identified(FakeGatewayConnection connection)
    {
        Interlocked.Increment(ref _identifies);
        if (RejectsToken)
        {
            connection.CloseFromDiscord(AuthenticationFailed, "Authentication failed.");
            return;
        }

        StartUnlessHeld(() => SendReady(connection));
    }

    internal void Resumed(FakeGatewayConnection connection)
    {
        Interlocked.Increment(ref _resumes);
        if (RefusesResumes)
        {
            connection.InvalidateSession(resumable: false);
            return;
        }

        StartUnlessHeld(() =>
        {
            connection.Dispatch("RESUMED", []);
            Ready(connection);
        });
    }

    private static TaskCompletionSource<FakeGatewayConnection> NextReady() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private FakeGatewayConnection EndSession()
    {
        lock (_gate)
        {
            var connection = _ready.Task.IsCompletedSuccessfully
                ? _ready.Task.Result
                : throw new InvalidOperationException("No bot is connected, so there is no session to end.");
            _ready = NextReady();
            return connection;
        }
    }

    private void StartUnlessHeld(Action start)
    {
        lock (_gate)
        {
            if (_holdsSessions)
            {
                _heldSession = start;
                return;
            }
        }

        start();
    }

    private void SendReady(FakeGatewayConnection connection)
    {
        connection.Dispatch("READY", new JsonObject
        {
            ["v"] = 10,
            ["user"] = new JsonObject
            {
                ["id"] = InteractionPayload.Id(FakeDiscord.ApplicationId),
                ["username"] = "bot",
                ["discriminator"] = "0",
                ["avatar"] = null,
                ["bot"] = true,
            },
            ["guilds"] = new JsonArray(),
            ["session_id"] = "session",
            ["resume_gateway_url"] = "wss://gateway.invalid",
            ["application"] = new JsonObject { ["id"] = InteractionPayload.Id(FakeDiscord.ApplicationId), ["flags"] = 0 },
            ["private_channels"] = new JsonArray(),
        });
        Ready(connection);
    }

    private void Ready(FakeGatewayConnection connection)
    {
        lock (_gate)
        {
            if (connection.IsClosed)
            {
                return;
            }

            if (_ready.Task.IsCompleted)
            {
                _ready = NextReady();
            }

            _ready.SetResult(connection);
        }
    }
}
