using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace BdeDev.Testing.Jwt;

public static class TestJwtExtensions
{
    /// <summary>
    /// Points the app's bearer <paramref name="scheme"/> at <paramref name="issuer"/>: its
    /// key, issuer and audience replace whatever configuration set, and no OIDC metadata
    /// is fetched. Call from <c>ConfigureWebHost</c>; every other validation (signature,
    /// issuer, audience, lifetime) runs exactly as in production.
    /// </summary>
    public static IWebHostBuilder UseTestJwt(
        this IWebHostBuilder builder, TestJwtIssuer issuer, string scheme = JwtBearerDefaults.AuthenticationScheme)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(issuer);
        return builder.ConfigureServices(services => services.PostConfigure<JwtBearerOptions>(scheme, options =>
        {
            RemoveEveryOidcMetadataSource(options);
            options.RequireHttpsMetadata = false;

            var parameters = options.TokenValidationParameters;
            parameters.IssuerSigningKey = issuer.Key;
            parameters.IssuerSigningKeys = null;
            parameters.ValidIssuer = issuer.Issuer;
            parameters.ValidIssuers = null;
            parameters.ValidAudience = issuer.Audience;
            parameters.ValidAudiences = null;
        }));
    }

    /// <summary>Sends <paramref name="token"/> as the bearer on every request from <paramref name="client"/>.</summary>
    public static HttpClient UseBearer(this HttpClient client, string token)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static void RemoveEveryOidcMetadataSource(JwtBearerOptions options)
    {
        options.Authority = null;
        options.MetadataAddress = null!;
        options.Configuration = null;
        options.ConfigurationManager = null;
    }
}
