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
    public async Task AHungCheckIsUnhealthyAtOnceStartedAtMostOnceAMinuteAndRecoversByItself()
    {
        var clock = new ManualClock();
        var started = 0;
        var hang = true;
        using var starts = new SemaphoreSlim(0);
        await using var host = await FloorHost.StartAsync(new FloorHost.Service(Services: builder =>
        {
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddHealthChecks()
                .AddAsyncCheck("lost-connection", async () =>
                {
                    Interlocked.Increment(ref started);
                    starts.Release();
                    if (Volatile.Read(ref hang))
                    {
                        await Task.Delay(Timeout.Infinite, CancellationToken.None);
                    }

                    return HealthCheckResult.Healthy();
                }, [Health.ReadyTag])
                .AddCheck("steady", () => HealthCheckResult.Healthy(), [Health.ReadyTag]);
        }));
        using var client = host.Client();
        client.Timeout = TimeSpan.FromSeconds(10);

        async Task<HttpStatusCode> StatusAtTheDeadlineAsync()
        {
            var answer = StatusAsync(client);
            Assert.True(await starts.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the checks were not started");
            clock.Advance(TimeSpan.FromSeconds(5));
            return await answer;
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAtTheDeadlineAsync());
        clock.Advance(TimeSpan.FromSeconds(54));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAsync(client));
        Assert.Equal(1, started);
        Assert.Empty(host.ReadinessWarnings);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAtTheDeadlineAsync());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAsync(client));
        Assert.Equal(2, started);
        var warning = Assert.Single(host.ReadinessWarnings);
        Assert.Contains("lost-connection", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("steady", warning, StringComparison.Ordinal);

        Volatile.Write(ref hang, value: false);
        clock.Advance(TimeSpan.FromSeconds(55));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client));
        Assert.Equal(3, started);
        Assert.Equal(2, host.ReadinessWarnings.Count);
    }

    [Theory]
    [InlineData(HealthStatus.Healthy, HealthStatus.Unhealthy, HealthStatus.Unhealthy, HttpStatusCode.ServiceUnavailable)]
    [InlineData(HealthStatus.Unhealthy, HealthStatus.Healthy, HealthStatus.Unhealthy, HttpStatusCode.ServiceUnavailable)]
    [InlineData(HealthStatus.Healthy, HealthStatus.Degraded, HealthStatus.Degraded, HttpStatusCode.OK)]
    public async Task TheWorstOfTheChecksIsTheAnswer(HealthStatus first, HealthStatus second, HealthStatus worst, HttpStatusCode expected)
    {
        await using var host = await FloorHost.StartAsync(new FloorHost.Service(Services: builder => builder.Services.AddHealthChecks()
            .AddCheck("first", () => new HealthCheckResult(first), [Health.ReadyTag])
            .AddCheck("second", () => new HealthCheckResult(second), [Health.ReadyTag])));
        using var client = host.Client();

        using var response = await client.GetAsync(_ready, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(worst.ToString(), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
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
