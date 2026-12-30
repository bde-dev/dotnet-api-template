using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using NetCord.Gateway.WebSockets;

namespace BdeDev.Testing.Discord;

internal sealed class FakeGatewayConnection(FakeGateway gateway) : IWebSocketConnection
{
    private const int DispatchOperation = 0;
    private const int HeartbeatOperation = 1;
    private const int IdentifyOperation = 2;
    private const int ResumeOperation = 6;
    private const int ReconnectOperation = 7;
    private const int InvalidSessionOperation = 9;
    private const int HelloOperation = 10;
    private const int HeartbeatAcknowledgedOperation = 11;

    private readonly Channel<byte[]> _toBot = Channel.CreateUnbounded<byte[]>();
    private ReadOnlyMemory<byte> _unread;
    private int _sequence;

    public bool IsClosed { get; private set; }

    public int? CloseStatus { get; private set; }

    public string? CloseStatusDescription { get; private set; }

    public ValueTask OpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        gateway.Opening();
        Send(new JsonObject { ["op"] = HelloOperation, ["d"] = new JsonObject { ["heartbeat_interval"] = (int)gateway.HeartbeatInterval.TotalMilliseconds } });
        return ValueTask.CompletedTask;
    }

    public async ValueTask<WebSocketConnectionReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_unread.IsEmpty)
        {
            if (!await _toBot.Reader.WaitToReadAsync(cancellationToken))
            {
                return new WebSocketConnectionReceiveResult(0, WebSocketMessageType.Close, endOfMessage: true);
            }

            _unread = await _toBot.Reader.ReadAsync(cancellationToken);
        }

        var count = Math.Min(buffer.Length, _unread.Length);
        _unread[..count].CopyTo(buffer);
        _unread = _unread[count..];
        return new WebSocketConnectionReceiveResult(count, WebSocketMessageType.Text, _unread.IsEmpty);
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, WebSocketMessageFlags messageFlags, CancellationToken cancellationToken = default)
    {
        var operation = JsonNode.Parse(buffer.Span)?["op"]?.GetValue<int>();
        switch (operation)
        {
            case HeartbeatOperation:
                if (gateway.AcknowledgesHeartbeat())
                {
                    Send(new JsonObject { ["op"] = HeartbeatAcknowledgedOperation });
                }

                break;
            case IdentifyOperation:
                gateway.Identified(this);
                break;
            case ResumeOperation:
                gateway.Resumed(this);
                break;
            default:
                break;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask CloseAsync(int closeStatus, string? closeStatusDescription, CancellationToken cancellationToken = default)
    {
        Abort();
        return ValueTask.CompletedTask;
    }

    public void Abort()
    {
        IsClosed = true;
        _toBot.Writer.TryComplete();
        gateway.Closed(this);
    }

    public void Dispose() => Abort();

    public void Dispatch(string name, JsonObject data) => Send(new JsonObject
    {
        ["op"] = DispatchOperation,
        ["s"] = Interlocked.Increment(ref _sequence),
        ["t"] = name,
        ["d"] = data,
    });

    public void RequestReconnect() => Send(new JsonObject { ["op"] = ReconnectOperation, ["d"] = null });

    public void InvalidateSession(bool resumable) => Send(new JsonObject { ["op"] = InvalidSessionOperation, ["d"] = resumable });

    public void CloseFromDiscord(int? status, string? description)
    {
        CloseStatus = status;
        CloseStatusDescription = description;
        Abort();
    }

    private void Send(JsonObject message) => _toBot.Writer.TryWrite(Encoding.UTF8.GetBytes(message.ToJsonString()));
}
