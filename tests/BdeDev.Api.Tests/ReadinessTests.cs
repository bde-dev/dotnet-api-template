using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BdeDev.Api.Tests;

public sealed class ReadinessTests
{
    private static readonly Uri _ready = new("/health/ready", UriKind.Relative);

    [Fact]
    public async Task AnAnonymousFloodOfReadinessCallsRunsTheChecksAboutOnceASecond()
    {
        var checks = 0;
        await using var host = await StartAsync(async cancellationToken =>
        {
            Interlocked.Increment(ref checks);
            await Task.Delay(20, cancellationToken);
            return HealthCheckResult.Healthy();
        });
        using var client = host.Client();
        var clock = Stopwatch.StartNew();

        var answers = await Task.WhenAll(Enumerable.Range(0, 500).Select(async _ => await StatusAsync(client)));

        Assert.All(answers, status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.InRange(checks, 1, 1 + (int)Math.Ceiling(clock.Elapsed.TotalSeconds));
    }

    [Fact]
    public async Task ADependencyThatFailsOrRecoversIsReportedWithinAboutASecond()
    {
        var healthy = true;
        await using var host = await StartAsync(_ => Task.FromResult(Volatile.Read(ref healthy) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy()));
        using var client = host.Client();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client));

        Volatile.Write(ref healthy, value: false);
        var failing = await UntilAsync(client, HttpStatusCode.ServiceUnavailable);
        Volatile.Write(ref healthy, value: true);
        var recovering = await UntilAsync(client, HttpStatusCode.OK);

        Assert.InRange(failing, TimeSpan.Zero, TimeSpan.FromSeconds(2));
        Assert.InRange(recovering, TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task ACheckThatStopsAtItsDeadlineIsUnhealthyAndTheNextRunMayRecover()
    {
        var hang = true;
        await using var host = await StartAsync(async cancellationToken =>
        {
            await Task.Delay(Volatile.Read(ref hang) ? Timeout.InfiniteTimeSpan : TimeSpan.Zero, cancellationToken);
            return HealthCheckResult.Healthy();
        });
        using var client = host.Client();

        var hung = await StatusAsync(client);
        Volatile.Write(ref hang, value: false);
        await UntilAsync(client, HttpStatusCode.OK);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, hung);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client));
    }

    [Fact]
    public async Task ACheckStillHangingPastItsDeadlineIsReportedAsUnhealthyAndNeverStartedAgainBesideItself()
    {
        var started = 0;
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await StartAsync(async _ =>
        {
            Interlocked.Increment(ref started);
            await released.Task;
            return HealthCheckResult.Healthy();
        });
        using var client = host.Client();

        var hung = await StatusAsync(client);
        await Task.Delay(TimeSpan.FromSeconds(1.5), TestContext.Current.CancellationToken);
        var clock = Stopwatch.StartNew();
        var stillHung = await StatusAsync(client);
        var answeredIn = clock.Elapsed;
        var startedWhileHanging = Volatile.Read(ref started);
        released.SetResult();
        await UntilAsync(client, HttpStatusCode.OK);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, hung);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, stillHung);
        Assert.InRange(answeredIn, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        Assert.Equal(1, startedWhileHanging);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client));
    }

    [Theory]
    [InlineData(HealthStatus.Healthy, HttpStatusCode.OK)]
    [InlineData(HealthStatus.Degraded, HttpStatusCode.OK)]
    [InlineData(HealthStatus.Unhealthy, HttpStatusCode.ServiceUnavailable)]
    public async Task TheAnswerIsTheStatusInPlainText(HealthStatus status, HttpStatusCode expected)
    {
        await using var host = await StartAsync(_ => Task.FromResult(new HealthCheckResult(status)));
        using var client = host.Client();

        using var response = await client.GetAsync(_ready, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(status.ToString(), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static Task<FloorHost> StartAsync(Func<CancellationToken, Task<HealthCheckResult>> check) =>
        FloorHost.StartAsync(new FloorHost.Service(Services: builder =>
            builder.Services.AddHealthChecks().AddAsyncCheck("dependency", check, [Health.ReadyTag])));

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client)
    {
        using var response = await client.GetAsync(_ready, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static async Task<TimeSpan> UntilAsync(HttpClient client, HttpStatusCode expected)
    {
        var clock = Stopwatch.StartNew();
        while (await StatusAsync(client) != expected && clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        return clock.Elapsed;
    }
}
