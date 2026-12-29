using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCord.Gateway.WebSockets;
using NetCord.Hosting.Gateway;

namespace BdeDev.Discord.Tests;

public sealed class UnreadableMessageTests
{
    [StringSyntax(StringSyntaxAttribute.Json)]
    private const string OperationAsText = """{"op":"2"}""";

    [StringSyntax(StringSyntaxAttribute.Json)]
    private const string FractionalOperation = """{"op":2.5}""";

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"d":{"cut off":""")]
    public Task AMessageThatIsNotJsonPassesThroughUnchanged(string message) => AssertPassesThroughUnchangedAsync(message);

    [Theory]
    [InlineData("[2]")]
    [InlineData(OperationAsText)]
    [InlineData(FractionalOperation)]
    public Task AMessageWhoseOperationIsNoWholeNumberPassesThroughUnchanged(string message) => AssertPassesThroughUnchangedAsync(message);

    private static async Task AssertPassesThroughUnchangedAsync(string message)
    {
        var sent = Encoding.UTF8.GetBytes(message);
        using var socket = new RecordingSocket();
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection([new(DiscordBotOptions.TokenKey, FakeDiscord.BotToken)]);
        builder.Services.ConfigureDiscordGateway(options => options.WebSocketConnectionProvider = socket);
        builder.AddDiscordBot(_ => { });
        await using var app = builder.Build();
        using var connection = app.Services.GetRequiredService<IOptions<GatewayClientOptions>>().Value.WebSocketConnectionProvider!.CreateConnection();

        await connection.SendAsync(sent, WebSocketMessageType.Text, WebSocketMessageFlags.EndOfMessage, TestContext.Current.CancellationToken);

        Assert.Equal(sent, Assert.Single(socket.Sent));
    }

    private sealed class RecordingSocket : IWebSocketConnectionProvider, IWebSocketConnection
    {
        public List<byte[]> Sent { get; } = [];

        public int? CloseStatus => null;

        public string? CloseStatusDescription => null;

        public IWebSocketConnection CreateConnection() => this;

        public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, WebSocketMessageFlags messageFlags, CancellationToken cancellationToken = default)
        {
            Sent.Add(buffer.ToArray());
            return ValueTask.CompletedTask;
        }

        public ValueTask OpenAsync(Uri uri, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask CloseAsync(int closeStatus, string? closeStatusDescription, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<WebSocketConnectionReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Nothing is received here.");

        public void Abort()
        {
        }

        public void Dispose()
        {
        }
    }
}
