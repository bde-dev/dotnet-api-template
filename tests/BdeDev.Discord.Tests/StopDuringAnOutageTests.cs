using NetCord.Gateway.WebSockets;
using NetCord.Hosting.Gateway;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class StopDuringAnOutageTests
{
    private const int WarningSeverity = 13;

    [Fact]
    public async Task AConnectionThatFailsBecauseTheHostStopsEndsQuietly()
    {
        using var discord = new FakeDiscord();
        var gateway = new GatewayThatFailsWhenStopped();
        await using var host = await StartAsync(discord, options => options.WebSocketConnectionProvider = gateway);
        await gateway.Asked.WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken);

        await AssertStopsQuietlyAsync(host);
    }

    [Theory]
    [InlineData("/commands")]
    [InlineData("/applications/@me")]
    public async Task ARequestThatFailsBecauseTheHostStopsEndsQuietly(string path)
    {
        using var discord = new FakeDiscord();
        var transport = new TransportThatFailsWhenStopped(path);
        await using var host = await StartAsync(discord, options => options.RestClientConfiguration = new RestClientConfiguration
        {
            RequestHandler = transport.InFrontOf(options.RestClientConfiguration!.RequestHandler!),
        });
        await transport.Asked.WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken);

        await AssertStopsQuietlyAsync(host);
    }

    private static Task<DiscordHost> StartAsync(FakeDiscord discord, Action<GatewayClientOptions> outage) =>
        InteractionScenario.StartAsync(discord, _ => Task.CompletedTask, services: services => services.ConfigureDiscordGateway(outage));

    private static async Task AssertStopsQuietlyAsync(DiscordHost host)
    {
        await host.StopAndFlushAsync().WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(host.Telemetry.Logs, log => log.SeverityNumber >= WarningSeverity);
    }

    private static async Task UntilStoppedAsync(CancellationToken cancellationToken)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = cancellationToken.Register(stopped.SetResult);
        await stopped.Task;
    }

    private sealed class GatewayThatFailsWhenStopped : IWebSocketConnectionProvider, IWebSocketConnection
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Asked => _asked.Task;

        public int? CloseStatus => null;

        public string? CloseStatusDescription => null;

        public IWebSocketConnection CreateConnection() => this;

        public async ValueTask OpenAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            _asked.TrySetResult();
            await UntilStoppedAsync(cancellationToken);
            throw new System.Net.WebSockets.WebSocketException("The connection failed as the host stopped.");
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, WebSocketMessageFlags messageFlags, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The connection never opens.");

        public ValueTask<WebSocketConnectionReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The connection never opens.");

        public ValueTask CloseAsync(int closeStatus, string? closeStatusDescription, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public void Abort()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class TransportThatFailsWhenStopped(string path) : IRestRequestHandler
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private IRestRequestHandler? _next;

        public Task Asked => _asked.Task;

        public TransportThatFailsWhenStopped InFrontOf(IRestRequestHandler next)
        {
            _next = next;
            return this;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith(path, StringComparison.Ordinal))
            {
                return await _next!.SendAsync(request, cancellationToken);
            }

            _asked.TrySetResult();
            await UntilStoppedAsync(cancellationToken);
            throw new HttpRequestException("The request failed as the host stopped.");
        }

        public void AddDefaultHeader(string name, IEnumerable<string> values) => _next!.AddDefaultHeader(name, values);

        public void Dispose() => _next?.Dispose();
    }
}
