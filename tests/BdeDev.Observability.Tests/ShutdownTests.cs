using System.Diagnostics;

namespace BdeDev.Observability.Tests;

public sealed class ShutdownTests
{
    private static readonly string[] _protocol = ["OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf"];

    [Fact(Timeout = 60_000)]
    public async Task ACollectorThatNeverAnswersNeitherSlowsRequestsNorHoldsShutdown()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var hole = new BlackHole();
        var host = await ObservedHost.StartAsync(environmentAssignments: [.. _protocol, $"OTEL_EXPORTER_OTLP_ENDPOINT={hole.Endpoint}"]);

        var requests = await TimeTwentyRequestsAsync(host, cancellation);
        Assert.True(await OtlpReceiver.WaitForAsync(() => hole.AcceptedConnections > 0, TimeSpan.FromSeconds(10)), "the host never exported at the black hole");
        var shutdown = await TimeDisposeAsync(host);

        Assert.True(requests < TimeSpan.FromSeconds(2), $"20 requests took {requests.TotalSeconds:F2} s");
        Assert.True(shutdown < TimeSpan.FromSeconds(10), $"the host took {shutdown.TotalSeconds:F1} s to dispose");
    }

    [Fact(Timeout = 60_000)]
    public async Task TheExportTimeoutIsASetting()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var hole = new BlackHole();
        var host = await ObservedHost.StartAsync(environmentAssignments:
        [
            .. _protocol,
            $"OTEL_EXPORTER_OTLP_ENDPOINT={hole.Endpoint}",
            "OTEL_EXPORTER_OTLP_TIMEOUT=500",
        ]);

        await TimeTwentyRequestsAsync(host, cancellation);
        Assert.True(await OtlpReceiver.WaitForAsync(() => hole.AcceptedConnections > 0, TimeSpan.FromSeconds(10)), "the host never exported at the black hole");
        var shutdown = await TimeDisposeAsync(host);

        Assert.True(shutdown < TimeSpan.FromSeconds(3), $"with a 500 ms export timeout the host took {shutdown.TotalSeconds:F1} s to dispose");
    }

    private static async Task<TimeSpan> TimeTwentyRequestsAsync(ObservedHost host, CancellationToken cancellation)
    {
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            using var response = await host.PingAsync(cancellation);
            response.EnsureSuccessStatusCode();
        }

        return watch.Elapsed;
    }

    private static async Task<TimeSpan> TimeDisposeAsync(ObservedHost host)
    {
        var watch = Stopwatch.StartNew();
        await host.DisposeAsync();
        return watch.Elapsed;
    }
}
