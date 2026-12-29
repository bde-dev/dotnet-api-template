using System.Text;
using Docker.DotNet.Models;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace BdeDev.Observability.Tests.Infrastructure;

public sealed class CollectorFixture : IAsyncLifetime
{
    public const string PinnedContribImage = "otel/opentelemetry-collector-contrib:0.161.0";

    private static readonly TimeSpan _fiveExporterFlushes = TimeSpan.FromSeconds(1);

    private const string Config = """
        receivers:
          otlp:
            protocols:
              grpc:
                endpoint: 0.0.0.0:4317
              http:
                endpoint: 0.0.0.0:4318
        exporters:
          file/traces:
            path: /out/traces.jsonl
            flush_interval: 200ms
          file/metrics:
            path: /out/metrics.jsonl
            flush_interval: 200ms
          file/logs:
            path: /out/logs.jsonl
            flush_interval: 200ms
        service:
          pipelines:
            traces:
              receivers: [otlp]
              exporters: [file/traces]
            metrics:
              receivers: [otlp]
              exporters: [file/metrics]
            logs:
              receivers: [otlp]
              exporters: [file/logs]
        """;

    private const ushort GrpcPort = 4317;
    private const ushort HttpPort = 4318;

    private IContainer? _container;

    public string GrpcEndpoint => Endpoint(GrpcPort);

    public string HttpEndpoint => Endpoint(HttpPort);

    public async ValueTask InitializeAsync()
    {
        _container = new ContainerBuilder(PinnedContribImage)
            .WithPortBinding(GrpcPort, assignRandomHostPort: true)
            .WithPortBinding(HttpPort, assignRandomHostPort: true)
            .WithResourceMapping(Encoding.UTF8.GetBytes(Config), "/etc/otelcol-contrib/config.yaml")
            .WithResourceMapping([], "/out/traces.jsonl")
            .WithResourceMapping([], "/out/metrics.jsonl")
            .WithResourceMapping([], "/out/logs.jsonl")
            .WithCreateParameterModifier(RunAsRootSoMappedFilesAreWritable)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Everything is ready"))
            .Build();
        await _container.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    public async Task<CollectedTelemetry> ReadAsync(CancellationToken cancellationToken)
    {
        var logs = await ReadFileAsync("/out/logs.jsonl", cancellationToken);
        var traces = await ReadFileAsync("/out/traces.jsonl", cancellationToken);
        var metrics = await ReadFileAsync("/out/metrics.jsonl", cancellationToken);
        return CollectedTelemetry.Parse(logs, traces, metrics);
    }

    public async Task<CollectedTelemetry> ReadUntilAsync(Func<CollectedTelemetry, bool> done, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        var seen = await ReadAsync(cancellationToken);
        while (!done(seen) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(250, cancellationToken);
            seen = await ReadAsync(cancellationToken);
        }

        return seen;
    }

    private static void RunAsRootSoMappedFilesAreWritable(CreateContainerParameters parameters) => parameters.User = "0";

    private string Endpoint(ushort port) =>
        $"http://{(_container ?? throw new InvalidOperationException("The collector starts in InitializeAsync.")).Hostname}:{_container.GetMappedPublicPort(port)}";

    private async Task<string> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        var giveUpWaitingForTheLineToEnd = DateTime.UtcNow + _fiveExporterFlushes;
        var text = await ReadFileOnceAsync(path, cancellationToken);
        while (CollectedTelemetry.EndsMidLine(text) && DateTime.UtcNow < giveUpWaitingForTheLineToEnd)
        {
            await Task.Delay(50, cancellationToken);
            text = await ReadFileOnceAsync(path, cancellationToken);
        }

        return text;
    }

    private async Task<string> ReadFileOnceAsync(string path, CancellationToken cancellationToken) =>
        Encoding.UTF8.GetString(await (_container ?? throw new InvalidOperationException("The collector starts in InitializeAsync.")).ReadFileAsync(path, cancellationToken));
}
