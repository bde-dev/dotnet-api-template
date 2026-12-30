using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers.Tests.Infrastructure;

internal sealed class HouseProject(string assemblyName = "Plain.Demo.Api")
{
    public const string ProjectDirectory = "/src/Plain.Demo.Api/";
    public const string IntermediateOutput = "/src/Plain.Demo.Api/obj/Debug/net11.0/";

    private static readonly string _sdkLatestAnalysisLevel =
        typeof(HouseProject).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => string.Equals(attribute.Key, "BdeDevLatestAnalysisLevel", StringComparison.Ordinal))
            .Select(attribute => attribute.Value)
            .SingleOrDefault(value => !string.IsNullOrEmpty(value))
        ?? throw new InvalidOperationException("The test assembly carries no BdeDevLatestAnalysisLevel; the project file stamps it from the SDK's _LatestAnalysisLevel.");

    private readonly List<SeededSource> _sources = [];
    private readonly List<MetadataReference> _references = [.. FrameworkReferences.All];
    private readonly List<string> _projectReferences = [];
    private readonly List<SeededFile> _additionalFiles = [];
    private readonly Dictionary<string, ReportDiagnostic> _noWarn = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, ReportDiagnostic> _severities = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, string> _settings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TreatWarningsAsErrors"] = "true",
        ["CodeAnalysisTreatWarningsAsErrors"] = "true",
        ["WarningsNotAsErrors"] = "",
        ["EnableNETAnalyzers"] = "true",
        ["EnforceCodeStyleInBuild"] = "true",
        ["Nullable"] = "enable",
        ["AnalysisLevel"] = "latest-recommended",
        ["AnalysisMode"] = "",
        ["NuGetAudit"] = "true",
        ["NuGetAuditLevel"] = "low",
        ["NuGetAuditMode"] = "all",
        ["EmitAssetsLogMessages"] = "true",
        ["BdeDevNuGetAuditSuppress"] = "",
        ["BdeDevMSBuildWarningsAsErrors"] = ",NU1605,NU1903,NU1904,NU1905",
        ["BdeDevMSBuildWarningsNotAsErrors"] = ",NU1901,NU1902",
        ["BdeDevMSBuildWarningsAsMessages"] = ",1701,1702",
        ["BdeDevLatestAnalysisLevel"] = _sdkLatestAnalysisLevel,
    };

    private bool _houseBuildFiles = true;
    private bool _markedGenerated;

    public HouseProject Setting(string property, string value)
    {
        _settings[property] = value;
        return this;
    }

    public HouseProject Source(string relativePath, string text)
    {
        _sources.Add(new SeededSource(ProjectDirectory + relativePath, text, HandWritten: true));
        return this;
    }

    public HouseProject GeneratorOutput(string text)
    {
        _sources.Add(new SeededSource($"Some.Generator/Some.Generator.Emitter/Output{_sources.Count}.g.cs", text, HandWritten: false));
        return this;
    }

    public HouseProject IntermediateOutputSource(string fileName, string text)
    {
        _sources.Add(new SeededSource(IntermediateOutput + fileName, text, HandWritten: true));
        return this;
    }

    public HouseProject Reference(MetadataReference reference)
    {
        _references.Add(reference);
        return this;
    }

    public HouseProject ProjectReference(MetadataReference reference, string referencedAssemblyName)
    {
        _references.Add(reference);
        _projectReferences.Add(referencedAssemblyName);
        return this;
    }

    public HouseProject AdditionalFile(string path, string text, string houseInput)
    {
        _additionalFiles.Add(new SeededFile(path, text, houseInput));
        return this;
    }

    public HouseProject NoWarn(string id)
    {
        _noWarn[id] = ReportDiagnostic.Suppress;
        return this;
    }

    public HouseProject EditorConfigSeverity(string id, ReportDiagnostic severity)
    {
        _severities[id] = severity;
        return this;
    }

    public HouseProject MarkedGeneratedByEditorConfig()
    {
        _markedGenerated = true;
        return this;
    }

    public HouseProject WithoutHouseBuildFiles()
    {
        _houseBuildFiles = false;
        return this;
    }

    public Task<ImmutableArray<Diagnostic>> AnalyzeAsync(DiagnosticAnalyzer analyzer, CancellationToken cancellationToken) =>
        AnalyzeAsync([analyzer], cancellationToken);

    public async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(ImmutableArray<DiagnosticAnalyzer> analyzers, CancellationToken cancellationToken)
    {
        var compilation = Compile(cancellationToken);
        var failures = new ConcurrentQueue<string>();
        var options = new CompilationWithAnalyzersOptions(
            AnalyzerOptions(),
            onAnalyzerException: (exception, analyzer, _) => failures.Enqueue($"{analyzer.GetType().Name}: {exception}"),
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: false);

        var diagnostics = await compilation.WithAnalyzers(analyzers, options).GetAnalyzerDiagnosticsAsync(cancellationToken);
        return failures.IsEmpty
            ? diagnostics
            : throw new InvalidOperationException($"An analyser threw: {string.Join(Environment.NewLine, failures)}");
    }

    private CSharpCompilation Compile(CancellationToken cancellationToken)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose);
        var trees = _sources.Select(source =>
            CSharpSyntaxTree.ParseText(source.Text, parseOptions, source.Path, Encoding.UTF8, cancellationToken));

        var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
            .WithSpecificDiagnosticOptions(_noWarn)
            .WithSyntaxTreeOptionsProvider(new TreeOptions(_severities, _markedGenerated));

        var compilation = CSharpCompilation.Create(assemblyName, trees, _references, compilationOptions);
        var errors = compilation.GetDiagnostics(cancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();
        return errors.Count == 0
            ? compilation
            : throw new InvalidOperationException($"Seeded sources do not compile: {string.Join(Environment.NewLine, errors)}");
    }

    private AnalyzerOptions AnalyzerOptions()
    {
        var global = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [HouseScope.IntermediateOutputKey] = IntermediateOutput,
            [HouseScope.ProjectReferencesKey] = string.Join(";", _projectReferences),
        };
        if (_houseBuildFiles)
        {
            global[HouseScope.RulesKey] = "true";
            foreach (var setting in _settings)
            {
                global["build_property." + setting.Key] = setting.Value;
            }
        }

        var byPath = new Dictionary<string, DictionaryOptions>(StringComparer.Ordinal);
        foreach (var source in _sources.Where(source => source.HandWritten))
        {
            byPath[source.Path] = Options(HouseScope.HandWrittenKey, "true");
        }

        foreach (var file in _additionalFiles)
        {
            byPath[file.Path] = Options(HouseScope.HouseInputKey, file.HouseInput);
        }

        var texts = _additionalFiles.Select(AdditionalText (file) => new InMemoryText(file.Path, file.Text)).ToImmutableArray();
        return new AnalyzerOptions(texts, new HouseOptionsProvider(new DictionaryOptions(global), byPath));
    }

    private static DictionaryOptions Options(string key, string value) =>
        new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [key] = value });

    private sealed record SeededSource(string Path, string Text, bool HandWritten);

    private sealed record SeededFile(string Path, string Text, string HouseInput);
}
