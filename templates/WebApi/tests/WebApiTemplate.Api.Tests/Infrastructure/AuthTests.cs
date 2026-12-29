using System.Net;
using BdeDev.Testing.Jwt;

namespace WebApiTemplate.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class AuthTests(ApiFixture factory)
{
    private static readonly Uri _todos = new("/todos", UriKind.Relative);
    private static readonly Uri _me = new("/me", UriKind.Relative);

    [Fact]
    public async Task NoTokenIsChallenged()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.GetAsync(_todos, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => string.Equals(h.Scheme, "Bearer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TestSignedTokenIsAccepted()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(_todos, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StrangersTokenIsRejected()
    {
        using var client = factory.CreateClient();
        client.UseBearer(new TestJwtIssuer().CreateToken("alice"));

        using var response = await client.GetAsync(_todos, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredTokenIsRejected()
    {
        using var client = factory.CreateClient();
        client.UseBearer(factory.Jwt.CreateToken("alice", lifetime: TimeSpan.FromMinutes(-10)));

        using var response = await client.GetAsync(_todos, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthIsAnonymous(string path)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task MeEchoesTheTokensSubject()
    {
        using var client = factory.CreateClient();
        client.UseBearer(factory.Jwt.CreateToken("alice"));

        var me = await client.GetFromJsonAsync<GetCaller.Response>(_me, TestContext.Current.CancellationToken);

        Assert.Equal("alice", me?.Subject);
    }
}
