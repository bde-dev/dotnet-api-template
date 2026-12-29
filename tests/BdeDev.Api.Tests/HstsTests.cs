using Microsoft.Extensions.Hosting;

namespace BdeDev.Api.Tests;

public sealed class HstsTests
{
    private const string OneYear = "max-age=31536000";

    [Theory]
    [InlineData("/ok", HttpStatusCode.OK)]
    [InlineData("/no-such-route", HttpStatusCode.NotFound)]
    [InlineData("/boom", HttpStatusCode.InternalServerError)]
    public async Task HstsIsOneYearForThisHostAloneOverHttpsOutsideDevelopment(string path, HttpStatusCode expected)
    {
        await using var host = await FloorHost.StartAsync();
        using var client = host.Client(https: true);

        using var response = await GetAsync(client, path);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal([OneYear], response.Headers.GetValues(Floor.Hsts), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("/ok", HttpStatusCode.OK)]
    [InlineData("/boom", HttpStatusCode.InternalServerError)]
    public async Task HstsIsNeverSentInDevelopment(string path, HttpStatusCode expected)
    {
        await using var host = await FloorHost.StartAsync(Environments.Development, Tokens.None);
        using var client = host.Client(https: true);

        using var response = await GetAsync(client, path);

        Assert.Equal(expected, response.StatusCode);
        Assert.False(response.Headers.Contains(Floor.Hsts));
    }

    [Theory]
    [InlineData(false, FloorHost.PublicName)]
    [InlineData(true, "localhost")]
    public async Task HstsIsNotSentOverHttpOrToLocalhost(bool https, string hostName)
    {
        await using var host = await FloorHost.StartAsync();
        using var client = host.Client(https: https, hostName: hostName);

        using var response = await GetAsync(client, "/ok");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains(Floor.Hsts));
    }

    [Fact]
    public async Task HstsIsSentWhenATrustedProxyTerminatedHttps()
    {
        await using var host = await FloorHost.StartAsync($"{Floor.TrustedProxies}=127.0.0.2");
        using var client = host.Client(from: "127.0.0.2");
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        using var response = await GetAsync(client, "/ok");

        Assert.Equal([OneYear], response.Headers.GetValues(Floor.Hsts), StringComparer.Ordinal);
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) =>
        client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
}
