using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BdeDev.Build.Analyzers.Tests.Infrastructure;

internal sealed partial class BuildFixture : IDisposable
{
    private static readonly TimeSpan _buildTimeout = TimeSpan.FromMinutes(4);
    private static readonly string _buildFiles = Path.Combine(RepositoryRoot(), "packages", "BdeDev.Build", "buildTransitive");

    public BuildFixture()
    {
        Directory.CreateDirectory(Root);
        Write(".editorconfig", """
            root = true

            [*]
            indent_style = space
            indent_size = 4
            insert_final_newline = true
            """);
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "bdedev-house-" + Guid.NewGuid().ToString("N"));

    private string Packages => Path.Combine(Root, "packed");

    public BuildFixture Write(string relativePath, string content)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Root);
        File.WriteAllText(path, content);
        return this;
    }

    public BuildFixture Project(string name, string properties = "", string items = "")
    {
        var analyzer = typeof(CommentAnalyzer).Assembly.Location;
        return Write($"{name}/{name}.csproj", $"""
            <Project>
              <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
              <Import Project="{_buildFiles}/BdeDev.Build.props" Condition="'$(ExcludeRestorePackageImports)' != 'true'" />
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                {properties}
              </PropertyGroup>
              <ItemGroup>
                <Analyzer Include="{analyzer}" />
                {items}
              </ItemGroup>
              <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
              <Import Project="{_buildFiles}/BdeDev.Build.targets" Condition="'$(ExcludeRestorePackageImports)' != 'true'" />
            </Project>
            """);
    }

    public Task<BuildResult> BuildAsync(string project, CancellationToken cancellationToken, params string[] globalProperties) =>
        DotNetAsync(cancellationToken, ["build", $"{project}/{project}.csproj", .. globalProperties.Select(property => "-p:" + property)]);

    public Task<BuildResult> PackAsync(string project, string version, CancellationToken cancellationToken) =>
        DotNetAsync(cancellationToken, "pack", $"{project}/{project}.csproj", $"-p:PackageVersion={version}", $"-p:PackageOutputPath={Packages}");

    public bool Packed(string project, string version) => File.Exists(Path.Combine(Packages, $"{project}.{version}.nupkg"));

    public async Task<BuildResult> DotNetAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Root,
        };
        foreach (var argument in arguments.Concat(["-nologo", "-nodeReuse:false", "-p:UseSharedCompilation=false"]))
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(key);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_buildTimeout);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"dotnet {string.Join(' ', arguments)} did not start.");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return new BuildResult(process.ExitCode, await output + await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    public static string StampedNuGetConfigOn(string packageSource)
    {
        var config = XDocument.Load(Path.Combine(RepositoryRoot(), "templates", "WebApi", "nuget.stamp.config"));
        config.Descendants("packageSourceMapping").Remove();
        config.Descendants("packageSourceCredentials").Remove();
        config.Descendants("packageSources").Single().ReplaceNodes(
            new XElement("clear"),
            new XElement("add", new XAttribute("key", "mirror"), new XAttribute("value", packageSource)));
        return config.ToString();
    }

    public static string NuGetConfig(string packageSources, string auditSources = "") =>
        $"<configuration><packageSources><clear />{packageSources}</packageSources>{auditSources}</configuration>";

    public static string PinnedReference(string packageId)
    {
        var pins = XDocument.Load(Path.Combine(RepositoryRoot(), "Directory.Packages.props"));
        var version = pins.Descendants("PackageVersion")
            .Where(pin => string.Equals((string?)pin.Attribute("Include"), packageId, StringComparison.Ordinal))
            .Select(pin => (string?)pin.Attribute("Version"))
            .SingleOrDefault()
            ?? throw new InvalidOperationException($"Directory.Packages.props pins no {packageId}.");
        return $"""<PackageReference Include="{packageId}" Version="{version}" />""";
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "dotnet-templates.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"No dotnet-templates.slnx above {AppContext.BaseDirectory}.");
    }

    internal sealed partial record BuildResult(int ExitCode, string Output)
    {
        public IReadOnlyList<string> Errors(string id) =>
            [.. Output.Split('\n').Where(line => line.Contains($"error {id}:", StringComparison.Ordinal)).Select(line => line.Trim()).Distinct(StringComparer.Ordinal)];

        public IReadOnlyList<string> WarningLines(string id) =>
            [.. Output.Split('\n').Where(line => line.Contains($"warning {id}:", StringComparison.Ordinal))];

        public int Warnings => int.Parse(WarningCount().Match(Output).Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture);

        [GeneratedRegex(@"(?<count>\d+) Warning\(s\)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
        private static partial Regex WarningCount();
    }
}
