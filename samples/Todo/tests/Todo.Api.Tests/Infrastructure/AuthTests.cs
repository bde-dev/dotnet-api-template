using System.Net;
using BdeDev.Testing.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Todo.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class AuthTests(ApiFixture factory)
{
    private static readonly Uri _lists = new("/lists", UriKind.Relative);
    private static readonly Uri _me = new("/me", UriKind.Relative);

    [Fact]
    public async Task NoTokenIsChallenged()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.GetAsync(_lists, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => string.Equals(h.Scheme, "Bearer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TestSignedTokenIsAccepted()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(_lists, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StrangersTokenIsRejected()
    {
        using var client = factory.CreateClient();
        client.UseBearer(new TestJwtIssuer().CreateToken("alice"));

        using var response = await client.GetAsync(_lists, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredTokenIsRejected()
    {
        using var client = factory.CreateClient();
        client.UseBearer(factory.Jwt.CreateToken("alice", lifetime: TimeSpan.FromMinutes(-10)));

        using var response = await client.GetAsync(_lists, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public async Task TokenWithoutASubjectIsRejected(string? subject)
    {
        using var client = factory.CreateClient();
        client.UseBearer(TokenWithSubject(factory.Jwt, subject));

        using var response = await client.GetAsync(_me, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => string.Equals(h.Scheme, "Bearer", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Configure")]
    [InlineData("PostConfigure")]
    [InlineData("EventsType")]
    public async Task AServiceWithItsOwnBearerEventsStillRejectsATokenWithoutASubject(string setBy)
    {
        var events = new EventsThatCallNoBase();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => _ = setBy switch
        {
            "Configure" => services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options => options.Events = events),
            "PostConfigure" => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options => options.Events = events),
            _ => services.AddSingleton(events)
                .Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options => options.EventsType = typeof(EventsThatCallNoBase)),
        }));
        using var named = host.CreateClient();
        using var nameless = host.CreateClient().UseBearer(TokenWithSubject(factory.Jwt, subject: null));

        using var accepted = await named.GetAsync(_me, TestContext.Current.CancellationToken);
        using var refused = await nameless.GetAsync(_me, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Contains(refused.Headers.WwwAuthenticate, h => h.Parameter?.Contains("invalid_token", StringComparison.Ordinal) == true);
        Assert.Equal(1, events.Validated);
    }

    [Theory]
    [InlineData("the older validators")]
    [InlineData("a handler in place of ours")]
    [InlineData("a handler added after ours")]
    public async Task AServiceWithItsOwnTokenValidationStillRejectsATokenWithoutASubject(string validation)
    {
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                switch (validation)
                {
                    case "the older validators":
                        options.UseSecurityTokenValidators = true;
                        break;
                    case "a handler in place of ours":
                        options.TokenHandlers.Clear();
                        options.TokenHandlers.Add(new JsonWebTokenHandler { MapInboundClaims = false });
                        break;
                    default:
                        options.TokenHandlers.Add(new JsonWebTokenHandler { MapInboundClaims = false });
                        break;
                }
            })));
        using var named = host.CreateClient();
        using var nameless = host.CreateClient().UseBearer(TokenWithSubject(factory.Jwt, subject: null));

        using var accepted = await named.GetAsync(_me, TestContext.Current.CancellationToken);
        using var refused = await nameless.GetAsync(_me, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Contains(refused.Headers.WwwAuthenticate, h => h.Parameter?.Contains("invalid_token", StringComparison.Ordinal) == true);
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

    private static string TokenWithSubject(TestJwtIssuer issuer, string? subject) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer.Issuer,
            Audience = issuer.Audience,
            Claims = subject is null ? null : new Dictionary<string, object>(StringComparer.Ordinal) { ["sub"] = subject },
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(issuer.Key, SecurityAlgorithms.HmacSha256),
        });

    private sealed class EventsThatCallNoBase : JwtBearerEvents
    {
        public int Validated { get; private set; }

        public override Task TokenValidated(TokenValidatedContext context)
        {
            Validated++;
            return Task.CompletedTask;
        }
    }
}
