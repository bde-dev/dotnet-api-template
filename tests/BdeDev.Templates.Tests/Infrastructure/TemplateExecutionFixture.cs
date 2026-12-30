using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using Xunit.Sdk;

namespace BdeDev.Templates.Tests.Infrastructure;

public abstract class TemplateExecutionFixture : IAsyncLifetime
{
    private static readonly TimeSpan _restoreTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _buildTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _checkTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _stampedCiTimeout = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan _seededBreaksTimeout = TimeSpan.FromMinutes(40);
    private static readonly TimeSpan _startTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan _livenessPollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly Uri _livenessPath = new("/health/live", UriKind.Relative);
    private static readonly string[] _msBuildExtensions = [".props", ".targets", ".csproj"];
    private static readonly string[] _failedBenchmarkMarks = ["Benchmarks with issues", "// ERROR"];
    private static readonly string[] _packageItems = ["PackageVersion", "PackageReference", "GlobalPackageReference", "PackageDownload"];

    private readonly string _sandboxPackages = Path.Combine(WellKnownPaths.SandboxRoot, "packages");
    private readonly StampedTemplate _template;
    private readonly string _sandboxOutput;
    private readonly string _sandboxInstallPath;
    private readonly string _sandboxProjectsPath;
    private readonly string _sandboxReferencesPath;
    private readonly string _sandboxRestoreConfig;
    private readonly MessageSinkTestOutputHelper _messageSinkTestOutputHelper;
    private ITestOutputHelper? _currentTestOutputHelper;

    private protected TemplateExecutionFixture(IMessageSink messageSink, StampedTemplate template)
    {
        _template = template;
        _sandboxOutput = Path.Combine(WellKnownPaths.SandboxRoot, template.ShortName);
        _messageSinkTestOutputHelper = new(messageSink);
        _sandboxInstallPath = Path.Combine(_sandboxOutput, "install");
        _sandboxProjectsPath = Path.Combine(_sandboxOutput, "projects");
        _sandboxReferencesPath = Path.Combine(_sandboxOutput, "references");
        _sandboxRestoreConfig = Path.Combine(_sandboxOutput, "nuget.config");
    }

    private ITestOutputHelper OutputHelper => _currentTestOutputHelper ?? _messageSinkTestOutputHelper;

    public async ValueTask InitializeAsync()
    {
        var templatePackage = WellKnownPaths.TemplatePackagePath;

        CopySandboxDirectory(WellKnownPaths.TemplateSandboxSource, _sandboxOutput);
        Directory.CreateDirectory(_sandboxInstallPath);
        Directory.CreateDirectory(_sandboxProjectsPath);
        Directory.CreateDirectory(_sandboxReferencesPath);
        RestoredPackages.ClearOwnPackages(_sandboxPackages);

        var installResult = await WithSandboxRestore(new DotNetNewCommand("install", templatePackage).WithCustomHive(_sandboxInstallPath))
            .WithWorkingDirectory(_sandboxInstallPath)
            .ExecuteAsync(OutputHelper, TestContext.Current.CancellationToken);

        installResult.AssertSucceeded($"dotnet new install {templatePackage}");
    }

    internal Task<Project> CreateProjectAsync(string projectName, string[] args, CancellationToken cancellationToken) =>
        StampAsync(_sandboxProjectsPath, projectName, projectName, args, cancellationToken);

    internal Task<Project> CreateProjectAsync(string projectName, string[] args, string outputFolderName, CancellationToken cancellationToken) =>
        StampAsync(_sandboxProjectsPath, outputFolderName, projectName, args, cancellationToken);

    internal Task<Project> StampForComparisonAsync(string projectName, string[] args, string outputFolderName, CancellationToken cancellationToken) =>
        StampAsync(_sandboxReferencesPath, outputFolderName, projectName, args, cancellationToken);

    internal async Task AssertRunsOnTheTestHostSdkAsync(Project project, CancellationToken cancellationToken)
    {
        var versionResult = await new DotNetCommand(_checkTimeout, "--version")
            .WithWorkingDirectory(project.RootPath)
            .ExecuteAsync(OutputHelper, cancellationToken);

        versionResult.AssertSucceeded($"dotnet --version in {project.RootPath}");
        Assert.Equal(WellKnownPaths.SdkVersion, versionResult.StandardOutput.Trim());
    }

