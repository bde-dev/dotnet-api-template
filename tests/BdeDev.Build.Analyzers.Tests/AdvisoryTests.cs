using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class AdvisoryTests : IDisposable
{
    private const string AuditRule = "BDE0023";
    private const string ProjectFile = "/src/Plain.Demo.Api/Plain.Demo.Api.csproj";
    private const string Clock = "namespace Fixture.Api;\n\npublic sealed class Clock { }\n";
    private const string NewtonsoftAdvisory = "https://github.com/advisories/GHSA-5crp-9r3c-p9vr";

    private const string AuditOff = """
        <NuGetAudit>false</NuGetAudit>
        <NuGetAuditLevel>critical</NuGetAuditLevel>
        <NuGetAuditMode>direct</NuGetAuditMode>
        <EmitAssetsLogMessages>false</EmitAssetsLogMessages>
        <MSBuildWarningsAsMessages>$(MSBuildWarningsAsMessages);NU1903</MSBuildWarningsAsMessages>
        <MSBuildWarningsNotAsErrors>NU1904</MSBuildWarningsNotAsErrors>
        """;

    private const string Suppression = $"""<NuGetAuditSuppress Include="{NewtonsoftAdvisory}" />""";

    private const string NuGetOrg = "<add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" />";
    private const string Folder = "<add key=\"folder\" value=\"folder\" />";

    private static readonly string[] _turnedDown =
    [
        "NuGetAudit 'false'",
        "NuGetAuditLevel 'critical'",
        "NuGetAuditMode 'direct'",
        "EmitAssetsLogMessages 'false'",
        "MSBuildWarningsAsMessages '",
        "MSBuildWarningsNotAsErrors '",
        $"NuGetAuditSuppress '{NewtonsoftAdvisory}'",
    ];

    private readonly BuildFixture _fixture = new();

    [Theory]
    [InlineData("Newtonsoft.Json", "12.0.1", "NU1903", "'Newtonsoft.Json' 12.0.1", NewtonsoftAdvisory)]
    [InlineData("Microsoft.AspNet.WebApi.Client", "5.2.7", "NU1903", "'Newtonsoft.Json' 10.0.1", NewtonsoftAdvisory)]
    [InlineData("log4net", "2.0.8", "NU1904", "'log4net' 2.0.8", "https://github.com/advisories/GHSA-2cwj-8chv-9pp9")]
    public async Task AHighAdvisoryOrACriticalOneFailsTheFirstBuildAndTheNext(string package, string version, string code, string named, string advisory)
    {
        _fixture.Project("Fixture.Api", items: Reference(package, version)).Write("Fixture.Api/Clock.cs", Clock);

        var first = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);
        var second = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.All([first, second], result =>
        {
            AssertAdvisoriesWereRead(result);
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains(result.Errors(code), line => line.Contains(named, StringComparison.Ordinal) && line.Contains(advisory, StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("NoWarn=\"NU1903\"", "")]
    [InlineData("nowarn=\"NU1903\"", "")]
    [InlineData("", "<nowarn>NU1903</nowarn>")]
    public async Task AHighAdvisoryHiddenOnItsReferenceFailsTheStepsAStampsCiRuns(string attribute, string child)
    {
        _fixture.Project("Fixture.Api", items: Reference("Newtonsoft.Json", "12.0.1", attribute, child)).Write("Fixture.Api/Clock.cs", Clock);

        var restore = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj");
        var build = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "build", "Fixture.Api/Fixture.Api.csproj", "--no-restore", "-warnaserror");

        AssertAdvisoriesWereRead(restore);
        Assert.True(restore.ExitCode == 0, restore.Output);
        Assert.NotEqual(0, build.ExitCode);
        Assert.Contains("NoWarn (NU1903)", Assert.Single(build.Errors("BDE0004")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NuGetAudit=false", "NuGetAudit 'false'")]
    [InlineData("NuGetAuditLevel=critical", "NuGetAuditLevel 'critical'")]
    [InlineData("NuGetAuditMode=direct", "NuGetAuditMode 'direct'")]
    [InlineData("NoWarn=NU1903", "NU1903")]
    public async Task AuditTurnedDownByASwitchTheRestoreAloneWasGivenFailsTheBuild(string property, string named)
    {
        _fixture.Project("Fixture.Api").Write("Fixture.Api/Clock.cs", Clock);

        var quiet = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj", "-p:" + property);
        var refused = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "build", "Fixture.Api/Fixture.Api.csproj", "--no-restore", "-warnaserror");
        var restored = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.True(quiet.ExitCode == 0, quiet.Output);
        AssertTheRestoreIsRefused(refused, named);
        Assert.True(restored.ExitCode == 0, restored.Output);
    }

    [Theory]
    [InlineData("<PropertyGroup Condition=\"'$(MSBuildIsRestoring)' == 'true'\"><NuGetAudit>false</NuGetAudit></PropertyGroup>", "NuGetAudit 'false'")]
    [InlineData("<ItemGroup Condition=\"'$(MSBuildIsRestoring)' == 'true'\"><NuGetAuditSuppress Include=\"https://github.com/advisories/GHSA-5crp-9r3c-p9vr\" /></ItemGroup>", "https://github.com/advisories/GHSA-5crp-9r3c-p9vr")]
    [InlineData("<ItemDefinitionGroup Condition=\"'$(MSBuildIsRestoring)' == 'true'\"><PackageReference><NoWarn>NU1903</NoWarn></PackageReference></ItemDefinitionGroup>", "NU1903")]
    public async Task AuditTurnedDownOnlyWhileRestoringByAFileNoRuleReadsHidesNoHighAdvisory(string quietly, string named)
    {
        using var elsewhere = new BuildFixture();
        elsewhere.Write("outside.props", $"<Project>{quietly}</Project>");
        _fixture.Write("audit.xml", $"<Project>{quietly}</Project>");
        foreach (var imported in new[] { "audit.xml", Path.Combine(elsewhere.Root, "outside.props") })
        {
            _fixture
                .Write("Directory.Build.props", $"""<Project><Import Project="{imported}" /></Project>""")
                .Project("Fixture.Api", items: Reference("Newtonsoft.Json", "12.0.1"))
                .Write("Fixture.Api/Clock.cs", Clock);

            var restore = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj");
            var build = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "build", "Fixture.Api/Fixture.Api.csproj", "--no-restore", "-warnaserror");

            AssertAdvisoriesWereRead(restore);
            Assert.True(restore.ExitCode == 0, restore.Output);
            AssertTheRestoreIsRefused(build, named);
        }
    }

    [Fact]
    public async Task ARestoreWhoseRecordNamesNoAuditFailsTheBuild()
    {
        _fixture.Project("Fixture.Api").Write("Fixture.Api/Clock.cs", Clock);
        var restore = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj");
        var record = Path.Combine(_fixture.Root, "Fixture.Api", "obj", "project.assets.json");
        await File.WriteAllTextAsync(
            record,
            (await File.ReadAllTextAsync(record, TestContext.Current.CancellationToken)).Replace("restoreAuditProperties", "renamed", StringComparison.Ordinal),
            TestContext.Current.CancellationToken);

        var build = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "build", "Fixture.Api/Fixture.Api.csproj", "--no-restore");

        Assert.True(restore.ExitCode == 0, restore.Output);
        AssertTheRestoreIsRefused(build, "NuGetAudit ''");
    }

    [Fact]
    public async Task AHighAdvisoryFailsAServiceWhosePackageSourcesCarryNoAdvisoryData()
    {
        _fixture.Project("Fixture.Api", items: Reference("Newtonsoft.Json", "12.0.1")).Write("Fixture.Api/Clock.cs", Clock);
        var filled = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj");
        var mirror = Directory.CreateDirectory(Path.Combine(_fixture.Root, "mirror")).FullName;
        _fixture.Write("nuget.config", BuildFixture.StampedNuGetConfigOn(mirror));

        var restore = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj", "--force");
        var build = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "build", "Fixture.Api/Fixture.Api.csproj", "--no-restore", "-warnaserror");

        AssertAdvisoriesWereRead(filled);
        AssertAdvisoriesWereRead(restore);
        Assert.NotEqual(0, build.ExitCode);
        Assert.Contains(build.Errors("NU1903"), line => line.Contains("'Newtonsoft.Json' 12.0.1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnOlderFrameworkIsToldToSetTheAuditModeItsSdkLeavesAtDirect()
    {
        const string olderFramework = "<TargetFramework>netstandard2.0</TargetFramework><LangVersion>latest</LangVersion>";
        _fixture.Project("Fixture.Api", properties: olderFramework).Write("Fixture.Api/Clock.cs", Clock);
        var refused = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);
        _fixture.Project("Fixture.Api", properties: olderFramework + "<NuGetAuditMode>all</NuGetAuditMode>");
        var built = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.True(refused.Errors(AuditRule).Count == 1, refused.Output);
        var refusal = refused.Errors(AuditRule)[0];
        Assert.Contains("NuGetAuditMode 'direct' turns the package advisory audit down: add <NuGetAuditMode>all</NuGetAuditMode>", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("remove it", refusal, StringComparison.Ordinal);
        Assert.True(built.ExitCode == 0, built.Output);
        Assert.Equal(0, built.Warnings);
    }

    [Fact]
    public async Task ARestoreOfDirectPackagesOnlyIsToldToSetTheAuditMode()
    {
        _fixture.Project("Fixture.Api").Write("Fixture.Api/Clock.cs", Clock);

        await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj", "-p:NuGetAuditMode=direct");
        var build = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "build", "Fixture.Api/Fixture.Api.csproj", "--no-restore");

        AssertTheRestoreIsRefused(build, "Add <NuGetAuditMode>all</NuGetAuditMode>");
    }

    [Fact]
    public async Task AnAuditSourceWithNoAdvisoryDataFailsTheBuild()
    {
        WithSources(NuGetOrg, $"<auditSources><clear />{Folder}</auditSources>").Project("Fixture.Api", items: Reference("Newtonsoft.Json", "12.0.1")).Write("Fixture.Api/Clock.cs", Clock);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(result.Errors("NU1905"), line => line.Contains("'folder'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(NuGetOrg, "")]
    [InlineData(NuGetOrg + Folder, "")]
    [InlineData(NuGetOrg + Folder, "<auditSources><clear /></auditSources>")]
    [InlineData(NuGetOrg + Folder, "<auditSources><clear />" + NuGetOrg + "</auditSources>")]
    [InlineData(Folder, "<auditSources><clear /><!-- the mirror has none -->" + NuGetOrg + "</auditSources>")]
    public async Task ACleanServiceWithAnAdvisorySourceBuildsWhateverItsOtherFeedsCarry(string packageSources, string auditSources)
    {
        WithSources(packageSources, auditSources).Project("Fixture.Api").Write("Fixture.Api/Clock.cs", Clock);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(0, result.Warnings);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("<auditSources><clear /></auditSources>", "<configuration><auditSources><clear />" + NuGetOrg + "</auditSources></configuration>")]
    [InlineData("<!-- <auditSources>" + NuGetOrg + "</auditSources> -->", "")]
    public async Task AuditTurnedDownByHavingNoAdvisorySourceAtAllFailsTheBuild(string auditSources, string furtherConfig)
    {
        WithSources(Folder, auditSources).Project("Fixture.Api").Write("Fixture.Api/Clock.cs", Clock);
        if (furtherConfig.Length > 0)
        {
            _fixture.Write("Fixture.Api/nuget.config", BuildFixture.NuGetConfig(Folder, auditSources)).Write("nuget.config", furtherConfig);
        }

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        AssertTheRestoreIsRefused(result, "neither nuget.org nor an audit source");
    }

    [Fact]
    public async Task ALowerAdvisoryIsAWarningAndTheBuildPassesWithWarningsAsErrorsToo()
    {
        _fixture.Project("Fixture.Api", items: Reference("Azure.Identity", "1.11.0")).Write("Fixture.Api/Clock.cs", Clock);

        var plain = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);
        var restore = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "restore", "Fixture.Api/Fixture.Api.csproj");
        var strict = await _fixture.DotNetAsync(TestContext.Current.CancellationToken, "build", "Fixture.Api/Fixture.Api.csproj", "--no-restore", "--no-incremental", "-warnaserror");

        AssertAdvisoriesWereRead(plain);
        AssertAdvisoriesWereRead(restore);
        Assert.True(restore.ExitCode == 0, restore.Output);
        Assert.All([plain, strict], result =>
        {
            Assert.True(result.ExitCode == 0, result.Output);
            Assert.Contains(result.WarningLines("NU1901"), line => line.Contains("'Microsoft.Identity.Client' 4.60.1", StringComparison.Ordinal) && line.Contains("GHSA-x674-v45j-fwxw", StringComparison.Ordinal));
            Assert.Contains(result.WarningLines("NU1902"), line => line.Contains("'Azure.Identity' 1.11.0", StringComparison.Ordinal) && line.Contains("GHSA-m5vv-6r4h-3vj9", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task AuditTurnedDownInTheProjectFileFailsACleanGraph()
    {
        _fixture.Project("Fixture.Api", properties: AuditOff, items: Suppression).Write("Fixture.Api/Clock.cs", Clock);

        await AssertEverySettingIsRefusedAsync("Fixture.Api.csproj(");
    }

    [Fact]
    public async Task AuditTurnedDownInAPropsFileFailsACleanGraph()
    {
        _fixture
            .Write("Directory.Build.props", Settings())
            .Project("Fixture.Api")
            .Write("Fixture.Api/Clock.cs", Clock);

        await AssertEverySettingIsRefusedAsync("Directory.Build.props(");
    }

    [Fact]
    public async Task AuditTurnedDownFromOutsideTheServiceFilesFailsOnTheEvaluatedValues()
    {
        _fixture
            .Write("Outside.targets", Settings())
            .Project("Fixture.Api")
            .Write("Fixture.Api/Clock.cs", Clock);

        await AssertEverySettingIsRefusedAsync("CSC : ", "CustomBeforeMicrosoftCommonTargets=" + Path.Combine(_fixture.Root, "Outside.targets"));
    }

    [Theory]
    [InlineData("<NoWarn>$(NoWarn);NU1903</NoWarn>", "BDE0004")]
    [InlineData("<WarningsNotAsErrors>NU1903</WarningsNotAsErrors>", "NU1903")]
    [InlineData("<MSBuildWarningsAsMessages>NU1903</MSBuildWarningsAsMessages>", AuditRule)]
    [InlineData("<MSBuildWarningsNotAsErrors>NU1903</MSBuildWarningsNotAsErrors>", "NU1903")]
    [InlineData("<NuGetAudit>false</NuGetAudit>", AuditRule)]
    public async Task AuditTurnedDownOverAHighAdvisoryStillFails(string property, string id)
    {
        _fixture.Project("Fixture.Api", properties: property, items: Reference("Newtonsoft.Json", "12.0.1")).Write("Fixture.Api/Clock.cs", Clock);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        AssertAdvisoriesWereRead(result);
        Assert.NotEqual(0, result.ExitCode);
        Assert.NotEmpty(result.Errors(id));
    }

    [Theory]
    [InlineData("NuGetAudit", "NuGetAudit", "false")]
    [InlineData("NuGetAudit", "NuGetAudit", "")]
    [InlineData("NuGetAuditLevel", "NuGetAuditLevel", "moderate")]
    [InlineData("NuGetAuditLevel", "NuGetAuditLevel", "high")]
    [InlineData("NuGetAuditMode", "NuGetAuditMode", "direct")]
    [InlineData("EmitAssetsLogMessages", "EmitAssetsLogMessages", "false")]
    [InlineData("BdeDevNuGetAuditSuppress", "NuGetAuditSuppress", NewtonsoftAdvisory)]
    [InlineData("BdeDevMSBuildWarningsAsErrors", "MSBuildWarningsAsErrors", "")]
    [InlineData("BdeDevMSBuildWarningsAsErrors", "MSBuildWarningsAsErrors", ",NU1605,NU1903")]
    [InlineData("BdeDevMSBuildWarningsNotAsErrors", "MSBuildWarningsNotAsErrors", ",nu1903,NU1901,NU1902")]
    [InlineData("BdeDevMSBuildWarningsAsMessages", "MSBuildWarningsAsMessages", ",1701,NU1904")]
    [InlineData("BdeDevMSBuildWarningsAsMessages", "MSBuildWarningsAsMessages", ",1701,NU1901")]
    public async Task AuditTurnedDownInAnEvaluatedSettingFails(string key, string setting, string value)
    {
        var found = Found.Single(await Analyze(new HouseProject().Setting(key, value)), AuditRule);

        Assert.Contains($"{setting} '{value}'", found.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<NuGetAudit>true</NuGetAudit>")]
    [InlineData("<NuGetAuditLevel>low</NuGetAuditLevel>")]
    [InlineData("<NuGetAuditMode>all</NuGetAuditMode>")]
    [InlineData("<NuGetAuditSuppress Remove=\"@(NuGetAuditSuppress)\" />")]
    [InlineData("<MSBuildWarningsNotAsErrors>NU1901</MSBuildWarningsNotAsErrors>")]
    public async Task AnAuditSettingAtTheFloorInAServiceFileBuilds(string element) =>
        Assert.Empty(await Analyze(new HouseProject().AdditionalFile(ProjectFile, $"<Project>{element}</Project>", "MSBuild")));

    [Fact]
    public async Task AuditTurnedDownSaysToBumpOrPin()
    {
        var found = Found.Single(await Analyze(new HouseProject().Setting("NuGetAudit", "false")), AuditRule);

        Assert.EndsWith("bump the package an advisory names, or pin the patched version of a transitive one", found.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    public void Dispose() => _fixture.Dispose();

    private static string Settings() => $"""
        <Project>
          <PropertyGroup>
            {AuditOff}
          </PropertyGroup>
          <ItemGroup>
            {Suppression}
          </ItemGroup>
        </Project>
        """;

    private static string Reference(string package, string version, string attribute = "", string child = "") =>
        $"""<PackageReference Include="{package}" Version="{version}" {attribute}>{child}</PackageReference>""";

    private BuildFixture WithSources(string packageSources, string auditSources)
    {
        foreach (var folder in new[] { "folder", "Fixture.Api/folder" })
        {
            Directory.CreateDirectory(Path.Combine(_fixture.Root, folder));
        }

        return _fixture.Write("nuget.config", BuildFixture.NuGetConfig(packageSources, auditSources));
    }

    private static void AssertTheRestoreIsRefused(BuildFixture.BuildResult build, string named)
    {
        Assert.NotEqual(0, build.ExitCode);
        var refusal = Assert.Single(build.Errors(AuditRule), line => line.Contains("The restore of Fixture.Api", StringComparison.Ordinal));
        Assert.Contains(named, refusal, StringComparison.Ordinal);
    }

    private static void AssertAdvisoriesWereRead(BuildFixture.BuildResult result)
    {
        string[] unread = ["NU1900", "NU1301", "NU1905"];
        Assert.False(
            unread.Any(code => result.Output.Contains(code, StringComparison.Ordinal)),
            $"nuget.org's packages or advisory data could not be read, so this proves nothing about advisories:\n{result.Output}");
    }

    private static Task<ImmutableArray<Diagnostic>> Analyze(HouseProject project) =>
        project.Source("Clock.cs", "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n").AnalyzeAsync(new RuleSetSettingsAnalyzer(), TestContext.Current.CancellationToken);

    private async Task AssertEverySettingIsRefusedAsync(string reportedAt, params string[] globalProperties)
    {
        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken, globalProperties);

        Assert.NotEqual(0, result.ExitCode);
        Assert.All(_turnedDown, setting => Assert.Contains(
            result.Errors(AuditRule),
            line => line.Contains(reportedAt, StringComparison.Ordinal) && line.Contains($": {setting}", StringComparison.Ordinal)));
    }
}
