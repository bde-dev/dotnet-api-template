using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BdeDev.Observability.Tests.Infrastructure;

public sealed class ObservedHost : IAsyncDisposable
{
    public const string ServiceName = "BdeDev.Observability.Tests";

    private static readonly string[] _fastExport =
    [
        "OTEL_BSP_SCHEDULE_DELAY=100",
        "OTEL_METRIC_EXPORT_INTERVAL=200",
    ];

    private readonly WebApplication _app;
    private readonly ProcessEnvironmentScope _environment;
    private readonly string _contentRoot;
    private readonly HttpClient _client;
    private bool _disposed;

    private ObservedHost(WebApplication app, ProcessEnvironmentScope environment, string contentRoot, string address)
    {
        _app = app;
        _environment = environment;
        _contentRoot = contentRoot;
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public ILogger<ObservedHost> Logger => _app.Services.GetRequiredService<ILogger<ObservedHost>>();

    public ILoggerFactory Loggers => _app.Services.GetRequiredService<ILoggerFactory>();

    public static async Task<ObservedHost> StartAsync(
        [StringSyntax(StringSyntaxAttribute.Json)] string? bakedAppsettings = null,
        IEnumerable<string>? environmentAssignments = null)
    {
        var contentRoot = Directory.CreateTempSubdirectory("bdedev-observability-").FullName;
        if (bakedAppsettings is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(contentRoot, "appsettings.json"), bakedAppsettings);
        }

        var scope = new ProcessEnvironmentScope([.. environmentAssignments ?? [], .. _fastExport]);
        var started = false;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = ServiceName,
                ContentRootPath = contentRoot,
                EnvironmentName = Environments.Production,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.ConfigureObservability();

            var app = builder.Build();
            app.MapGet("/ping", (ILogger<ObservedHost> logger) =>
            {
                TestLog.PingServed(logger);
                return Results.Ok("pong");
            });
            await app.StartAsync();

            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            started = true;
            return new ObservedHost(app, scope, contentRoot, address);
        }
        finally
        {
            if (!started)
            {
                ReleaseEnvironmentVariablesAfterFailedStart(scope, contentRoot);
            }
        }
    }

    public Task<HttpResponseMessage> PingAsync(CancellationToken cancellationToken) =>
        _client.GetAsync(new Uri("/ping", UriKind.Relative), cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _client.Dispose();
        try
        {
            await _app.DisposeAsync();
        }
        finally
        {
            _environment.Dispose();
            Directory.Delete(_contentRoot, recursive: true);
        }
    }

    private static void ReleaseEnvironmentVariablesAfterFailedStart(ProcessEnvironmentScope scope, string contentRoot)
    {
        scope.Dispose();
        Directory.Delete(contentRoot, recursive: true);
    }
}
