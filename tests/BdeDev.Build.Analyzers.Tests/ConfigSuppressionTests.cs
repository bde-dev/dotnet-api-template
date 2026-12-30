namespace BdeDev.Build.Analyzers.Tests;

public sealed class ConfigSuppressionTests
{
    private const string MSBuild = "MSBuild";
    private const string AnalyzerConfig = "AnalyzerConfig";
    private const string ProjectFile = "/src/Plain.Demo.Api/Plain.Demo.Api.csproj";
    private const string EditorConfig = "/src/.editorconfig";
    private const string RulesTargets = "/src/packages/BdeDev.Build/buildTransitive/BdeDev.Build.targets";

    [Theory]
    [InlineData("<PropertyGroup>\n    <NoWarn>$(NoWarn);CA1822</NoWarn>\n  </PropertyGroup>", "CA1822")]
    [InlineData("<PropertyGroup>\n    <nowarn>$(NoWarn);CA1822</nowarn>\n  </PropertyGroup>", "CA1822")]
    [InlineData("<PropertyGroup>\n    <NoWarn>CS1591,CS0618</NoWarn>\n  </PropertyGroup>", "CS1591;CS0618")]
    [InlineData("<ItemGroup>\n    <PackageReference Include=\"Old\" NoWarn=\"NU1605\" />\n  </ItemGroup>", "NU1605")]
    [InlineData("<ItemGroup>\n    <PackageReference Include=\"Old\">\n<NoWarn>NU1701</NoWarn></PackageReference>\n  </ItemGroup>", "NU1701")]
    public async Task NoWarnInAProjectOrPropsFileFails(string body, string codes)
    {
        var diagnostics = await AnalyzeFile(ProjectFile, Project(body), MSBuild);

        var found = Found.Single(diagnostics, "BDE0004");
        Assert.Contains($"NoWarn ({codes})", found.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Equal(ProjectFile, found.Location.GetLineSpan().Path);
    }

    [Fact]
    public async Task NoWarnIsReportedOnItsLine()
    {
        var diagnostics = await AnalyzeFile(ProjectFile, Project("<PropertyGroup>\n    <NoWarn>$(NoWarn);CA1822</NoWarn>\n  </PropertyGroup>"), MSBuild);

        Assert.Equal(4, Found.Line(Found.Single(diagnostics, "BDE0004")));
    }

    [Theory]
    [InlineData("<PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>")]
    [InlineData("<PropertyGroup>\n    <NoWarn>$(NoWarn)</NoWarn>\n  </PropertyGroup>")]
    [InlineData("<!-- <NoWarn>CA1822</NoWarn> -->")]
    public async Task ProjectFilesWithoutAnAddedNoWarnBuild(string body) =>
        Assert.Empty(await AnalyzeFile(ProjectFile, Project(body), MSBuild));

    [Theory]
    [InlineData("NoWarn")]
    [InlineData("nowarn")]
    public async Task TheDiscordExceptionIsReadOnlyInTheRulesOwnTargets(string property)
    {
        var exception = $"<PropertyGroup>\n    <{property} Condition=\"'$(PackageId)' == 'BdeDev.Discord'\">$({property});NU5104</{property}>\n  </PropertyGroup>";

        Assert.Empty(await AnalyzeFile(RulesTargets, Project(exception), MSBuild));
        Assert.Equal(["BDE0004"], Found.Ids(await AnalyzeFile("/src/BdeDev.Discord/BdeDev.Discord.csproj", Project(exception), MSBuild)));
    }

    [Theory]
    [InlineData("<NoWarn>$(NoWarn);NU5104</NoWarn>")]
    [InlineData("<NoWarn Condition=\"'$(PackageId)' == 'Acme.Discord'\">$(NoWarn);NU5104</NoWarn>")]
    [InlineData("<nowarn Condition=\"'$(PackageId)' == 'Acme.Discord'\">$(NoWarn);NU5104</nowarn>")]
    [InlineData("<nowarn>$(NoWarn);NU5104</nowarn>")]
    [InlineData("<NoWarn Condition=\"'$(PackageId)' == 'BdeDev.Discord' or '$(AllowPrerelease)' == 'true'\">$(NoWarn);NU5104</NoWarn>")]
    [InlineData("<NoWarn Condition=\"'$(PackageId)' == 'BdeDev.Discord'\">$(NoWarn);NU5104;CA1822</NoWarn>")]
    public async Task TheDiscordExceptionCoversNoOtherPackageAndNoOtherWarning(string noWarn) =>
        Assert.Equal(["BDE0004"], Found.Ids(await AnalyzeFile(RulesTargets, Project($"<PropertyGroup>\n    {noWarn}\n  </PropertyGroup>"), MSBuild)));

    [Fact]
    public async Task AFileThatIsNotXmlIsNotAProjectFile() =>
        Assert.Empty(await AnalyzeFile("/src/notes.props", "NoWarn = CA1822", MSBuild));

    [Theory]
    [InlineData("dotnet_diagnostic.CA1822.severity = none")]
    [InlineData("dotnet_diagnostic.MA0048.severity = suggestion")]
    [InlineData("dotnet_analyzer_diagnostic.category-Style.severity = none")]
    [InlineData("dotnet_analyzer_diagnostic.severity = silent")]
    [InlineData("DOTNET_DIAGNOSTIC.BDE0001.SEVERITY = none")]
    public async Task SeverityKeysInAServiceConfigFail(string line)
    {
        var diagnostics = await AnalyzeFile(EditorConfig, $"root = true\n\n[**/Migrations/*.cs]\n{line}\n", AnalyzerConfig);

        var found = Found.Single(diagnostics, "BDE0005");
        Assert.Equal(4, Found.Line(found));
        Assert.Contains(line.Split('=')[0].Trim(), found.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlobalConfigSeverityKeysFail()
    {
        var diagnostics = await AnalyzeFile("/src/.globalconfig", "is_global = true\ndotnet_diagnostic.CA1822.severity = none\n", AnalyzerConfig);

        Assert.Equal(["BDE0005"], Found.Ids(diagnostics));
    }

    [Fact]
    public async Task FormattingKeysAndCommentedLinesBuild()
    {
        var diagnostics = await AnalyzeFile(EditorConfig, """
            root = true

            [*.cs]
            indent_size = 4
            csharp_new_line_before_open_brace = all
            # dotnet_diagnostic.CA1822.severity = none
            ; dotnet_analyzer_diagnostic.severity = none
            """, AnalyzerConfig);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task FilesTheBuildDidNotHandOverAreNotRead() =>
        Assert.Empty(await AnalyzeFile(EditorConfig, "dotnet_diagnostic.CA1822.severity = none\n", "Unrelated"));

    private static string Project(string body) => $"""
        <Project Sdk="Microsoft.NET.Sdk.Web">

          {body}

        </Project>
        """;

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> AnalyzeFile(
        string path, string text, string houseInput) =>
        new HouseProject()
            .Source("Clock.cs", "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n")
            .AdditionalFile(path, text, houseInput)
            .AnalyzeAsync(new ConfigSuppressionAnalyzer(), TestContext.Current.CancellationToken);
}
