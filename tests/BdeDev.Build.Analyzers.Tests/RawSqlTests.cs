using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class RawSqlTests
{
    [Theory]
    [InlineData("db.ExecuteSqlRaw(built)", "ExecuteSqlRaw", "ExecuteSql")]
    [InlineData("db.ExecuteSqlRawAsync(sqlFromCaller)", "ExecuteSqlRawAsync", "ExecuteSqlAsync")]
    [InlineData("rows.FromSqlRaw(string.Concat(\"SELECT * FROM rows WHERE id = \", id))", "FromSqlRaw", "FromSql")]
    [InlineData("db.SqlQueryRaw<int>(string.Format(CultureInfo.InvariantCulture, \"SELECT {0}\", id))", "SqlQueryRaw", "SqlQuery")]
    [InlineData("db.ExecuteSqlRaw(flag ? \"DELETE FROM rows WHERE id = \" + id : \"SELECT 1\")", "ExecuteSqlRaw", "ExecuteSql")]
    public async Task RawSqlBuiltOutsideTheCallFails(string call, string method, string parameterised)
    {
        var diagnostics = await Analyze(new HouseProject(), call);

        var message = Found.Single(diagnostics, "BDE0021").GetMessage(CultureInfo.InvariantCulture);
        Assert.StartsWith($"Pass constant SQL text to {method}: write the query with {parameterised}", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("db.ExecuteSqlRaw(\"DELETE FROM rows WHERE id = {0}\", id)")]
    [InlineData("db.ExecuteSqlRaw(\"SELECT 1 FROM \" + Table)")]
    [InlineData("db.ExecuteSqlRaw($\"SELECT 1 FROM {Table}\")")]
    [InlineData("db.ExecuteSqlRaw(Constant)")]
    [InlineData("db.ExecuteSql($\"DELETE FROM rows WHERE id = {id}\")")]
    public async Task ConstantTextAndTheParameterisedFormsBuild(string call) => Assert.Empty(await Analyze(new HouseProject(), call));

    [Theory]
    [InlineData("db.ExecuteSqlRaw($\"DELETE FROM rows WHERE id = {id}\")")]
    [InlineData("db.ExecuteSqlRaw(\"DELETE FROM rows WHERE id = \" + id)")]
    [InlineData("db.ExecuteSqlRaw((\"DELETE FROM rows WHERE id = \" + id))")]
    public async Task TheFormsEntityFrameworkCatchesAreLeftToIt(string call) => Assert.Empty(await Analyze(new HouseProject(), call));

    [Fact]
    public async Task TestProjectsAreInsideTheRule()
    {
        var diagnostics = await Analyze(new HouseProject("Plain.Demo.Api.Tests").Reference(Fakes.Xunit), "db.ExecuteSqlRaw(built)");

        Assert.Equal(["BDE0021"], Found.Ids(diagnostics));
    }

    private static Task<ImmutableArray<Diagnostic>> Analyze(HouseProject project, string call) =>
        project
            .Reference(Fakes.EntityFramework)
            .Source("Features/Todos/Purge.cs", $$"""
                using System.Globalization;
                using System.Linq;
                using Microsoft.EntityFrameworkCore;

                namespace Plain.Demo.Api.Features.Todos;

                public static class Purge
                {
                    private const string Table = "rows";
                    private const string Constant = "DELETE FROM rows";

                    public static object Run(DatabaseFacade db, IQueryable<int> rows, string id, bool flag, string sqlFromCaller)
                    {
                        var built = "DELETE FROM rows WHERE id = " + id;
                        _ = built + sqlFromCaller + flag + rows + Table + Constant;
                        return {{call}};
                    }
                }
                """)
            .AnalyzeAsync(new RawSqlAnalyzer(), TestContext.Current.CancellationToken);
}
