using Microsoft.Extensions.Logging;
using NetCord.Gateway.LatencyTimers;
using NetCord.Gateway.WebSockets;
using NetCord.Hosting.Gateway;

namespace BdeDev.Discord.Gateway;

internal sealed partial class HeartbeatWatch : IWebSocketConnectionProvider, ILatencyTimer, IDisposable
{
    private static readonly TimeSpan _longestSilence = TimeSpan.FromSeconds(90);

    private readonly ILogger<HeartbeatWatch> _logger;
    private readonly ITimer _silence;
    private IWebSocketConnectionProvider _connections = new WebSocketConnectionProvider();
    private ILatencyTimer _latency = new LatencyTimer();
    private IWebSocketConnection? _current;
    private volatile bool _awaitsASession;

    public HeartbeatWatch(TimeProvider clock, ILogger<HeartbeatWatch> logger)
    {
        _logger = logger;
        _silence = clock.CreateTimer(_ => DropASilentConnection(), state: null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public bool AwaitsASession => _awaitsASession;

    public int? CloseStatus => Volatile.Read(ref _current)?.CloseStatus;

    public TimeSpan Elapsed
    {
        get
        {
            RestartTheSilence();
            return _latency.Elapsed;
        }
    }

    public void Watch(GatewayClientOptions options)
    {
        _connections = options.WebSocketConnectionProvider ?? _connections;
        _latency = options.LatencyTimer ?? _latency;
        options.WebSocketConnectionProvider = this;
        options.LatencyTimer = this;
    }

    public IWebSocketConnection CreateConnection()
    {
        var connection = new SessionWatchingConnection(_connections.CreateConnection(), () => _awaitsASession = true);
        Volatile.Write(ref _current, connection);
        RestartTheSilence();
        return connection;
    }

    public void SessionAccepted() => _awaitsASession = false;

    public void Start() => _latency.Start();

    public void Dispose() => _silence.Dispose();

    private void RestartTheSilence() => _silence.Change(_longestSilence, Timeout.InfiniteTimeSpan);

    private void DropASilentConnection()
    {
        if (Volatile.Read(ref _current) is not { CloseStatus: null } silent)
        {
            return;
        }

        LogSilentConnection(_logger, _longestSilence.TotalSeconds);
        silent.Abort();
    }

    [LoggerMessage(LogLevel.Warning, "Discord acknowledged no heartbeat for {Seconds} seconds; the gateway connection is dropped and reopened")]
    private static partial void LogSilentConnection(ILogger logger, double seconds);
}
