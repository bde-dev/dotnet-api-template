using System.Reflection;

namespace BdeDev.Templates.Tests.Infrastructure;

internal static class WellKnownPaths
{
    public const string TemplatePackageName = "BdeDev.Templates";
    public const string TemplateName = "bde-webapi";
    public const string VersionProperty = "BdeDevVersion";

    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string LocalShippingPackagesPath { get; } = Path.Combine(RepositoryRoot, "artifacts");

    public static string TemplateSource { get; } = Path.Combine(RepositoryRoot, "templates", "WebApi");

    public static string TemplateSandboxSource { get; } = Path.Combine(RepositoryRoot, "tests", "BdeDev.Templates.Tests", "Infrastructure", "TemplateSandbox");

    public static string SandboxRoot { get; } = Path.Combine(RepositoryRoot, "tests", "BdeDev.Templates.Tests", "bin", "Sandbox");

    public static string ScriptsPath { get; } = Path.Combine(RepositoryRoot, "scripts");

    public static string DotNetRoot { get; } = FindDotNetRoot();

    public static string DotNetExePath { get; } = Path.Combine(DotNetRoot, "dotnet");

    public static string BdeDevVersion { get; } = BuildMetadata(VersionProperty);

    public static string SdkVersion { get; } = BuildMetadata("NETCoreSdkVersion");

    public static string TemplatePackagePath
    {
        get
        {
            var path = Path.Combine(LocalShippingPackagesPath, $"{TemplatePackageName}.{BdeDevVersion}.nupkg");
            return File.Exists(path)
                ? path
                : throw new InvalidOperationException($"{path} does not exist. Run scripts/pack.sh, which packs this commit at BdeDevVersion {BdeDevVersion}, before the template tests.");
        }
    }

    private static string FindRepositoryRoot()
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

    private static string FindDotNetRoot()
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)
            ?? throw new InvalidOperationException("The runtime the test host runs on has no directory.");
        var root = Directory.GetParent(runtime)?.Parent?.Parent?.FullName
            ?? throw new InvalidOperationException($"{runtime} is not inside a dotnet installation's shared/Microsoft.NETCore.App folder.");
        return File.Exists(Path.Combine(root, "dotnet"))
            ? root
            : throw new InvalidOperationException($"No dotnet executable in {root}, the installation the test host runs on.");
    }

    private static string BuildMetadata(string key) =>
        typeof(WellKnownPaths).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => string.Equals(attribute.Key, key, StringComparison.Ordinal))
            .Select(attribute => attribute.Value)
            .SingleOrDefault(value => !string.IsNullOrEmpty(value))
        ?? throw new InvalidOperationException($"The test assembly carries no {key}; the project file stamps it from MSBuild.");
}
