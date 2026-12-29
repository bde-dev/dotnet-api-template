namespace BdeDev.Api.Tests;

public sealed class ForwardedHeadersTests
{
    private const string Proxy = "127.0.0.2";
    private const string InnerProxy = "127.0.1.9";
    private const string Stranger = "127.0.0.3";
    private const string Visitor = "203.0.113.7";

    [Theory]
    [InlineData("127.0.0.2")]
    [InlineData("127.0.0.2/32")]
    [InlineData("10.0.0.0/8, 127.0.0.2")]
    public async Task ANamedProxyIsBelieved(string trusted)
    {
        await using var host = await FloorHost.StartAsync($"{Floor.TrustedProxies}={trusted}");
        using var client = Forwarding(host, from: Proxy, Visitor);

        Assert.Equal(new FloorHost.Seen("https", Visitor, Subject: null), await SeenAsync(client));
    }

    [Fact]
    public async Task EachNamedProxyInAChainIsBelievedAndTheFirstUnnamedAddressIsTheClient()
    {
        await using var host = await FloorHost.StartAsync($"{Floor.TrustedProxies}={Proxy},{InnerProxy}");
        using var client = Forwarding(host, from: Proxy, $"198.51.100.1, {Visitor}, {InnerProxy}", "https, https, https");

        Assert.Equal(Visitor, (await SeenAsync(client)).Address);
    }

    [Theory]
    [InlineData("127.0.0.2", Stranger)]
    [InlineData("", Stranger)]
    [InlineData("", "127.0.0.1")]
    [InlineData("127.0.0.2", "127.0.0.1")]
    public async Task AnyOtherSourceChangesNothing(string trusted, string from)
    {
        await using var host = await FloorHost.StartAsync($"{Floor.TrustedProxies}={trusted}");
        using var client = Forwarding(host, from, Visitor);

        Assert.Equal(new FloorHost.Seen("http", from, Subject: null), await SeenAsync(client));
    }

    [Theory]
    [InlineData("")]
    [InlineData(Proxy)]
    public async Task TheFrameworksTrustEveryoneSwitchHasNoEffect(string trusted)
    {
        await using var host = await FloorHost.StartAsync("ASPNETCORE_FORWARDEDHEADERS_ENABLED=true", $"{Floor.TrustedProxies}={trusted}");
        using var client = Forwarding(host, from: Stranger, Visitor);

        Assert.Equal(new FloorHost.Seen("http", Stranger, Subject: null), await SeenAsync(client));
    }

    [Fact]
    public async Task AnUntrustedForwardedHeadersValueBuysNoFreshAllowance()
    {
        await using var host = await FloorHost.StartAsync($"{Floor.TrustedProxies}={Proxy}", $"{Floor.PerAddress}=1");
        using var first = Forwarding(host, from: Stranger, "203.0.113.1");
        using var second = Forwarding(host, from: Stranger, "203.0.113.2");

        Assert.Equal([HttpStatusCode.OK], await Floor.StatusesAsync(first, "/ok", 1));
        Assert.Equal([HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(second, "/ok", 1));
    }

    [Fact]
    public async Task ClientsBehindANamedProxyAreCountedApart()
    {
        await using var host = await FloorHost.StartAsync($"{Floor.TrustedProxies}={Proxy}", $"{Floor.PerAddress}=1");
        using var first = Forwarding(host, from: Proxy, "203.0.113.1");
        using var second = Forwarding(host, from: Proxy, "203.0.113.2");

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(first, "/ok", 2));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], await Floor.StatusesAsync(second, "/ok", 2));
    }

    private static HttpClient Forwarding(FloorHost host, string from, string forwardedFor, string forwardedProto = "https")
    {
        var client = host.Client(from);
        client.DefaultRequestHeaders.Add("X-Forwarded-For", forwardedFor);
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", forwardedProto);
        return client;
    }

    private static async Task<FloorHost.Seen> SeenAsync(HttpClient client) =>
        Assert.IsType<FloorHost.Seen>(await client.GetFromJsonAsync<FloorHost.Seen>(new Uri("/seen", UriKind.Relative), TestContext.Current.CancellationToken));
}
