using System.Text.Json;
using NetCord.Gateway.WebSockets;

namespace BdeDev.Discord.Gateway;

internal sealed class SessionWatchingConnection(IWebSocketConnection connection, Action sessionRequested) : IWebSocketConnection
{
    private const int Identify = 2;
    private const int Resume = 6;

    public int? CloseStatus => connection.CloseStatus;

    public string? CloseStatusDescription => connection.CloseStatusDescription;

    public ValueTask OpenAsync(Uri uri, CancellationToken cancellationToken = default) => connection.OpenAsync(uri, cancellationToken);

    public void Abort() => connection.Abort();

    public ValueTask CloseAsync(int closeStatus, string? closeStatusDescription, CancellationToken cancellationToken = default) =>
        connection.CloseAsync(closeStatus, closeStatusDescription, cancellationToken);

    public ValueTask<WebSocketConnectionReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        connection.ReceiveAsync(buffer, cancellationToken);

    public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, WebSocketMessageFlags messageFlags, CancellationToken cancellationToken = default)
    {
        if (OperationOf(buffer.Span) is Identify or Resume)
        {
            sessionRequested();
        }

        return connection.SendAsync(buffer, messageType, messageFlags, cancellationToken);
    }

    public void Dispose() => connection.Dispose();

    private static int? OperationOf(ReadOnlySpan<byte> message)
    {
        var reader = new Utf8JsonReader(message);
        try
        {
            if (!reader.Read() || reader.TokenType is not JsonTokenType.StartObject)
            {
                return null;
            }

            while (reader.Read() && reader.TokenType is JsonTokenType.PropertyName)
            {
                var isOperation = reader.ValueTextEquals("op"u8);
                reader.Read();
                if (isOperation)
                {
                    return reader.TokenType is JsonTokenType.Number && reader.TryGetInt32(out var operation) ? operation : null;
                }

                reader.Skip();
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
