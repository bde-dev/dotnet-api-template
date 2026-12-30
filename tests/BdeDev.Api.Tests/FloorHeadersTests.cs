using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Api.Tests;

public sealed class FloorHeadersTests
{
    [Theory]
    [InlineData("Production", false, false)]
    [InlineData("Production", false, true)]
    [InlineData("Production", true, false)]
    [InlineData("Production", true, true)]
    [InlineData("Development", false, false)]
    [InlineData("Development", false, true)]
    [InlineData("Development", true, false)]
    [InlineData("Development", true, true)]
    public async Task EveryKindOfAnswerCarriesTheHeaderSetAndNamesNoServer(string environment, bool https, bool http2)
    {
        await using var host = await FloorHost.StartAsync(environment, Tokens.None, $"{Floor.MaxBody}=64", $"{Floor.PerAddress}=6");
        using var client = host.Client(https: https, http2: http2);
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
        HttpResponseMessage[] answers = [ok, cached, unmapped, unhandled, malformed, oversized, limited, probe];
        Assert.All(answers, Floor.AssertHeaders);
        Assert.All(answers, answer => Assert.Equal(http2 ? HttpVersion.Version20 : HttpVersion.Version11, answer.Version));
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

    [Theory]
    [InlineData(null, "frame-ancestors 'none'")]
    [InlineData("default-src 'none'", "default-src 'none' | frame-ancestors 'none'")]
    [InlineData("default-src 'none'; Frame-Ancestors https://partner.example", "default-src 'none'; Frame-Ancestors https://partner.example")]
    [InlineData("default-src 'none';\tFRAME-ANCESTORS\thttps://partner.example", "default-src 'none';\tFRAME-ANCESTORS\thttps://partner.example")]
    [InlineData("frame-ancestors-of-mine 'none'", "frame-ancestors-of-mine 'none' | frame-ancestors 'none'")]
    [InlineData("default-src 'none'; report-uri /frame-ancestors", "default-src 'none'; report-uri /frame-ancestors | frame-ancestors 'none'")]
    public async Task AContentPolicyTheServiceSetIsKeptAndFramingIsDeniedUnlessItSpeaksOfIt(string? own, string expected)
    {
        await using var host = await FloorHost.StartAsync(new FloorHost.Service(AfterFloor: app => app.MapGet("/page", (HttpContext http) =>
        {
            http.Response.Headers.ContentSecurityPolicy = own;
            return "page";
        })));
        using var client = host.Client();

        using var response = await GetAsync(client, "/page");

        Assert.Equal(expected, string.Join(" | ", response.Headers.GetValues("Content-Security-Policy")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusedTokenCarriesTheHeaderSetAndIsLimitedWhetherOrNotTheServiceCallsAuthorizationToo(bool called)
    {
        var service = new FloorHost.Service(AfterFloor: app =>
        {
            if (called)
            {
                app.UseAuthorization();
            }
        });
        await using var host = await FloorHost.StartAsync(Environments.Production, Tokens.FromTestIssuer, service, $"{Floor.PerAddress}=2");
        using var client = host.Client();
        using var alice = host.ClientOf("alice");

        using var response = await GetAsync(client, "/ok");
        var next = await Floor.StatusesAsync(client, "/ok", 2);

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], next);
        Assert.Equal([HttpStatusCode.OK], await Floor.StatusesAsync(alice, "/ok", 1));

        Floor.AssertProblem(HttpStatusCode.Unauthorized, response);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => string.Equals(challenge.Scheme, "Bearer", StringComparison.Ordinal));
        Floor.AssertHeaders(response);
    }

    [Fact]
    public async Task APreflightIsAnsweredWhenTheServiceAllowsAnOriginBeforeTheFloor()
    {
        const string origin = "https://app.example";
        var service = new FloorHost.Service(
            Services: builder => builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy.WithOrigins(origin).AllowAnyHeader())),
            BeforeFloor: app => app.UseCors());
        await using var host = await FloorHost.StartAsync(Environments.Production, Tokens.FromTestIssuer, service);
        using var client = host.Client();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, new Uri("/ok", UriKind.Relative));
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "GET");

        using var response = await client.SendAsync(preflight, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([origin], response.Headers.GetValues("Access-Control-Allow-Origin"), StringComparer.Ordinal);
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
