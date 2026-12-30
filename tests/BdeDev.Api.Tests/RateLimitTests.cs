using System.Diagnostics.Metrics;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Api.Tests;

public sealed class RateLimitTests
{
    [Fact]
    public async Task ACallerOverTheRateLimitAnswers429ProblemJsonWithRetryAfter()
    {
        await using var host = await FloorHost.StartAsync($"{Floor.PerAddress}=2");
        using var client = host.Client();

        Assert.All(await Floor.StatusesAsync(client, "/ok", 2), status => Assert.Equal(HttpStatusCode.OK, status));
        using var refused = await client.GetAsync(new Uri("/ok", UriKind.Relative), TestContext.Current.CancellationToken);

        Floor.AssertProblem(HttpStatusCode.TooManyRequests, refused);
        var seconds = int.Parse(Assert.Single(refused.Headers.GetValues("Retry-After")), CultureInfo.InvariantCulture);
        Assert.InRange(seconds, 1, 60);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task TheRateLimitNeverTouchesAHealthProbe(string probe)
    {
        await using var host = await FloorHost.StartAsync($"{Floor.PerAddress}=1");
        using var client = host.Client();

        var probes = await Floor.StatusesAsync(client, probe, 20);
        var requests = await Floor.StatusesAsync(client, "/ok", 2);
        var probesOfALimitedCaller = await Floor.StatusesAsync(client, probe, 20);

        Assert.All([.. probes, .. probesOfALimitedCaller], status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], requests);
    }

    [Fact]
    public async Task AServicesOwnNamedRateLimitWorksBesideTheFloors()
    {
        var service = new FloorHost.Service(
            Services: builder => builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("login", limiter =>
            {
                limiter.PermitLimit = 1;
                limiter.Window = TimeSpan.FromMinutes(1);
            })),
            AfterFloor: app => app.MapGet("/login", () => "ok").RequireRateLimiting("login"));
        await using var host = await FloorHost.StartAsync(service, $"{Floor.PerAddress}=10");
        using var client = host.Client();

        var login = await Floor.StatusesAsync(client, "/login", 1);
        using var refused = await client.GetAsync(new Uri("/login", UriKind.Relative), TestContext.Current.CancellationToken);
        var others = await Floor.StatusesAsync(client, "/ok", 10);

