using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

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
    /// <c>/health/ready</c>, which runs every check tagged <see cref="ReadyTag"/>. Anyone may ask, so callers
    /// share one run and its result for a second, and a run longer than five seconds counts as unhealthy.
    /// While a check hangs past that, the answer stays unhealthy and no second copy of it is started.
    /// </summary>
    /// <param name="app">The built application.</param>
    public static WebApplication MapHealth(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous()
            .DisableRateLimiting();
        app.Map("/health/ready", new SharedReadiness(app.Services.GetRequiredService<HealthCheckService>()).AnswerAsync)
            .ExcludeFromDescription()
            .AllowAnonymous()
            .DisableRateLimiting();
        return app;
    }
}
