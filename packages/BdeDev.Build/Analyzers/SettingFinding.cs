using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers;

internal sealed class SettingFinding(DiagnosticDescriptor descriptor, string property, string value, int lineIndex, string remedy = "remove it")
{
    public DiagnosticDescriptor Descriptor { get; } = descriptor;

    public string Property { get; } = property;

    public string Subject { get; } = $"{property} '{value}'";

    public string Remedy { get; } = remedy;

    public int LineIndex { get; } = lineIndex;
}
