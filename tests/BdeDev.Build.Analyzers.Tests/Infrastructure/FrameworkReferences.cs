using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests.Infrastructure;

internal static class FrameworkReferences
{
    private static readonly Lazy<ImmutableArray<MetadataReference>> _all = new(Load);

    public static ImmutableArray<MetadataReference> All => _all.Value;

    private static ImmutableArray<MetadataReference> Load()
    {
        var frameworkDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)
            ?? throw new InvalidOperationException("The running framework has no directory to reference.");
        var trusted = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
            ?? throw new InvalidOperationException("The test host lists no trusted platform assemblies.");

        return [.. trusted
            .Split(Path.PathSeparator)
            .Where(path => string.Equals(Path.GetDirectoryName(path), frameworkDirectory, StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path))];
    }
}
