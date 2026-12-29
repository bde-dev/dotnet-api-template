using System.Net.Sockets;
using System.Net.WebSockets;
using NetCord.Rest;

namespace BdeDev.Discord.Interactions;

internal static class FaultCodes
{
    public static IEnumerable<KeyValuePair<string, object?>> Of(Exception exception) => exception switch
    {
        RestException { Error: { } error } refusal => [Status((int)refusal.StatusCode), new("discord.error.code", error.Code)],
        RestException refusal => [Status((int)refusal.StatusCode)],
        HttpRequestException { StatusCode: { } status } failed => [Status((int)status), new("http.request.error", failed.HttpRequestError)],
        HttpRequestException failed => [new("http.request.error", failed.HttpRequestError)],
        WebSocketException { WebSocketErrorCode: not WebSocketError.Success } broken => [new("websocket.error", broken.WebSocketErrorCode)],
        SocketException unreachable => [new("socket.error", unreachable.SocketErrorCode)],
        _ => [],
    };

    private static KeyValuePair<string, object?> Status(int status) => new("http.response.status_code", status);
}
