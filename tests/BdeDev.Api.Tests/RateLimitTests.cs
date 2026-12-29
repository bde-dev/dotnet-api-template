using System.Globalization;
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
