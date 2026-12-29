using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace BdeDev.Api;

/// <summary>
/// The liveness and readiness endpoints, anonymous because the platform probing them holds no token,
/// and outside the request rate because a refused probe restarts a healthy service.
/// </summary>
public static class Health
{
    /// <summary>The tag a health check carries to count toward readiness.</summary>
    public const string ReadyTag = "ready";

    /// <summary>
    /// Maps <c>/health/live</c>, which answers while the process runs and runs no check, and
    /// <c>/health/ready</c>, which runs every check tagged <see cref="ReadyTag"/>.
    /// </summary>
    /// <param name="app">The built application.</param>
    public static WebApplication MapHealth(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous()
            .DisableRateLimiting();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadyTag),
        }).AllowAnonymous().DisableRateLimiting();
        return app;
    }
}
