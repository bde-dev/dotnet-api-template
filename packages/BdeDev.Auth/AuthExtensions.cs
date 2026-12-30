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
    /// A token whose <c>sub</c> claim is missing or blank names no caller and is refused as an invalid token.
    /// A service that sets its own <see cref="JwtBearerOptions.Events"/> with <c>Configure</c> keeps that refusal, which runs
    /// before its <see cref="JwtBearerEvents.OnTokenValidated"/>. One that sets an events type, or replaces the events in a
    /// <c>PostConfigure</c> of its own, loses it and refuses such tokens itself.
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
            .PostConfigure(RefuseTokensWithoutASubject)
            .ValidateOnStart();

        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        builder.Services.ConfigureAll<OpenApiOptions>(options => options.AddBearerSecurityScheme());
        return builder;
    }

    private static void RefuseTokensWithoutASubject(JwtBearerOptions options)
    {
        options.Events ??= new JwtBearerEvents();
        var next = options.Events.OnTokenValidated;
        options.Events.OnTokenValidated = context =>
        {
            if (string.IsNullOrWhiteSpace(context.Principal?.FindFirst("sub")?.Value))
            {
                context.Fail("The token carries no sub claim.");
                return Task.CompletedTask;
            }

            return next(context);
        };
    }

    private static bool HasSigningKey(JwtBearerOptions options) =>
        options.TokenValidationParameters.IssuerSigningKey is not null
        || options.TokenValidationParameters.IssuerSigningKeys?.Any() == true;

    private static bool HasAudience(JwtBearerOptions options) =>
        !string.IsNullOrEmpty(options.Audience)
        || !string.IsNullOrEmpty(options.TokenValidationParameters.ValidAudience)
        || options.TokenValidationParameters.ValidAudiences?.Any() == true;
}
