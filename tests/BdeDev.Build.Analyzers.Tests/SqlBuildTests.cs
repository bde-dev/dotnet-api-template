using System.Globalization;
using System.Text;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class SqlBuildTests : IDisposable
{
    private static readonly string _packages = BuildFixture.PinnedReference("Npgsql.EntityFrameworkCore.PostgreSQL");
    private static readonly string _testPackages = BuildFixture.PinnedReference("xunit.v3");

    private static readonly (string Statement, string? Rule)[] _cases =
    [
        ("db.Database.ExecuteSqlRaw($\"DELETE FROM rows WHERE id = {id}\");", "EF1002"),
        ("db.Database.ExecuteSqlRaw(\"DELETE FROM rows WHERE id = \" + id);", "EF1003"),
        ("db.Database.ExecuteSqlRaw(built);", "BDE0021"),
        ("await db.Database.ExecuteSqlRawAsync($\"DELETE FROM rows WHERE id = {id}\", cancellationToken);", "EF1002"),
        ("await db.Database.ExecuteSqlRawAsync(\"DELETE FROM rows WHERE id = \" + id, cancellationToken);", "EF1003"),
        ("await db.Database.ExecuteSqlRawAsync(built, cancellationToken);", "BDE0021"),
        ("_ = db.Rows.FromSqlRaw($\"SELECT * FROM rows WHERE id = {id}\").Count();", "EF1002"),
        ("_ = db.Rows.FromSqlRaw(\"SELECT * FROM rows WHERE id = \" + id).Count();", "EF1003"),
        ("_ = db.Rows.FromSqlRaw(built).Count();", "BDE0021"),
        ("_ = db.Database.SqlQueryRaw<int>($\"SELECT id FROM rows WHERE id = {id}\").Count();", "EF1002"),
        ("_ = db.Database.SqlQueryRaw<int>(\"SELECT id FROM rows WHERE id = \" + id).Count();", "EF1003"),
        ("_ = db.Database.SqlQueryRaw<int>(built).Count();", "BDE0021"),
        ("db.Database.ExecuteSql($\"DELETE FROM rows WHERE id = {id}\");", null),
        ("_ = db.Rows.FromSql($\"SELECT * FROM rows WHERE id = {id}\").Count();", null),
        ("_ = db.Database.SqlQuery<int>($\"SELECT id FROM rows WHERE id = {id}\").Count();", null),
        ("db.Database.ExecuteSqlRaw($\"DELETE FROM {Schema}.rows\");", null),
        ("using var byConstructor = new NpgsqlCommand(\"SELECT * FROM rows WHERE id = \" + id);", "CA2100"),
        ("using var byInterpolation = new NpgsqlCommand($\"SELECT * FROM rows WHERE id = {id}\");", "CA2100"),
        ("using var byVariable = new NpgsqlCommand(built);", "CA2100"),
        ("using var byText = new NpgsqlCommand { CommandText = \"SELECT * FROM rows WHERE id = \" + id };", "CA2100"),
        ("byText.CommandText = built;", "CA2100"),
        ("using var parameterised = new NpgsqlCommand(\"SELECT * FROM rows WHERE id = @id\");", null),
        ("parameterised.Parameters.AddWithValue(\"id\", id);", null),
        ("using var constants = new NpgsqlCommand($\"SELECT * FROM {Schema}.rows WHERE id = @id\");", null),
        ("constants.CommandText = $\"SELECT 1 FROM {Schema}.rows\";", null),
    ];

    private readonly BuildFixture _fixture = new();

    [Theory]
    [InlineData("Fixture.Api", false)]
    [InlineData("Fixture.Api.Tests", true)]
    public async Task EachRawPathIsCaughtByItsRuleAndEachParameterisedFormBuilds(string project, bool isTestProject)
    {
        var (source, firstLine) = Source(project);
        var items = isTestProject ? _packages + _testPackages : _packages;
        var properties = isTestProject ? "<OutputType>Exe</OutputType>" : "";
        _fixture.Project(project, properties, items).Write($"{project}/Raw.cs", source);

        var result = await _fixture.BuildAsync(project, TestContext.Current.CancellationToken);

        var errors = result.Output.Split('\n').Where(line => line.Contains("Raw.cs(", StringComparison.Ordinal) && line.Contains(": error ", StringComparison.Ordinal)).ToList();
        for (var index = 0; index < _cases.Length; index++)
        {
            var marker = $"Raw.cs({(firstLine + index).ToString(CultureInfo.InvariantCulture)},";
            var onLine = errors.Where(line => line.Contains(marker, StringComparison.Ordinal)).Select(Rule).Distinct(StringComparer.Ordinal).ToList();
            var expected = _cases[index].Rule is { } rule ? new[] { rule } : [];
            Assert.True(expected.SequenceEqual(onLine, StringComparer.Ordinal), $"{_cases[index].Statement} -> [{string.Join(", ", onLine)}]");
        }
    }

    public void Dispose() => _fixture.Dispose();

    private static string Rule(string line)
    {
        var start = line.IndexOf(": error ", StringComparison.Ordinal) + ": error ".Length;
        return line[start..line.IndexOf(':', start)];
    }

    private static (string Source, int FirstLine) Source(string rootNamespace)
    {
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $$"""
            using Microsoft.EntityFrameworkCore;
            using Npgsql;

            namespace {{rootNamespace}};

            public sealed class Store(DbContextOptions<Store> options) : DbContext(options)
            {
                public DbSet<Row> Rows => Set<Row>();
            }

            public sealed class Row
            {
                public int Id { get; set; }
            }

            public static class Raw
            {
                private const string Schema = "app";

                public static async Task RunAsync(Store db, string id, CancellationToken cancellationToken)
                {
                    var built = "DELETE FROM rows WHERE id = " + id;

            """);
        var firstLine = builder.ToString().Count(character => character == '\n') + 1;
        foreach (var (statement, _) in _cases)
        {
            builder.Append("        ").Append(statement).Append('\n');
        }

        builder.Append("    }\n}\n");
        return (builder.ToString(), firstLine);
    }
}
