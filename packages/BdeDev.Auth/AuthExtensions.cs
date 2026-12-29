using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;

namespace BdeDev.Auth;

/// <summary>JWT bearer authentication on every route, read from <see cref="Section"/>.</summary>
public static class AuthExtensions
{
    /// <summary>The configuration section the Bearer scheme reads.</summary>
    public const string Section = "Authentication:Schemes:Bearer";

    /// <summary>
    /// Adds the Bearer scheme with claims kept as the token carries them, refuses to start without an
    /// authority (or signing keys) and an audience, requires an authenticated caller on every endpoint
    /// that does not allow anonymous access, and declares the bearer scheme in every OpenAPI document.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    public static WebApplicationBuilder AddAuth(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure(options => options.MapInboundClaims = false)
            .Validate(
                options => !string.IsNullOrEmpty(options.Authority) || HasSigningKey(options),
                $"{Section} needs an Authority, or signing keys from `dotnet user-jwts create` in Development.")
            .Validate(
                HasAudience,
                $"{Section} needs a ValidAudience (or ValidAudiences).")
            .ValidateOnStart();

        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        builder.Services.ConfigureAll<OpenApiOptions>(options => options.AddBearerSecurityScheme());
        return builder;
    }

    private static bool HasSigningKey(JwtBearerOptions options) =>
        options.TokenValidationParameters.IssuerSigningKey is not null
        || options.TokenValidationParameters.IssuerSigningKeys?.Any() == true;

    private static bool HasAudience(JwtBearerOptions options) =>
        !string.IsNullOrEmpty(options.Audience)
        || !string.IsNullOrEmpty(options.TokenValidationParameters.ValidAudience)
        || options.TokenValidationParameters.ValidAudiences?.Any() == true;
}
