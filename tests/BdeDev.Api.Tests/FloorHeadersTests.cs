using Microsoft.Extensions.Hosting;

namespace BdeDev.Api.Tests;

public sealed class FloorHeadersTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task EveryKindOfAnswerCarriesTheHeaderSetAndNamesNoServer(string environment)
    {
        await using var host = await FloorHost.StartAsync(environment, Tokens.None, $"{Floor.MaxBody}=64", $"{Floor.PerAddress}=6");
        using var client = host.Client();
        client.DefaultRequestHeaders.Add("Origin", "https://elsewhere.example");

        using var ok = await GetAsync(client, "/ok");
        using var cached = await GetAsync(client, "/cached");
        using var unmapped = await GetAsync(client, "/no-such-route");
        using var unhandled = await GetAsync(client, "/boom");
        using var malformed = await client.PostAsync(new Uri("/notes", UriKind.Relative), new StringContent("{", new System.Net.Http.Headers.MediaTypeHeaderValue("application/json")), TestContext.Current.CancellationToken);
        using var oversized = await Floor.PostNoteAsync(client, bodyBytes: 65);
        using var limited = await GetAsync(client, "/ok");
        using var probe = await GetAsync(client, "/health/live");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, cached.StatusCode);
        Floor.AssertProblem(HttpStatusCode.NotFound, unmapped);
        Floor.AssertProblem(HttpStatusCode.InternalServerError, unhandled);
        Floor.AssertProblem(HttpStatusCode.BadRequest, malformed);
        Floor.AssertProblem(HttpStatusCode.RequestEntityTooLarge, oversized);
        Floor.AssertProblem(HttpStatusCode.TooManyRequests, limited);
        Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
        Assert.All([ok, cached, unmapped, unhandled, malformed, oversized, limited, probe], Floor.AssertHeaders);
    }

    [Fact]
    public async Task ACrossOriginPreflightGetsNoPermission()
    {
        await using var host = await FloorHost.StartAsync();
        using var client = host.Client();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, new Uri("/ok", UriKind.Relative));
        preflight.Headers.Add("Origin", "https://elsewhere.example");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");

        using var response = await client.SendAsync(preflight, TestContext.Current.CancellationToken);

        Assert.False(response.IsSuccessStatusCode);
        Floor.AssertHeaders(response);
    }

    [Fact]
    public async Task ARefusedTokenCarriesTheHeaderSet()
    {
        await using var host = await FloorHost.StartAsync(Environments.Production, Tokens.FromTestIssuer);
        using var client = host.Client();

        using var response = await GetAsync(client, "/ok");

        Floor.AssertProblem(HttpStatusCode.Unauthorized, response);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => string.Equals(challenge.Scheme, "Bearer", StringComparison.Ordinal));
        Floor.AssertHeaders(response);
    }

    [Fact]
    public async Task ATokenCheckThatThrowsStillAnswersAProblemWithTheHeaderSet()
    {
        await using var host = await FloorHost.StartAsync(Environments.Production, Tokens.FromTestIssuerWithACheckThatThrows);
        using var client = host.ClientOf("alice");

        using var response = await GetAsync(client, "/ok");

        Floor.AssertProblem(HttpStatusCode.InternalServerError, response);
        Floor.AssertHeaders(response);
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) =>
        client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
}
