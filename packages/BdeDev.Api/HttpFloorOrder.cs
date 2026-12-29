using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Api;

internal sealed class HttpFloorOrder : IHostedService
{
    private const string SetOnceTheServiceCallsUseRouting = "__EndpointRouteBuilder";

    private IApplicationBuilder? _routedAfterTheFloorIfMarked;

    public void FloorIsAddedTo(IApplicationBuilder app) =>
        _routedAfterTheFloorIfMarked = IsRouted(app) ? null : app;

    public Task StartAsync(CancellationToken cancellationToken) =>
        _routedAfterTheFloorIfMarked is { } app && IsRouted(app)
            ? throw new InvalidOperationException(
                "UseRouting is called after UseHttpFloor, so the floor cannot see which endpoint a request is for and would limit the health probes. Call UsePathBase and UseRouting before UseHttpFloor.")
            : Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static bool IsRouted(IApplicationBuilder app) => app.Properties.ContainsKey(SetOnceTheServiceCallsUseRouting);
}