    internal async Task CheckAgentFilesAsync(Project project, CancellationToken cancellationToken)
    {
        string[] symbols = [.. TemplateTestUtilities.ChoiceSymbols(_template).Select(symbol => $"{symbol.Name}={TemplateTestUtilities.OptionValue(project.TemplateArgs, symbol.Name)}")];
        var checkResult = await Script(_checkTimeout, "check-agent-files.sh", [project.RootPath, .. symbols])
            .ExecuteAsync(OutputHelper, cancellationToken);

        checkResult.AssertSucceeded($"scripts/check-agent-files.sh on {project.RootPath}");
    }

    internal static void AssertOwnVersionsAreThisPacks(Project project)
    {
        var stampedFiles = StampedTree.Files(project.RootPath);
        var ownVersions = stampedFiles
            .Where(path => _msBuildExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .SelectMany(path => XDocument.Load(Path.Combine(project.RootPath, path)).Descendants()
                .Where(item => _packageItems.Contains(item.Name.LocalName, StringComparer.Ordinal))
                .Select(item => (File: path, Item: item.Name.LocalName, Id: (string?)item.Attribute("Include") ?? string.Empty, Version: (string?)item.Attribute("Version") ?? (string?)item.Attribute("VersionOverride"))))
            .Where(item => item.Id.StartsWith("BdeDev.", StringComparison.OrdinalIgnoreCase) && item.Version is not null)
            .ToArray();

        Assert.Contains(ownVersions, item => string.Equals(item.File, "Directory.Packages.props", StringComparison.Ordinal) && string.Equals(item.Id, "BdeDev.Build", StringComparison.Ordinal));
        string[] problems =
        [
            .. ownVersions
                .Where(item => !string.Equals(item.Version, WellKnownPaths.BdeDevVersion, StringComparison.Ordinal))
                .Select(item => $"{item.File} gives {item.Item} {item.Id} the version {item.Version}, not {WellKnownPaths.BdeDevVersion}, the version of the pack it was stamped from"),
            .. stampedFiles
                .Where(path => File.ReadAllText(Path.Combine(project.RootPath, path)).Contains(WellKnownPaths.VersionProperty, StringComparison.Ordinal))
                .Select(path => $"{path} names {WellKnownPaths.VersionProperty}, which the in-place build defines and no stamp carries"),
        ];
        Assert.True(problems.Length == 0, $"In the stamp at {project.RootPath}:\n{string.Join('\n', problems)}");
    }

    internal async Task RestoreProjectAsync(Project project, CancellationToken cancellationToken)
    {
        var restoreResult = await WithSandboxRestore(new DotNetCommand(_restoreTimeout, "restore", "-nologo"))
            .WithWorkingDirectory(project.RootPath)
            .ExecuteAsync(OutputHelper, cancellationToken);

        restoreResult.AssertSucceeded($"""
            dotnet restore

            Working Directory: {project.RootPath}
            Restore Config File: {_sandboxRestoreConfig}
            Local Shipping Path: {WellKnownPaths.LocalShippingPackagesPath}
            NuGet Packages Path: {_sandboxPackages}
            """);
    }

    internal void AssertRestoredFromThisPack() =>
        RestoredPackages.AssertOwnPackagesCameFromThisPack(_sandboxPackages);

    internal async Task BuildProjectAsync(Project project, CancellationToken cancellationToken)
    {
        var buildResult = await WithSandboxRestore(new DotNetCommand(_buildTimeout, "build", "--no-restore", "-warnaserror", "-nologo"))
            .WithWorkingDirectory(project.RootPath)
            .ExecuteAsync(OutputHelper, cancellationToken);

        buildResult.AssertSucceeded($"""
            dotnet build --no-restore -warnaserror

            Working Directory: {project.RootPath}
            """);
    }

    internal async Task RunStampedTestsAsync(Project project, string testClass, CancellationToken cancellationToken)
    {
        var testResult = await WithSandboxRestore(new DotNetCommand(_checkTimeout, "test", "--solution", $"{project.Name}.slnx", "--no-build", "--filter-class", $"*.{testClass}"))
            .WithWorkingDirectory(project.RootPath)
            .ExecuteAsync(OutputHelper, cancellationToken);

        testResult.AssertSucceeded($"dotnet test --filter-class *.{testClass} in {project.RootPath}");
    }

    internal async Task AssertEveryBenchmarkRunsAsync(Project project, int stampedBenchmarks, CancellationToken cancellationToken)
    {
        var benchmarks = Path.Combine("benchmarks", $"{project.Name}.Benchmarks");
        var runResult = await WithSandboxRestore(new DotNetCommand(_buildTimeout, "run", "-c", "Release", "--project", benchmarks, "--", "--filter", "*", "-j", "Dry"))
            .WithWorkingDirectory(project.RootPath)
            .ExecuteAsync(OutputHelper, cancellationToken);

        runResult.AssertSucceeded($"dotnet run -c Release --project {benchmarks} -- --filter * -j Dry in {project.RootPath}");
        Assert.Contains($"executed benchmarks: {stampedBenchmarks}", runResult.StandardOutput, StringComparison.Ordinal);
        Assert.All(_failedBenchmarkMarks, mark => Assert.DoesNotContain(mark, runResult.StandardOutput, StringComparison.Ordinal));
    }

    internal Task<TestCommandResult> FirstBuildAsync(Project project, CancellationToken cancellationToken) =>
        WithSandboxRestore(new DotNetCommand(_buildTimeout, "build", "-nologo"))
            .WithWorkingDirectory(project.RootPath)
            .ExecuteAsync(OutputHelper, cancellationToken);

    internal async Task<StampStart> StartOnComposeEnvironmentAsync(Project project, (string Name, string Value)[] composeInputs, CancellationToken cancellationToken)
    {
        var compose = await File.ReadAllTextAsync(Path.Combine(project.RootPath, "compose.yaml"), cancellationToken);
        return await StartAsync(project, ComposeEnvironment.OfService(_template.ComposeService, compose, composeInputs), cancellationToken);
    }

    internal Task<StampStart> StartOutsideDevelopmentAsync(Project project, (string Name, string Value)[] settings, CancellationToken cancellationToken) =>
        StartAsync(project, [("ASPNETCORE_ENVIRONMENT", "Production"), .. settings], cancellationToken);

    internal async Task AssertEachMissingSettingStopsTheBootAsync(Project project, RequiredSetting[] settings, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        foreach (var missing in settings)
        {
            (string Name, string Value)[] others = [.. settings.Where(setting => setting != missing).Select(setting => (setting.Variable, setting.Value))];
            var unset = await StartOutsideDevelopmentAsync(project, others, cancellationToken);
            var empty = await StartOutsideDevelopmentAsync(project, [.. others, (missing.Variable, string.Empty)], cancellationToken);
            problems.AddRange(ProblemsOf(unset, $"{missing.Package} with {missing.Key} unset", missing));
            problems.AddRange(ProblemsOf(empty, $"{missing.Package} with {missing.Key} empty", missing));
        }

        Assert.True(problems.Count == 0, string.Join("\n\n", problems));
    }

    private static IEnumerable<string> ProblemsOf(StampStart start, string startOf, RequiredSetting missing)
    {
        if (start.Listening || start.ExitOutput.Contains("Now listening on", StringComparison.Ordinal))
        {
            yield return $"{startOf} listened.";
            yield break;
        }

        if (start.ExitCode == 0)
        {
            yield return $"{startOf} exited 0.";
        }

        if (!start.ExitOutput.Contains(missing.Error, StringComparison.Ordinal))
        {
            yield return $"{startOf} never said '{missing.Error}':\n{start.ExitOutput}";
        }
    }

    private async Task<StampStart> StartAsync(Project project, (string Name, string Value)[] environment, CancellationToken cancellationToken)
    {
        var address = $"http://127.0.0.1:{FreeLoopbackPort()}";
        var command = WithSandboxRestore(new DotNetCommand(_startTimeout, "run", "--no-build", "--no-launch-profile", "--project", Path.Combine("src", $"{project.Name}{_template.AppProjectSuffix}")))
            .WithWorkingDirectory(project.RootPath)
            .WithEnvironmentVariable("ASPNETCORE_URLS", address);

        foreach (var inherited in Environment.GetEnvironmentVariables().Keys.OfType<string>().Where(RequiredSettings.IsSetBy))
        {
            command.WithoutEnvironmentVariable(inherited);
        }

        foreach (var (name, value) in environment)
        {
            command.WithEnvironmentVariable(name, value);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var run = command.ExecuteAsync(OutputHelper, stop.Token);
        var listening = await AnswersLivenessBeforeExitAsync(run, new Uri(address), cancellationToken);
        await stop.CancelAsync();

        try
        {
            var exit = await run;
            return new StampStart(listening, exit.ExitCode, exit.StandardOutput + exit.StandardError);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new StampStart(listening, ExitCode: null, string.Empty);
        }
    }

    internal async Task ReplayStampedCiAsync(Project project, CancellationToken cancellationToken)
    {
        var replayResult = await WithSandboxRestore(Script(_stampedCiTimeout, "check-stamped-ci.sh", project.RootPath))
            .ExecuteAsync(OutputHelper, cancellationToken);

        replayResult.AssertSucceeded($"scripts/check-stamped-ci.sh {project.RootPath}");
    }

    internal async Task ProveSeededBreaksTurnStampedCiRedAsync(Project project, CancellationToken cancellationToken)
    {
        var breaksResult = await WithSandboxRestore(Script(_seededBreaksTimeout, "check-stamped-ci.sh", project.RootPath, "--breaks"))
            .ExecuteAsync(OutputHelper, cancellationToken);

        Assert.True(
            breaksResult.ExitCode == 0,
            $"scripts/check-stamped-ci.sh {project.RootPath} --breaks exited {breaksResult.ExitCode}: a seeded break left the stamp's CI green or turned it red at the wrong step.\n\n{breaksResult.StandardOutput}\n{breaksResult.StandardError}");
    }

    internal async Task AssertStampUntouchedAsync(Project project, CancellationToken cancellationToken)
    {
        var reference = await StampAsync(_sandboxReferencesPath, Path.GetFileName(project.RootPath), project.Name, project.TemplateArgs, cancellationToken);
        StampedTree.AssertSame(reference.RootPath, project.RootPath);
    }

    internal void SetCurrentTestOutputHelper(ITestOutputHelper? outputHelper)
    {
        if (_currentTestOutputHelper is not null && outputHelper is not null)
        {
            throw new InvalidOperationException(
                "Cannot set the template execution test output helper when one is already present. " +
                "Template execution tests are running in parallel, which they must never do.");
        }

        _currentTestOutputHelper = outputHelper;
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private async Task<Project> StampAsync(string folder, string outputFolderName, string projectName, string[] args, CancellationToken cancellationToken)
    {
        var outputFolderPath = Path.Combine(folder, outputFolderName);

        string[] dotNetNewCommandArgs =
        [
            _template.ShortName,
            "-o", outputFolderPath,
            "-n", projectName,
            "--no-update-check",
            .. args,
        ];

        var newProjectResult = await new DotNetNewCommand(dotNetNewCommandArgs)
            .WithCustomHive(_sandboxInstallPath)
            .WithWorkingDirectory(folder)
            .ExecuteAsync(OutputHelper, cancellationToken);

        newProjectResult.AssertSucceeded($"dotnet new {string.Join(' ', dotNetNewCommandArgs)}");

        return new Project(outputFolderPath, projectName, args);
    }

    private TestCommand WithSandboxRestore(TestCommand command) => command
        .WithEnvironmentVariable("RestoreConfigFile", _sandboxRestoreConfig)
        .WithEnvironmentVariable("NUGET_PACKAGES", _sandboxPackages)
        .WithEnvironmentVariable("LOCAL_SHIPPING_PATH", WellKnownPaths.LocalShippingPackagesPath);

    private static TestCommand Script(TimeSpan timeout, string script, params string[] args)
    {
        var command = new TestCommand("bash", timeout).WithWorkingDirectory(WellKnownPaths.RepositoryRoot);
        command.Arguments.Add(Path.Combine(WellKnownPaths.ScriptsPath, script));
        foreach (var arg in args)
        {
            command.Arguments.Add(arg);
        }

        return command;
    }

    private static int FreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<bool> AnswersLivenessBeforeExitAsync(Task run, Uri address, CancellationToken cancellationToken)
    {
        using var client = new HttpClient { BaseAddress = address };

        while (!run.IsCompleted)
        {
            if (await AnswersLivenessAsync(client, cancellationToken))
            {
                return true;
            }

            await Task.Delay(_livenessPollInterval, cancellationToken);
        }

        return false;
    }

    private static async Task<bool> AnswersLivenessAsync(HttpClient client, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(_livenessPath, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private static void CopySandboxDirectory(string sandboxSource, string testSandbox)
    {
        if (Directory.Exists(testSandbox))
        {
            Directory.Delete(testSandbox, recursive: true);
        }

        Directory.CreateDirectory(testSandbox);

        var source = new DirectoryInfo(sandboxSource);

        foreach (var file in source.GetFiles())
        {
            file.CopyTo(Path.Combine(testSandbox, file.Name));
        }

        foreach (var subDirectory in source.GetDirectories())
        {
            CopySandboxDirectory(subDirectory.FullName, Path.Combine(testSandbox, subDirectory.Name));
        }
    }
}
