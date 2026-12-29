using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class LoweringTests
{
    private const string NoWarnRoute = "NoWarn";
    private const string EditorConfigRoute = "EditorConfig";
    private const string PragmaRoute = "Pragma";
    private const string Commented = "namespace Plain.Demo.Api;\n\n// a note\npublic sealed class Clock { }\n";

    [Fact]
    public async Task UnloweredTheControlFires()
    {
        var diagnostics = await new HouseProject().Source("Clock.cs", Commented)
            .AnalyzeAsync([new CommentAnalyzer(), ControlAnalyzer.Create()], TestContext.Current.CancellationToken);

        Assert.Contains(diagnostics, diagnostic => string.Equals(diagnostic.Id, ControlAnalyzer.Id, StringComparison.Ordinal) && diagnostic.Location.IsInSource);
        Assert.Contains(diagnostics, diagnostic => string.Equals(diagnostic.Id, "BDE0001", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(NoWarnRoute)]
    [InlineData(EditorConfigRoute)]
    [InlineData(PragmaRoute)]
    public async Task NoRouteLowersAHouseDiagnosticInSource(string route)
    {
        var source = string.Equals(route, PragmaRoute, StringComparison.Ordinal) ? "#pragma warning disable BDE0001, TST0001\n" + Commented : Commented;
        var project = Lowered(new HouseProject().Source("Clock.cs", source), route, "BDE0001");

        var diagnostics = await project.AnalyzeAsync([new CommentAnalyzer(), ControlAnalyzer.Create()], TestContext.Current.CancellationToken);

        Assert.Equal(DiagnosticSeverity.Error, Found.Single(diagnostics, "BDE0001").Severity);
        Assert.DoesNotContain(diagnostics, diagnostic => string.Equals(diagnostic.Id, ControlAnalyzer.Id, StringComparison.Ordinal) && diagnostic.Location.IsInSource);
    }

    [Theory]
    [InlineData(NoWarnRoute)]
    [InlineData(EditorConfigRoute)]
    public async Task NoRouteLowersAHouseDiagnosticInConfigOrOnTheCompilation(string route)
    {
        var project = Lowered(
            new HouseProject()
                .Source("Clock.cs", "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n")
                .Reference(Fakes.MediatR)
                .AdditionalFile("/src/Plain.Demo.Api/Plain.Demo.Api.csproj", "<Project><PropertyGroup><NoWarn>CA1822</NoWarn></PropertyGroup></Project>", "MSBuild"),
            route,
            "BDE0004",
            "BDE0006");

        ImmutableArray<DiagnosticAnalyzer> analyzers = [new ConfigSuppressionAnalyzer(), new BannedConstructAnalyzer(), ControlAnalyzer.Create()];
        var diagnostics = await project.AnalyzeAsync(analyzers, TestContext.Current.CancellationToken);

        Assert.Equal(DiagnosticSeverity.Error, Found.Single(diagnostics, "BDE0004").Severity);
        Assert.Equal(DiagnosticSeverity.Error, Found.Single(diagnostics, "BDE0006").Severity);
        Assert.DoesNotContain(diagnostics, diagnostic => string.Equals(diagnostic.Id, ControlAnalyzer.Id, StringComparison.Ordinal));
    }

    private static HouseProject Lowered(HouseProject project, string route, params string[] ids)
    {
        foreach (var id in ids.Append(ControlAnalyzer.Id))
        {
            _ = route switch
            {
                NoWarnRoute => project.NoWarn(id),
                EditorConfigRoute => project.EditorConfigSeverity(id, ReportDiagnostic.Suppress),
                _ => project,
            };
        }

        return project;
    }
}
