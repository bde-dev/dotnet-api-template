using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scalar.AspNetCore;

namespace BdeDev.Api;

/// <summary>The surface every BdeDev minimal API starts from, whichever other packages it takes.</summary>
public static class ApiExtensions
{
    /// <summary>
    /// Registers the OpenAPI document, problem+json for every error, the health check service,
    /// the services <see cref="HttpFloor.UseHttpFloor"/> needs,
    /// and every FluentValidation validator declared in the assembly of <typeparamref name="TAssemblyMarker"/>.
    /// </summary>
    /// <typeparam name="TAssemblyMarker">Any type in the app's own assembly, usually <c>Program</c>.</typeparam>
    /// <param name="builder">The application builder.</param>
    public static WebApplicationBuilder AddApi<TAssemblyMarker>(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOpenApi();
        builder.Services.AddProblemDetails();
        builder.Services.AddHealthChecks();
        builder.Services.AddRateLimiter(_ => { });
        builder.Services.AddSingleton<HttpFloorOrder>();
        builder.Services.AddHostedService(services => services.GetRequiredService<HttpFloorOrder>());
        builder.Services.AddValidatorsFromAssemblyContaining<TAssemblyMarker>();
        return builder;
    }

    /// <summary>
    /// Maps the OpenAPI document and the Scalar reference page, both anonymous, in Development only;
    /// any other environment serves neither.
    /// </summary>
    /// <param name="app">The built application.</param>
    public static WebApplication MapApiReference(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi().AllowAnonymous();
            app.MapScalarApiReference().AllowAnonymous();
        }

        return app;
    }
}
