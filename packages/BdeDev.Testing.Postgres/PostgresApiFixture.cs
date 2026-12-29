using Microsoft.AspNetCore.Hosting;
using Npgsql;
using Respawn;
using Respawn.Graph;
using Testcontainers.PostgreSql;

namespace BdeDev.Testing.Postgres;

/// <summary>
/// <see cref="ApiFixture{TEntryPoint}"/> that owns a PostgreSQL container for the
/// collection and points the app at it through <c>ConnectionStrings:{ConnectionStringName}</c>.
/// The app migrates on start the same way it does in Development, and it boots in
/// <see cref="InitializeAsync"/> once the container and any derived dependencies are up.
/// </summary>
public class PostgresApiFixture<TEntryPoint> : ApiFixture<TEntryPoint>
    where TEntryPoint : class
{
    private PostgreSqlContainer? _postgres;
    private Respawner? _respawner;

    /// <summary>Image for the throwaway database; pin it to what production runs.</summary>
    protected virtual string PostgresImage => "postgres:17";

    /// <summary>Name under <c>ConnectionStrings</c> the app reads its database from.</summary>
    protected virtual string ConnectionStringName => "Database";

    /// <summary>Tables a reset leaves alone; the migration history by default.</summary>
    protected virtual IReadOnlyCollection<Table> TablesToIgnore => ["VersionInfo"];

    public string ConnectionString =>
        (_postgres ?? throw new InvalidOperationException("The database container starts in InitializeAsync.")).GetConnectionString();

    public override async ValueTask InitializeAsync()
    {
        _postgres ??= new PostgreSqlBuilder(PostgresImage).Build();
        await _postgres.StartAsync();
        await StartDependenciesAsync();
        _ = Services;
    }

    /// <summary>Empties every table in <c>public</c> except <see cref="TablesToIgnore"/>.</summary>
    public async Task ResetDatabaseAsync()
    {
        _ = Services;
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        _respawner ??= await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["public"],
            TablesToIgnore = [.. TablesToIgnore],
        });
        await _respawner.ResetAsync(connection);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.ConfigureWebHost(builder);
        builder.UseSetting($"ConnectionStrings:{ConnectionStringName}", ConnectionString);
    }
}
