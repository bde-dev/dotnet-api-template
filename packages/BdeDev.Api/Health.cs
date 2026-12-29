using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
    /// While a check hangs past that, the answer stays unhealthy and no second copy of it is started, until
    /// after a minute it is given up with a warning that names it and the checks run once more.
    /// </summary>
    /// <param name="app">The built application.</param>
    public static WebApplication MapHealth(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous()
            .DisableRateLimiting();
        app.Map("/health/ready", Readiness(app.Services).AnswerAsync)
            .ExcludeFromDescription()
            .AllowAnonymous()
            .DisableRateLimiting();
        return app;
    }

    private static SharedReadiness Readiness(IServiceProvider services) => new(
        services.GetRequiredService<HealthCheckService>(),
        [.. services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Where(check => check.Tags.Contains(ReadyTag)).Select(check => check.Name)],
        services.GetService<TimeProvider>() ?? TimeProvider.System,
        services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Health)));
}
