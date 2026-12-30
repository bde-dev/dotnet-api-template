using FluentMigrator.Runner;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace BdeDev.Data.Postgres;

/// <summary>PostgreSQL behind one EF Core context, with FluentMigrator owning the schema.</summary>
public static class DatabaseExtensions
{
    /// <summary>The command-line argument that migrates the database and exits.</summary>
    public const string MigrateAndExitArgument = "--migrate";

    /// <summary>
    /// Registers <typeparamref name="TContext"/> on Npgsql with snake_case names (its options a singleton,
    /// so a message bus can build contexts outside a request), FluentMigrator over every migration in
    /// <typeparamref name="TContext"/>'s assembly, a readiness check on the database tagged
    /// <see cref="Health.ReadyTag"/>, and Npgsql traces and metrics on the OpenTelemetry pipeline.
    /// </summary>
    /// <typeparam name="TContext">The app's EF Core context; its assembly holds the migrations.</typeparam>
    /// <param name="builder">The application builder.</param>
    /// <param name="configure">Further context options, such as interceptors, applied after the house ones.</param>
    public static WebApplicationBuilder AddDatabase<TContext>(this WebApplicationBuilder builder, Action<DbContextOptionsBuilder>? configure = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptionsWithValidateOnStart<DatabaseOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                options.ConnectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName) ?? "";
                options.MigrateOnStartup = configuration.GetValue<bool>(DatabaseOptions.MigrateOnStartupKey);
            })
            .Validate(options => !string.IsNullOrWhiteSpace(options.ConnectionString), DatabaseOptions.MissingConnectionString);

        builder.Services.AddDbContext<TContext>(
            (services, options) =>
            {
                options
                    .UseNpgsql(services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString)
                    .UseSnakeCaseNamingConvention();
                configure?.Invoke(options);
            },
            optionsLifetime: ServiceLifetime.Singleton);

        builder.Services
            .AddFluentMigratorCore()
            .ConfigureRunner(runner => runner
                .AddPostgres()
                .WithGlobalConnectionString(services => services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString)
                .ScanIn(typeof(TContext).Assembly).For.Migrations());

        builder.Services.AddHealthChecks().AddDbContextCheck<TContext>(tags: [Health.ReadyTag]);
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddNpgsql());
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddNpgsqlInstrumentation());
        return builder;
    }

    /// <summary>
    /// Runs every pending migration when <paramref name="args"/> holds <see cref="MigrateAndExitArgument"/>
    /// or <see cref="DatabaseOptions.MigrateOnStartup"/> is set.
    /// </summary>
    /// <param name="app">The built application.</param>
    /// <param name="args">The process's command-line arguments.</param>
    /// <returns><see langword="true"/> when the caller asked to migrate and exit, so the app should stop.</returns>
    public static bool MigrateDatabase(this WebApplication app, string[] args)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(args);
        var exitAfterMigrating = args.Contains(MigrateAndExitArgument, StringComparer.Ordinal);
        var options = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        if (!exitAfterMigrating && !options.MigrateOnStartup)
        {
            return false;
        }

        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
        return exitAfterMigrating;
    }
}
