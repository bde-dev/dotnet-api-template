namespace BdeDev.Ownership.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class Database : ICollectionFixture<PostgresDatabase>
{
    public const string Name = "Database";
}
