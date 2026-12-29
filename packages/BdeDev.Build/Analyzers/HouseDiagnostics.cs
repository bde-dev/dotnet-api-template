using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers;

public static class HouseDiagnostics
{
    public const string Category = "BdeDev.House";

    public static readonly DiagnosticDescriptor Comment = Rule(
        "BDE0001",
        "Comments are not used in .cs files",
        "Remove this {0}: carry its meaning in a name (type, member, parameter or variable) or in a test, or delete it{1}");

    public static readonly DiagnosticDescriptor PragmaSuppression = Rule(
        "BDE0002",
        "Warnings are not disabled in source",
        "Remove this #pragma warning disable and fix the code the warning points at; a rule that is wrong for every service changes in BdeDev.Build, never at the line where it fires");

    public static readonly DiagnosticDescriptor AttributeSuppression = Rule(
        "BDE0003",
        "Diagnostics are not suppressed by attribute",
        "Remove this [{0}] and fix the code the diagnostic points at; a rule that is wrong for every service changes in BdeDev.Build, never on the member where it fires");

    public static readonly DiagnosticDescriptor NoWarn = Rule(
        "BDE0004",
        "Warnings are not switched off in project files",
        "Remove this NoWarn ({0}) and fix the code the warning points at; a rule that is wrong for every service changes in BdeDev.Build, never in the service's project files");

    public static readonly DiagnosticDescriptor SeverityKey = Rule(
        "BDE0005",
        "Diagnostic severities are not set in a service's config files",
        "Remove '{0}': diagnostic severities come from BdeDev.Build and this file keeps editor and formatting settings only; fix the code the rule points at, or change the rule in BdeDev.Build for every service");

    public static readonly DiagnosticDescriptor BannedPackage = EndRule(
        "BDE0006",
        "Banned package referenced",
        "{0} is not used here, because {1}: {2}");

    public static readonly DiagnosticDescriptor BannedConstruct = Rule(
        "BDE0007",
        "Banned construct used",
        "{0} is not used here, because {1}: {2}");

    public static readonly DiagnosticDescriptor UnroutedEndpoint = EndRule(
        "BDE0008",
        "Endpoint missing from the route table",
        "Endpoint {0} is not in the route table: add .MapEndpoint<{0}>() to EndpointExtensions.MapEndpoints, which lists every route in one place");

    public static readonly DiagnosticDescriptor UnregisteredHandler = EndRule(
        "BDE0009",
        "Message handler missing from the explicit registration",
        "Message handler {0} is not registered: add .Handler<{0}>() to the routes passed to AddMessaging, so every handler is registered by name with conventional discovery off");

    public static readonly DiagnosticDescriptor OwnNamespaceUsing = Rule(
        "BDE0010",
        "Own namespaces are imported in GlobalUsings.cs only",
        "Move 'using {0};' to GlobalUsings.cs as 'global using {0};': the project's own namespaces are imported there only, so renaming the project never reorders a file's usings");

    public static readonly DiagnosticDescriptor ExtensionBlockForm = Rule(
        "BDE0011",
        "Extension blocks are for extension properties and static members",
        "Write these members as classic extension methods taking 'this {0}' in a static class; an extension block is kept for extension properties and static members");

    public static readonly DiagnosticDescriptor HouseBuildMissing = EndRule(
        "BDE0012",
        "BdeDev.Build build files are not imported",
        "BdeDev.Build's build files are not imported, so the house rules cannot see this project: reference BdeDev.Build with PrivateAssets=\"all\" and no IncludeAssets or ExcludeAssets");

    public static readonly DiagnosticDescriptor WarningsAsErrorsOff = EndRule(
        "BDE0015",
        "Warnings stay errors",
        "Remove {0}: BdeDev.Build makes every warning an error, so a warning is fixed in the code or its rule changes in BdeDev.Build for every service");

    public static readonly DiagnosticDescriptor AnalyzersOff = EndRule(
        "BDE0016",
        "The .NET analysers and code-style enforcement stay on",
        "Remove {0}: BdeDev.Build runs the .NET analysers and enforces code style in the build, so a finding is fixed in the code or its rule changes in BdeDev.Build for every service");

    public static readonly DiagnosticDescriptor AnalysisLevelLowered = EndRule(
        "BDE0017",
        "The analysis level stays at or above latest-recommended",
        "Remove {0}: BdeDev.Build sets AnalysisLevel latest-recommended as the floor for every rule category, a level or mode may only rise above it (latest-all), and a rule that is wrong changes in BdeDev.Build for every service");

    public static readonly DiagnosticDescriptor GeneratedCodeKey = Rule(
        "BDE0018",
        "Files are not marked generated in a service's config files",
        "Remove '{0}': a file marked generated escapes the analysers; generated code comes from a source generator under obj/, and a hand-written file follows every rule");

    public static readonly DiagnosticDescriptor NullableDirective = Rule(
        "BDE0019",
        "Nullable analysis is not disabled in source",
        "Remove this #nullable {0}: nullable analysis stays on in every file, so fix the warnings it reports with ? annotations and null checks");

    public static readonly DiagnosticDescriptor NullableLowered = EndRule(
        "BDE0020",
        "Nullable analysis stays enabled for the project",
        "Remove {0}: BdeDev.Build turns nullable analysis on for every project, so fix the warnings it reports with ? annotations and null checks");

    public static readonly DiagnosticDescriptor RawSqlNotConstant = Rule(
        "BDE0021",
        "Raw SQL text is a compile-time constant",
        "Pass constant SQL text to {0}: write the query with {1} and put each value in an interpolation hole, which EF sends as a parameter, instead of building the text at run time");

    public static readonly DiagnosticDescriptor AdvisoryAuditTurnedDown = EndRule(
        "BDE0023",
        "The package advisory audit stays on",
        "{0} turns the package advisory audit down: remove it, because the audit covers every package at every severity (NuGetAudit true, NuGetAuditLevel low, NuGetAuditMode all) and a high or critical advisory stays an error; bump the package an advisory names, or pin the patched version of a transitive one");

    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            customTags: WellKnownDiagnosticTags.NotConfigurable);

    private static DiagnosticDescriptor EndRule(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            customTags: [WellKnownDiagnosticTags.NotConfigurable, WellKnownDiagnosticTags.CompilationEnd]);
}
