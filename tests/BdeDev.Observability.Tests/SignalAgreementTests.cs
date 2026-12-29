using System.Reflection;
using Microsoft.AspNetCore.Builder;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace BdeDev.Observability.Tests;

public sealed class SignalAgreementTests
{
    private const string Namespace = "obs-tests";
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task ValuesSetOnlyInTheEnvironmentReachAllThreeSignals()
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(environmentAssignments:
        [
            $"OTEL_EXPORTER_OTLP_ENDPOINT={receiver.Endpoint}",
            "OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf",
            $"OTEL_RESOURCE_ATTRIBUTES=service.namespace={Namespace},deployment.environment.name=test",
        ]);

        await AssertAllThreeAgreeAsync(host, receiver, Namespace);
    }

    [Fact]
    public async Task AnEndpointBakedIntoAppsettingsReachesTheLogSink()
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(
            bakedAppsettings: $$"""{ "OTEL_EXPORTER_OTLP_ENDPOINT": "{{receiver.Endpoint}}" }""",
            environmentAssignments: ["OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf"]);

        using var response = await host.PingAsync(TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        Assert.True(
            await OtlpReceiver.WaitForAsync(() => receiver.Logs.Any(log => log.Body.Contains("ping served", StringComparison.Ordinal)), _wait),
            "the log line never reached the endpoint named in appsettings");
    }

    [Fact]
    public async Task AConsumerThatSetsNothingNewSeesTheSameTelemetryAsBefore()
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(environmentAssignments: LogLevelTests.Collector(receiver));

        await AssertAllThreeAgreeAsync(host, receiver, expectedNamespace: null);

        var line = receiver.Logs.First(log => log.Body.Contains("ping served", StringComparison.Ordinal));
        Assert.Equal(ObservedHost.ServiceName, line.Attributes["Application"]);
        Assert.Equal("Production", line.Attributes["EnvironmentName"]);
        Assert.True(line.Attributes.ContainsKey("ProcessId"));
        Assert.True(line.Attributes.ContainsKey("ThreadId"));
        Assert.Equal(9, line.SeverityNumber);
        Assert.False(string.IsNullOrEmpty(line.TraceId), "the log line carries no trace id");
        Assert.False(line.Resource.ContainsKey("service.namespace"));
    }

    [Fact]
    public void ThePublicSignatureOfConfigureObservabilityIsUnchanged()
    {
        var method = typeof(ObservabilityExtensions).GetMethod(nameof(ObservabilityExtensions.ConfigureObservability));

        Assert.NotNull(method);
        Assert.Equal(typeof(WebApplicationBuilder), method.ReturnType);
        Assert.Equal(
            [typeof(WebApplicationBuilder), typeof(Action<TracerProviderBuilder>), typeof(Action<MeterProviderBuilder>)],
            method.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.All(method.GetParameters().Skip(1), parameter => Assert.True(parameter.IsOptional));
        Assert.Single(typeof(ObservabilityExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static));
    }

    private static async Task AssertAllThreeAgreeAsync(ObservedHost host, OtlpReceiver receiver, string? expectedNamespace)
    {
        using var response = await host.PingAsync(TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        Assert.True(
            await OtlpReceiver.WaitForAsync(
                () => receiver.Logs.Any(log => log.Body.Contains("ping served", StringComparison.Ordinal))
                    && receiver.Spans.Any(span => span.Name.Contains("/ping", StringComparison.Ordinal))
                    && receiver.MetricNames.Contains("http.server.request.duration", StringComparer.Ordinal),
                _wait),
            $"not all three signals arrived; paths seen: {string.Join(", ", receiver.Paths.Distinct(StringComparer.Ordinal))}");

        Assert.Contains("/v1/logs", receiver.Paths, StringComparer.Ordinal);

        var resources = new[]
        {
            receiver.Logs.First(log => log.Body.Contains("ping served", StringComparison.Ordinal)).Resource,
            receiver.Spans.First(span => span.Name.Contains("/ping", StringComparison.Ordinal)).Resource,
            receiver.MetricResources[0],
        };
        Assert.All(resources, resource => Assert.Equal(ObservedHost.ServiceName, resource["service.name"]));
        if (expectedNamespace is not null)
        {
            Assert.All(resources, resource => Assert.Equal(expectedNamespace, resource["service.namespace"]));
        }
    }
}
