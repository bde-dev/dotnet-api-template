using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Enrichers.Span;
using Serilog.Events;
using Serilog.Sinks.OpenTelemetry;

namespace BdeDev.Observability;

/// <summary>
/// Concern boundary is the signal: traces and metrics ride the OpenTelemetry SDK,
/// logs ride Serilog with its OTLP sink. All three retarget through the standard OTEL_* environment variables.
/// </summary>
public static class ObservabilityExtensions
{
    private const string LevelKey = "LOG_LEVEL";
    private const string ServiceNameKey = "OTEL_SERVICE_NAME";
    private const string LevelNames = "Trace (or Verbose), Debug, Information (or Info), Warning (or Warn), Error, Critical (or Fatal)";
    private const string EndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private static readonly TimeSpan _defaultExportTimeout = TimeSpan.FromSeconds(2);

    /// <param name="builder">The application builder.</param>
    /// <param name="tracing">Extra tracing sources or instrumentation (for example a database driver's).</param>
    /// <param name="metrics">Extra meters or instrumentation.</param>
    public static WebApplicationBuilder ConfigureObservability(
        this WebApplicationBuilder builder,
        Action<TracerProviderBuilder>? tracing = null,
        Action<MeterProviderBuilder>? metrics = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var serviceName = ServiceNameForAllSignals(builder);

        builder.AddTracesAndMetrics(serviceName, tracing, metrics);
        builder.AddLogs(serviceName);
        return builder;
    }

    private static string ServiceNameForAllSignals(WebApplicationBuilder builder) =>
        builder.Configuration[ServiceNameKey] ?? builder.Environment.ApplicationName;

    private static void AddTracesAndMetrics(
        this WebApplicationBuilder builder,
        string serviceName,
        Action<TracerProviderBuilder>? tracing,
        Action<MeterProviderBuilder>? metrics)
    {
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resourceBuilder =>
            {
                resourceBuilder.AddTelemetrySdk();
                resourceBuilder.AddService(serviceName);
            })
            .WithTracing(tracerProvider =>
            {
                tracerProvider
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource(serviceName);
                tracing?.Invoke(tracerProvider);
                tracerProvider.AddOtlpExporter(exporter => exporter.UseDefaultTimeoutUnlessConfigured(builder.Configuration, "TRACES"));
            })
            .WithMetrics(meterProvider =>
            {
                meterProvider
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();
                metrics?.Invoke(meterProvider);
                meterProvider.AddOtlpExporter(exporter => exporter.UseDefaultTimeoutUnlessConfigured(builder.Configuration, "METRICS"));
            });
    }

    private static void UseDefaultTimeoutUnlessConfigured(this OtlpExporterOptions options, ConfigurationManager configuration, string signal)
    {
        if (configuration["OTEL_EXPORTER_OTLP_TIMEOUT"] is null && configuration[$"OTEL_EXPORTER_OTLP_{signal}_TIMEOUT"] is null)
        {
            options.TimeoutMilliseconds = (int)_defaultExportTimeout.TotalMilliseconds;
        }
    }

    private static void AddLogs(this WebApplicationBuilder builder, string serviceName)
    {
        builder.Logging.ClearProviders();
        builder.Host.UseSerilog((context, loggerConfiguration) =>
        {
            var configuration = context.Configuration;
            loggerConfiguration
                .MinimumLevelForEveryCategory(configuration)
                .Enrich.FromLogContext()
                .Enrich.WithClientIp()
                .Enrich.WithProcessId()
                .Enrich.WithThreadId()
                .Enrich.WithThreadName()
                .Enrich.WithSpan()
                .Enrich.WithEnvironmentName()
                .Enrich.WithProperty("Application", context.HostingEnvironment.ApplicationName)
                .WriteTo.Console(formatProvider: new CultureInfo("en-US"))
                .WriteTo.OpenTelemetry(options => BridgeConfigurationToSink(options, configuration, serviceName));
        });
    }

    private static LoggerConfiguration MinimumLevelForEveryCategory(this LoggerConfiguration loggerConfiguration, IConfiguration configuration)
    {
        var level = LogEventLevel.Information;
        if (configuration[LevelKey] is { } raw && !string.IsNullOrWhiteSpace(raw))
        {
            level = TryParseLevel(raw, out var parsed)
                ? parsed
                : throw new InvalidOperationException($"{LevelKey} is '{raw}'; use one of {LevelNames}.");
        }

        return loggerConfiguration.MinimumLevel.Is(level);
    }

    private static bool TryParseLevel(string name, out LogEventLevel level)
    {
        LogEventLevel? parsed = name.Trim().ToUpperInvariant() switch
        {
            "TRACE" or "VERBOSE" => LogEventLevel.Verbose,
            "DEBUG" => LogEventLevel.Debug,
            "INFORMATION" or "INFO" => LogEventLevel.Information,
            "WARNING" or "WARN" => LogEventLevel.Warning,
            "ERROR" => LogEventLevel.Error,
            "CRITICAL" or "FATAL" => LogEventLevel.Fatal,
            _ => null,
        };
        level = parsed.GetValueOrDefault(LogEventLevel.Information);
        return parsed is not null;
    }

    private static void BridgeConfigurationToSink(BatchedOpenTelemetrySinkOptions options, IConfiguration configuration, string serviceName)
    {
        if (configuration[EndpointKey] is { Length: > 0 } endpoint)
        {
            options.Endpoint = endpoint;
        }

        options.ResourceAttributes = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            { "service.name", serviceName },
        };
        options.HttpMessageHandler = new TimeoutHandler(PerRequestExportTimeout(configuration));
    }

    private static TimeSpan PerRequestExportTimeout(IConfiguration configuration)
    {
        var raw = configuration["OTEL_EXPORTER_OTLP_LOGS_TIMEOUT"] ?? configuration["OTEL_EXPORTER_OTLP_TIMEOUT"];
        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds) && milliseconds > 0
            ? TimeSpan.FromMilliseconds(milliseconds)
            : _defaultExportTimeout;
    }

    private sealed class TimeoutHandler(TimeSpan timeout) : DelegatingHandler(TransportWithoutTraceContext())
    {
        private static SocketsHttpHandler TransportWithoutTraceContext() => new() { ActivityHeadersPropagator = null };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout);
            return await base.SendAsync(request, deadline.Token).ConfigureAwait(false);
        }
    }
}
