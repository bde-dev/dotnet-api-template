using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers.Tests.Infrastructure;

internal sealed class HouseOptionsProvider(DictionaryOptions global, IReadOnlyDictionary<string, DictionaryOptions> byPath)
    : AnalyzerConfigOptionsProvider
{
    public override AnalyzerConfigOptions GlobalOptions => global;

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => byPath.GetValueOrDefault(tree.FilePath) ?? DictionaryOptions.Empty;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => byPath.GetValueOrDefault(textFile.Path) ?? DictionaryOptions.Empty;
}
