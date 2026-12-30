using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BdeDev.Discord.Gateway;

internal sealed class GatewayHealthCheck(GatewayConnection connection) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(connection.IsReady
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The bot holds no ready session on the Discord gateway."));
}
