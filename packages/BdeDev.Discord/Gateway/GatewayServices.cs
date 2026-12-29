using Microsoft.Extensions.DependencyInjection;
using NetCord.Hosting;
using NetCord.Hosting.Gateway;
using OpenTelemetry.Metrics;

namespace BdeDev.Discord.Gateway;

internal static class GatewayServices
{
    private const string HealthCheckName = "discord-gateway";
    private const string NetCordMeterName = "NetCord.Gateway.GatewayClient";

    public static IServiceCollection AddGatewayLifecycle(this IServiceCollection services)
    {
        services.AddSingleton<HeartbeatWatch>();
        services.ConfigureAfterTheApp<GatewayClientOptions>((options, provider) =>
        {
            options.AutoStartStop = false;
            provider.GetRequiredService<HeartbeatWatch>().Watch(options);
        });

        services.AddSingleton<ITokenFactory, BotTokenFactory>();
        services.AddSingleton<GatewayConnection>();
        services.AddSingleton<CommandRegistrar>();
        services.AddSingleton<InteractionsEndpointCheck>();
        services.AddHostedService<GatewayLifecycle>();

        services.AddHealthChecks().AddCheck<GatewayHealthCheck>(HealthCheckName, tags: [Health.ReadyTag]);
        services.ConfigureOpenTelemetryMeterProvider(metrics => metrics
            .AddMeter(NetCordMeterName)
            .AddMeter(GatewayConnection.MeterName));
        return services;
    }
}
