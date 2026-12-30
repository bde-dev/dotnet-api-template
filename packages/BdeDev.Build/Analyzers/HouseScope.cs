using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

internal static class HouseScope
{
    internal const string RulesKey = "build_property.BdeDevHouseRules";
    internal const string IntermediateOutputKey = "build_property.BdeDevIntermediateOutputPath";
    internal const string ProjectReferencesKey = "build_property.BdeDevProjectReferences";
    internal const string PackageVersionKey = "build_property.BdeDevVersion";
    internal const string HandWrittenKey = "build_metadata.Compile.BdeDevHandWritten";
    internal const string HouseInputKey = "build_metadata.AdditionalFiles.BdeDevHouseInput";

    internal static bool IsHouseBuild(AnalyzerOptions options) =>
        IsTrue(options.AnalyzerConfigOptionsProvider.GlobalOptions, RulesKey);

    internal static bool IsHandWritten(SyntaxTree tree, AnalyzerOptions options)
    {
        if (!IsHouseBuild(options))
        {
            return false;
        }

        var provider = options.AnalyzerConfigOptionsProvider;
        var underIntermediateOutput = provider.GlobalOptions.TryGetValue(IntermediateOutputKey, out var intermediate)
            && intermediate.Length > 0
            && tree.FilePath.StartsWith(intermediate, StringComparison.Ordinal);

        return !underIntermediateOutput && IsTrue(provider.GetOptions(tree), HandWrittenKey);
    }

    internal static bool IsTestProject(Compilation compilation) =>
        compilation.ReferencedAssemblyNames.Any(identity => identity.Name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase));

    internal static bool IsBdeDevPackage(Compilation compilation, AnalyzerOptions options) =>
        compilation.AssemblyName?.StartsWith("BdeDev.", StringComparison.Ordinal) == true
        && options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(PackageVersionKey, out var version)
        && version.Trim().Length > 0;

    internal static bool IsExternallyVisible(ISymbol symbol)
    {
        for (var current = symbol; current is not null and not INamespaceSymbol; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
            {
                return false;
            }
        }

        return true;
    }

    internal static ImmutableHashSet<IAssemblySymbol> OwnAssemblies(Compilation compilation, AnalyzerOptions options)
    {
        var referenced = options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(ProjectReferencesKey, out var list)
            ? list.Split([';'], StringSplitOptions.RemoveEmptyEntries).Select(name => name.Trim()).ToImmutableHashSet(StringComparer.Ordinal)
            : ImmutableHashSet.Create<string>(StringComparer.Ordinal);

        var own = ImmutableHashSet.CreateBuilder<IAssemblySymbol>(SymbolEqualityComparer.Default);
        own.Add(compilation.Assembly);
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly && referenced.Contains(assembly.Name))
            {
                own.Add(assembly);
            }
        }

        return own.ToImmutable();
    }

    private static bool IsTrue(AnalyzerConfigOptions options, string key) =>
        options.TryGetValue(key, out var value) && string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
}
