using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers;

internal sealed class SettingFinding(DiagnosticDescriptor descriptor, string property, string value, int lineIndex)
{
    public DiagnosticDescriptor Descriptor { get; } = descriptor;

    public string Property { get; } = property;

    public string Subject { get; } = $"{property} '{value}'";

    public int LineIndex { get; } = lineIndex;
}
