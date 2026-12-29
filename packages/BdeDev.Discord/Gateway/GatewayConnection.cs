using System.Diagnostics.Metrics;
using NetCord.Gateway;

namespace BdeDev.Discord.Gateway;

internal sealed class GatewayConnection
{
    public const string MeterName = "BdeDev.Discord.Gateway";
    public const string InstrumentName = "discord.gateway.connected";

    private readonly GatewayClient _client;
    private readonly HeartbeatWatch _connections;
    private readonly TaskCompletionSource _firstSession = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GatewayConnection(GatewayClient client, HeartbeatWatch connections, IMeterFactory meters)
    {
        _client = client;
        _connections = connections;
        client.Ready += _ => SessionAcceptedAsync();
        client.Resume += SessionAcceptedAsync;
        meters.Create(MeterName).CreateObservableGauge(
            InstrumentName,
            () => IsReady ? 1 : 0,
            description: "1 while the bot holds a ready session on the Discord gateway, 0 otherwise.");
    }

    public bool IsReady => _client.Status is WebSocketStatus.Ready && !_connections.AwaitsASession;

    public bool IsIdle => _client.Status is WebSocketStatus.Disconnected;

    public Task FirstSession => _firstSession.Task;

    public int? CloseStatus => _connections.CloseStatus;

    private ValueTask SessionAcceptedAsync()
    {
        _connections.SessionAccepted();
        _firstSession.TrySetResult();
        return ValueTask.CompletedTask;
    }
}
