namespace BdeDev.Build.Analyzers.Tests;

public sealed class PrereleaseDependencyTests : IDisposable
{
    private const string StableVersion = "1.0.0";
    private const string NetCord = "NetCord.Hosting.Services";

    private readonly BuildFixture _fixture = new();

    [Fact]
    public async Task TheDiscordPackagePacksAtAStableVersionOnAPrereleaseDependency()
    {
        Probe("BdeDev.Discord");

        var result = await _fixture.PackAsync("BdeDev.Discord", StableVersion, TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.True(_fixture.Packed("BdeDev.Discord", StableVersion), result.Output);
        Assert.DoesNotContain("NU5104", result.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Acme.Discord")]
    [InlineData("BdeDev.Messaging")]
    [InlineData("BdeDev.Discord.Extras")]
    public async Task APackageOfAnyOtherNameIsRefusedOnThatDependency(string name)
    {
        Probe(name);

        var result = await _fixture.PackAsync(name, StableVersion, TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.True(result.Errors("NU5104").Count == 1, result.Output);
        Assert.Contains(NetCord, result.Errors("NU5104")[0], StringComparison.Ordinal);
        Assert.False(_fixture.Packed(name, StableVersion), result.Output);
    }

    [Fact]
    public async Task TheDiscordPackageCannotSwitchTheWarningOffInItsOwnProject()
    {
        Probe("BdeDev.Discord", properties: "<NoWarn>$(NoWarn);NU5104</NoWarn>");

        var result = await _fixture.PackAsync("BdeDev.Discord", StableVersion, TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("NoWarn (NU5104)", Assert.Single(result.Errors("BDE0004")), StringComparison.Ordinal);
    }

    public void Dispose() => _fixture.Dispose();

    private void Probe(string name, string properties = "") => _fixture
        .Project(name, properties, items: BuildFixture.PinnedReference(NetCord))
        .Write($"{name}/Marker.cs", $$"""
            namespace {{name}};

            public sealed class Marker
            {
                public string? Label { get; set; }
            }

            """);
}
