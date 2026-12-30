using JasperFx;
using JasperFx.Resources;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;

namespace BdeDev.Messaging;

/// <summary>Wolverine as a durable outbox and inbox in the app's own PostgreSQL database.</summary>
public static class MessagingExtensions
{
    /// <summary>The schema that holds the outbox, the inbox and the dead letters.</summary>
    public const string StorageSchema = "wolverine";

    /// <summary>The schema that holds the Postgres-backed queues.</summary>
    public const string QueueSchema = "wolverine_queues";

    /// <summary>
    /// Registers Wolverine with durable storage and queues in the database at
    /// <c>ConnectionStrings:Database</c>, EF Core transactions, solo durability in Development,
    /// conventional handler discovery off (so only the handlers <paramref name="routes"/> declares run),
    /// three cooling retries before the error queue, and Wolverine traces and metrics on the
    /// OpenTelemetry pipeline. Message storage is built on start when <c>Database:MigrateOnStartup</c> is set.
    /// Call after <c>AddDatabase</c>.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="routes">Declares the app's handlers and the queues it publishes to and listens on.</param>
    public static WebApplicationBuilder AddMessaging(this WebApplicationBuilder builder, Action<MessagingRoutes> routes)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(routes);
        var declared = new MessagingRoutes();
        routes(declared);

        builder.UseWolverine(options =>
        {
            var database = builder.Configuration.GetConnectionString(DatabaseOptions.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(database))
            {
                throw new InvalidOperationException(DatabaseOptions.MissingConnectionString);
            }

            var buildOnStart = builder.Configuration.GetValue<bool>(DatabaseOptions.MigrateOnStartupKey);

            options.UsePostgresqlPersistenceAndTransport(database, StorageSchema, transportSchema: QueueSchema)
                .AutoProvision();
            options.UseEntityFrameworkCoreTransactions();
            options.AutoBuildMessageStorageOnStartup = buildOnStart ? AutoCreate.CreateOrUpdate : AutoCreate.None;
            if (builder.Environment.IsDevelopment())
            {
                options.Durability.Mode = DurabilityMode.Solo;
            }

            options.Discovery.DisableConventionalDiscovery();
            declared.ApplyTo(options);

            options.Policies.OnAnyException()
                .RetryWithCooldown(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2))
                .Then.MoveToErrorQueue();
        });

        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource("Wolverine"));
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddMeter("Wolverine*"));
        return builder;
    }

    /// <summary>Creates or updates Wolverine's message storage and queues; the migrate-and-exit path calls it.</summary>
    /// <param name="app">The built application.</param>
    public static Task BuildMessageStorageAsync(this WebApplication app) => app.SetupResources();
}
