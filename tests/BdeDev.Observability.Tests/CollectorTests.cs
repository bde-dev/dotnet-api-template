namespace BdeDev.Observability.Tests;

public sealed class CollectorTests(CollectorFixture collector) : IClassFixture<CollectorFixture>
{
    private const string Namespace = "e2e-tests";
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData("grpc")]
    [InlineData("http/protobuf")]
    public async Task ThreeCorrelatedSignalsReachTheCollectorUnderOneIdentity(string protocol)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var service = $"e2e-{Guid.NewGuid():N}";
        await using var host = await StartAsync(protocol, service);

        using var response = await host.PingAsync(cancellation);
        response.EnsureSuccessStatusCode();

        var seen = await collector.ReadUntilAsync(
            telemetry => Log(telemetry, service) is not null && Span(telemetry, service) is not null && Metric(telemetry, service) is not null,
            _wait,
            cancellation);

        var log = Assert.IsType<CollectedTelemetry.Log>(Log(seen, service));
        var span = Assert.IsType<CollectedTelemetry.Span>(Span(seen, service));
        var metric = Assert.IsType<CollectedTelemetry.Metric>(Metric(seen, service));
        foreach (var resource in new[] { log.Resource, span.Resource, metric.Resource })
        {
            Assert.Equal(service, resource["service.name"]);
            Assert.Equal(Namespace, resource["service.namespace"]);
        }

        Assert.Matches("^[0-9a-f]{32}$", span.TraceId);
        Assert.Equal(span.TraceId, log.TraceId);
        Assert.Equal(9, log.SeverityNumber);
    }

    [Fact]
    public async Task ADebugLineReachesTheCollectorOnlyWhenTheEnvironmentRaisesTheLevel()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var debug = $"debug-{Guid.NewGuid():N}";
        var information = $"information-{Guid.NewGuid():N}";

        await using (var quiet = await StartAsync("http/protobuf", $"e2e-{Guid.NewGuid():N}"))
        {
            TestLog.Debug(quiet.Logger, debug);
            TestLog.Information(quiet.Logger, information);
            var seen = await collector.ReadUntilAsync(telemetry => HasLog(telemetry, information), _wait, cancellation);
            Assert.True(HasLog(seen, information), "the Information line never reached the collector");
        }

        var readAfterDisposeFlushed = await collector.ReadAsync(cancellation);
        Assert.False(HasLog(readAfterDisposeFlushed, debug), "a Debug line reached the collector with no level set");

        await using var loud = await StartAsync("http/protobuf", $"e2e-{Guid.NewGuid():N}", "LOG_LEVEL=Debug");
        TestLog.Debug(loud.Logger, debug);
        var raised = await collector.ReadUntilAsync(telemetry => HasLog(telemetry, debug), _wait, cancellation);
        Assert.True(HasLog(raised, debug), "the Debug line never reached the collector with LOG_LEVEL=Debug");
        Assert.Equal(5, raised.Logs.Single(log => log.Body.Contains(debug, StringComparison.Ordinal)).SeverityNumber);
    }

    [Fact]
    public async Task AServiceExportsNoSpanForItsOwnTelemetry()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var service = $"e2e-{Guid.NewGuid():N}";
        var host = await StartAsync("http/protobuf", service);

        using var response = await host.PingAsync(cancellation);
        response.EnsureSuccessStatusCode();
        var seen = await collector.ReadUntilAsync(telemetry => Log(telemetry, service) is not null && Span(telemetry, service) is not null, _wait, cancellation);
        Assert.NotNull(Log(seen, service));

        await host.DisposeAsync();
        var spansAfterDisposeFlushed = (await collector.ReadAsync(cancellation)).Spans.Where(span => IsService(span.Resource, service)).ToList();

        Assert.Contains(spansAfterDisposeFlushed, span => span.IsServer && span.Name.Contains("/ping", StringComparison.Ordinal));
        var collectorAddress = new Uri(collector.HttpEndpoint).Authority;
        var exports = spansAfterDisposeFlushed.Where(span => span.IsClient && span.Attributes.Values.Any(value => value.Contains(collectorAddress, StringComparison.Ordinal))).ToList();
        Assert.True(exports.Count == 0, $"the service traced its own telemetry: {string.Join("; ", exports.Select(span => $"{span.Name} {string.Join(',', span.Attributes.Select(attribute => $"{attribute.Key}={attribute.Value}"))}"))}");
    }

    private static CollectedTelemetry.Log? Log(CollectedTelemetry telemetry, string service) =>
        telemetry.Logs.FirstOrDefault(log => IsService(log.Resource, service) && log.Body.Contains("ping served", StringComparison.Ordinal));

    private static CollectedTelemetry.Span? Span(CollectedTelemetry telemetry, string service) =>
        telemetry.Spans.FirstOrDefault(span => IsService(span.Resource, service) && span.Name.Contains("/ping", StringComparison.Ordinal));

    private static CollectedTelemetry.Metric? Metric(CollectedTelemetry telemetry, string service) =>
        telemetry.Metrics.FirstOrDefault(metric => IsService(metric.Resource, service) && string.Equals(metric.Name, "http.server.request.duration", StringComparison.Ordinal));

    private static bool IsService(IReadOnlyDictionary<string, string> resource, string service) =>
        resource.TryGetValue("service.name", out var name) && string.Equals(name, service, StringComparison.Ordinal);

    private static bool HasLog(CollectedTelemetry telemetry, string marker) =>
        telemetry.Logs.Any(log => log.Body.Contains(marker, StringComparison.Ordinal));

    private Task<ObservedHost> StartAsync(string protocol, string service, params string[] extraEnvironment)
    {
        var endpoint = string.Equals(protocol, "grpc", StringComparison.Ordinal) ? collector.GrpcEndpoint : collector.HttpEndpoint;
        return ObservedHost.StartAsync(environmentAssignments:
        [
            $"OTEL_EXPORTER_OTLP_ENDPOINT={endpoint}",
            $"OTEL_EXPORTER_OTLP_PROTOCOL={protocol}",
            $"OTEL_SERVICE_NAME={service}",
            $"OTEL_RESOURCE_ATTRIBUTES=service.namespace={Namespace}",
            .. extraEnvironment,
        ]);
    }
}
