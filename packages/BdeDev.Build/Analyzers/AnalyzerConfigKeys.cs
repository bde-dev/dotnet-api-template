using Microsoft.CodeAnalysis.Text;

namespace BdeDev.Build.Analyzers;

internal static class AnalyzerConfigKeys
{
    internal static IReadOnlyList<ConfigFinding> Severities(SourceText text) =>
        Find(text, (key, _) => IsSeverityKey(key));

    internal static IReadOnlyList<ConfigFinding> GeneratedCode(SourceText text) =>
        Find(text, (key, value) =>
            string.Equals(key, "generated_code", StringComparison.OrdinalIgnoreCase)
            && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

    private static List<ConfigFinding> Find(SourceText text, Func<string, string, bool> matches)
    {
        var findings = new List<ConfigFinding>();
        foreach (var line in text.Lines)
        {
            var content = line.ToString().Trim();
            if (content.Length == 0 || content[0] is '#' or ';' or '[')
            {
                continue;
            }

            var separator = content.IndexOfAny(['=', ':']);
            if (separator < 0)
            {
                continue;
            }

            var key = content.Substring(0, separator).Trim();
            var value = content.Substring(separator + 1).Trim();
            if (matches(key, value))
            {
                findings.Add(new ConfigFinding(line.LineNumber, $"{key} = {value}"));
            }
        }

        return findings;
    }

    private static bool IsSeverityKey(string key) =>
        (key.StartsWith("dotnet_diagnostic.", StringComparison.OrdinalIgnoreCase)
            && key.EndsWith(".severity", StringComparison.OrdinalIgnoreCase))
        || (key.StartsWith("dotnet_analyzer_diagnostic.", StringComparison.OrdinalIgnoreCase)
            && key.EndsWith("severity", StringComparison.OrdinalIgnoreCase));
}