        Assert.Equal([HttpStatusCode.OK], login);
        Floor.AssertProblem(HttpStatusCode.TooManyRequests, refused);
        Assert.True(refused.Headers.Contains("Retry-After"));
        Assert.Equal(HttpStatusCode.OK, others[0]);
        Assert.Equal(HttpStatusCode.TooManyRequests, others[^1]);
    }

    [Fact]
    public async Task AServicesOwnGlobalRateLimitAndRefusalHoldBesideTheFloors()
    {
        var service = new FloorHost.Service(Services: builder => builder.Services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
                RateLimitPartition.GetFixedWindowLimiter("all", _ => new FixedWindowRateLimiterOptions { PermitLimit = 2, Window = TimeSpan.FromMinutes(1) }));
            options.OnRejected = (rejected, _) =>
            {
                rejected.HttpContext.Response.Headers["X-Own-Refusal"] = "yes";
                return ValueTask.CompletedTask;
            };
        }));
        await using var host = await FloorHost.StartAsync(service, $"{Floor.PerAddress}=1");
        using var first = host.Client(from: "127.0.0.3");
        using var second = host.Client(from: "127.0.0.4");
        using var third = host.Client(from: "127.0.0.5");

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(first, "/ok", 2));
        Assert.Equal([HttpStatusCode.OK], await Floor.StatusesAsync(second, "/ok", 1));
        using var refused = await third.GetAsync(new Uri("/ok", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.True(refused.Headers.Contains("X-Own-Refusal"));
        Assert.True(refused.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task ARefusalOnTheRateLimitOrTheBodyIsMeasuredAsARequest()
    {
        var measured = new System.Collections.Concurrent.ConcurrentBag<int>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (string.Equals(instrument.Name, "http.server.request.duration", StringComparison.Ordinal))
            {
                meter.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (string.Equals(tag.Key, "http.response.status_code", StringComparison.Ordinal) && tag.Value is int status)
                {
                    measured.Add(status);
                }
            }
        });
        listener.Start();

        await using (var host = await FloorHost.StartAsync($"{Floor.PerAddress}=1", $"{Floor.MaxBody}=64"))
        {
            using var client = host.Client();
            using var oversized = await Floor.PostNoteAsync(client, bodyBytes: 65);
            await Floor.StatusesAsync(client, "/ok", 1);
        }

        Assert.Equal([StatusCodes.Status413PayloadTooLarge, StatusCodes.Status429TooManyRequests], measured.Order());
    }

    [Fact]
    public async Task TheRateLimitNeverTouchesAHealthProbeUnderAPathBaseSetBeforeTheFloor()
    {
        var service = new FloorHost.Service(BeforeFloor: app =>
        {
            app.UsePathBase("/base");
            app.UseRouting();
        });
        await using var host = await FloorHost.StartAsync(service, $"{Floor.PerAddress}=1");
        using var client = host.Client();

        var requests = await Floor.StatusesAsync(client, "/base/ok", 2);
        var live = await Floor.StatusesAsync(client, "/base/health/live", 5);
        var ready = await Floor.StatusesAsync(client, "/base/health/ready", 5);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], requests);
        Assert.All([.. live, .. ready], status => Assert.Equal(HttpStatusCode.OK, status));
    }

    [Fact]
    public async Task RoutingAfterTheFloorStopsTheHostNamingTheOrder()
    {
        var service = new FloorHost.Service(AfterFloor: app =>
        {
            app.UsePathBase("/base");
            app.UseRouting();
        });

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var host = await FloorHost.StartAsync(service);
        });

        Assert.Contains("Call UsePathBase and UseRouting before UseHttpFloor", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Tokens.None)]
    [InlineData(Tokens.FromTestIssuer)]
    public async Task TheRateLimitIsOneAllowanceAcrossHttp1AndHttp2(Tokens tokens)
    {
        await using var host = await FloorHost.StartAsync(Environments.Production, tokens, $"{Floor.PerSubject}=2", $"{Floor.PerAddress}=2");
        using var http1 = host.Client();
        using var http2 = host.Client(http2: true);
        if (tokens is Tokens.FromTestIssuer)
        {
            http1.UseBearer(host.Issuer.CreateToken("alice"));
            http2.UseBearer(host.Issuer.CreateToken("alice"));
        }

        Assert.Equal([HttpStatusCode.OK], await Floor.StatusesAsync(http1, "/ok", 1));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(http2, "/ok", 2));
        Assert.Equal([HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(http1, "/ok", 1));
    }

    [Fact]
    public async Task TheRateLimitCountsAnUnmappedRoute()
    {
        await using var host = await FloorHost.StartAsync($"{Floor.PerAddress}=1");
        using var client = host.Client();

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(client, "/no-such-route", 2));
    }

    [Fact]
    public async Task TheRateLimitCountsEachAddressApart()
    {
        await using var host = await FloorHost.StartAsync($"{Floor.PerAddress}=1");
        using var first = host.Client(from: "127.0.0.3");
        using var second = host.Client(from: "127.0.0.4");

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(first, "/ok", 2));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(second, "/ok", 2));
    }

    [Fact]
    public async Task TheRateLimitFollowsATokenSubjectAcrossAddressesAndCountsEachSubjectApart()
    {
        await using var host = await FloorHost.StartAsync(Environments.Production, Tokens.FromTestIssuer, $"{Floor.PerSubject}=2", $"{Floor.PerAddress}=1");
        using var alice = host.ClientOf("alice", from: "127.0.0.3");
        using var aliceElsewhere = host.ClientOf("alice", from: "127.0.0.4");
        using var bob = host.ClientOf("bob", from: "127.0.0.3");

        Assert.Equal([HttpStatusCode.OK], await Floor.StatusesAsync(alice, "/ok", 1));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(aliceElsewhere, "/ok", 2));
        Assert.Equal([HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(alice, "/ok", 1));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(bob, "/ok", 3));
    }

    [Fact]
    public async Task TheRateLimitCountsARefusedTokenAgainstItsAddress()
    {
        await using var host = await FloorHost.StartAsync(Environments.Production, Tokens.FromTestIssuer, $"{Floor.PerAddress}=2");
        using var stranger = host.Client();
        stranger.UseBearer(new TestJwtIssuer().CreateToken("alice"));
        using var alice = host.ClientOf("alice");

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(stranger, "/ok", 3));
        Assert.Equal([HttpStatusCode.OK], await Floor.StatusesAsync(alice, "/ok", 1));
    }

    [Theory]
    [InlineData("2001:db8:1:1::1", "2001:db8:1:1:ffff:ffff:ffff:ffff", HttpStatusCode.TooManyRequests)]
    [InlineData("2001:db8:1:1::1", "2001:db8:1:2::1", HttpStatusCode.OK)]
    [InlineData("fe80::1%1", "fe80::1%2", HttpStatusCode.TooManyRequests)]
    [InlineData("203.0.113.1", "::ffff:203.0.113.1", HttpStatusCode.TooManyRequests)]
    [InlineData("::ffff:203.0.113.1", "::ffff:203.0.113.2", HttpStatusCode.OK)]
    public async Task TheRateLimitCountsAnIPv6ClientByIts64AndAMappedAddressAsIPv4(string first, string second, HttpStatusCode secondsAnswer)
    {
        await using var host = await FloorHost.StartAsync($"{Floor.TrustedProxies}=127.0.0.2", $"{Floor.PerAddress}=1");
        using var firstClient = host.Client(from: "127.0.0.2");
        firstClient.DefaultRequestHeaders.Add("X-Forwarded-For", first);
        using var secondClient = host.Client(from: "127.0.0.2");
        secondClient.DefaultRequestHeaders.Add("X-Forwarded-For", second);

        Assert.Equal([HttpStatusCode.OK], await Floor.StatusesAsync(firstClient, "/ok", 1));
        Assert.Equal([secondsAnswer], await Floor.StatusesAsync(secondClient, "/ok", 1));
    }
}
