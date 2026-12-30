namespace BdeDev.Data.Postgres;

/// <summary>Where the database is and whether the app migrates it on start, validated at start.</summary>
public sealed class DatabaseOptions
{
    /// <summary>The name under <c>ConnectionStrings</c> that holds the database.</summary>
    public const string ConnectionStringName = "Database";

    /// <summary>What an app is told when it starts without the connection string.</summary>
    public const string MissingConnectionString = $"ConnectionStrings:{ConnectionStringName} is required: the PostgreSQL database the app keeps its data in.";

    /// <summary>The configuration key that turns on migrating at start.</summary>
    public const string MigrateOnStartupKey = "Database:MigrateOnStartup";

    /// <summary>The Npgsql connection string; the app refuses to start without one.</summary>
    public string ConnectionString { get; set; } = "";

    /// <summary>Whether the app runs every pending migration before it serves.</summary>
    public bool MigrateOnStartup { get; set; }
}
