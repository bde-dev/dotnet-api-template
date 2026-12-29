namespace BdeDev.Build.Analyzers;

internal sealed class ConfigFinding(int lineIndex, string subject)
{
    public int LineIndex { get; } = lineIndex;

    public string Subject { get; } = subject;
}
