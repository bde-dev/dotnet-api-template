using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Discord.Tests.Infrastructure;

public sealed class DiscordHost : IAsyncDisposable
{
    public const string ServiceName = "BdeDev.Discord.Tests";

    private static readonly TimeSpan _betweenLooks = TimeSpan.FromMilliseconds(50);

    private readonly WebApplication _app;
    private readonly ProcessEnvironmentScope _environment;
    private bool _stopped;

    private DiscordHost(WebApplication app, ProcessEnvironmentScope environment, OtlpReceiver telemetry)
    {
        _app = app;
        _environment = environment;
        Telemetry = telemetry;
        Http = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()) };
    }

    public OtlpReceiver Telemetry { get; }

    public HttpClient Http { get; }

    public IServiceProvider Services => _app.Services;

    public bool Stopping => _app.Lifetime.ApplicationStopping.IsCancellationRequested;

    public static async Task<DiscordHost> StartAsync(
        FakeDiscord discord,
        Action<DiscordBotModules> bot,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? services = null,
        Action<IServiceCollection>? servicesBeforeTheBot = null)
    {
        ArgumentNullException.ThrowIfNull(discord);
        var telemetry = new OtlpReceiver();
        var environment = new ProcessEnvironmentScope(
        [
            $"OTEL_EXPORTER_OTLP_ENDPOINT={telemetry.Endpoint}",
            "OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf",
            "OTEL_BSP_SCHEDULE_DELAY=100",
            "OTEL_METRIC_EXPORT_INTERVAL=200",
        ]);
        WebApplication? app = null;
        try
        {
            app = Build(discord, bot, settings, services, servicesBeforeTheBot);
            await app.StartAsync();
            return new DiscordHost(app, environment, telemetry);
        }
        catch
        {
            if (app is not null)
            {
                await app.DisposeAsync();
            }

            environment.Dispose();
            telemetry.Dispose();
            throw;
        }
    }

    public Task<HttpStatusCode> ReadinessAsync() =>
        Services.GetRequiredService<TimeProvider>() is SteppedClock ? ReadinessOfTheChecksAsync() : ReadinessOfTheEndpointAsync();

    public async Task<bool> BecomesAsync(HttpStatusCode expected, TimeSpan within)
    {
        var started = Stopwatch.GetTimestamp();
        while (await ReadinessAsync() != expected)
        {
            if (Stopwatch.GetElapsedTime(started) > within)
            {
                return false;
            }

            await Task.Delay(_betweenLooks);
        }

        return true;
    }

    public async Task StopAndFlushAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        try
        {
            await _app.StopAsync();
        }
        finally
        {
            await _app.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAndFlushAsync();
        }
        finally
        {
            Http.Dispose();
            _environment.Dispose();
            Telemetry.Dispose();
        }
    }

    private async Task<HttpStatusCode> ReadinessOfTheEndpointAsync()
    {
        using var answer = await Http.GetAsync(new Uri("/health/ready", UriKind.Relative));
        return answer.StatusCode;
    }

    private async Task<HttpStatusCode> ReadinessOfTheChecksAsync()
    {
        var report = await Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(check => check.Tags.Contains(Health.ReadyTag));
        return report.Status is HealthStatus.Unhealthy ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK;
    }

    private static WebApplication Build(
        FakeDiscord discord,
        Action<DiscordBotModules> bot,
        IReadOnlyDictionary<string, string?>? settings,
        Action<IServiceCollection>? services,
        Action<IServiceCollection>? servicesBeforeTheBot)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = ServiceName,
            EnvironmentName = Environments.Production,
        });
        var chosen = settings ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        builder.Configuration.AddInMemoryCollection(chosen);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.ConfigureObservability();
        if (servicesBeforeTheBot is null)
        {
            builder.AddDiscordBot(bot);
            builder.WebHost.UseDiscord(discord);
        }
        else
        {
            builder.WebHost.UseDiscord(discord);
            servicesBeforeTheBot(builder.Services);
            builder.AddDiscordBot(bot);
        }

        builder.Configuration.AddInMemoryCollection(chosen);
        builder.Services.AddHealthChecks();
        services?.Invoke(builder.Services);

        var app = builder.Build();
        app.MapHealth();
        return app;
    }
}
