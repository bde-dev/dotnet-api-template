using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers;

internal static class RuleSetSettings
{
    internal const string LatestAnalysisLevelKey = "build_property.BdeDevLatestAnalysisLevel";

    private const string InheritedWarningsNotAsErrors = "$(WarningsNotAsErrors)";
    private const int RecommendedRank = 3;

    private static readonly string[] _categories =
    [
        "Design", "Documentation", "Globalization", "Interoperability", "Maintainability", "Naming",
        "Performance", "Reliability", "Security", "Style", "Usage",
    ];

    private static readonly string[] _mustBeTrue = ["TreatWarningsAsErrors", "CodeAnalysisTreatWarningsAsErrors", "EnforceCodeStyleInBuild"];
    private static readonly char[] _separators = [';', ',', ' ', '\t', '\r', '\n'];

    internal static IReadOnlyList<SettingFinding> FindInProjectFile(string text, Func<string, string> evaluated, string? latestAnalysisLevel)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(text, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return [];
        }

        string ModeBeside(string level)
        {
            var mode = "AnalysisMode" + level.Substring("AnalysisLevel".Length);
            var written = document.Descendants().Where(element => Is(element.Name.LocalName, mode)).Select(element => element.Value).ToList();
            return written.Count > 0 ? written.OrderBy(ModeRank).First() : evaluated(mode);
        }

        var findings = new List<SettingFinding>();
        foreach (var element in document.Descendants())
        {
            var property = element.Name.LocalName;
            var value = element.Value.Trim();
            var descriptor = DescriptorFor(property);
            if (descriptor is not null && LowersInFile(property, value, ModeBeside, latestAnalysisLevel))
            {
                findings.Add(new SettingFinding(descriptor, property, value, ((IXmlLineInfo)element).LineNumber - 1));
            }

            if (AdvisoryAudit.FindInFile(element, ((IXmlLineInfo)element).LineNumber - 1) is { } turnedDown)
            {
                findings.Add(turnedDown);
            }
        }

        return findings;
    }

    internal static IReadOnlyList<SettingFinding> FindEvaluated(Func<string, string> property, string? latestAnalysisLevel)
    {
        var findings = new List<SettingFinding>();
        foreach (var name in _mustBeTrue)
        {
            AddIf(findings, name, property(name), !IsTrue(property(name)));
        }

        AddIf(findings, "WarningsNotAsErrors", property("WarningsNotAsErrors"), property("WarningsNotAsErrors").Trim().Length > 0);
        AddIf(findings, "EnableNETAnalyzers", property("EnableNETAnalyzers"), Is(property("EnableNETAnalyzers"), "false"));
        AddIf(findings, "Nullable", property("Nullable"), !Is(property("Nullable"), "enable"));

        var coreLevel = property("AnalysisLevel");
        var coreMode = property("AnalysisMode");
        AddIf(findings, "AnalysisLevel", coreLevel, !Meets(coreLevel, coreMode, latestAnalysisLevel));
        foreach (var category in _categories)
        {
            var level = property("AnalysisLevel" + category);
            var mode = property("AnalysisMode" + category);
            if (InheritsCore(level, coreLevel) && InheritsCore(mode, coreMode))
            {
                continue;
            }

            var effectiveLevel = level.Trim().Length > 0 ? level : coreLevel;
            var name = level.Trim().Length > 0 ? "AnalysisLevel" + category : "AnalysisMode" + category;
            AddIf(findings, name, property(name), !Meets(effectiveLevel, mode, latestAnalysisLevel));
        }

        findings.AddRange(AdvisoryAudit.FindEvaluated(property));
        return findings;
    }

    internal static bool Meets(string level, string fallbackMode, string? latestAnalysisLevel)
    {
        var trimmed = level.Trim();
        var dash = trimmed.IndexOf('-');
        var prefix = dash < 0 ? trimmed : trimmed.Substring(0, dash);
        var suffix = dash < 0 ? "" : trimmed.Substring(dash + 1);
        var mode = suffix.Length > 0 ? suffix : fallbackMode;
        return LevelMeets(prefix, latestAnalysisLevel) && ModeRank(mode) >= RecommendedRank;
    }

    private static bool LowersInFile(string property, string value, Func<string, string> modeBeside, string? latestAnalysisLevel) => property switch
    {
        _ when _mustBeTrue.Contains(property, StringComparer.OrdinalIgnoreCase) || Is(property, "EnableNETAnalyzers") => !IsTrue(value),
        _ when Is(property, "WarningsNotAsErrors") =>
            value.Split(_separators, StringSplitOptions.RemoveEmptyEntries).Any(code => !Is(code, InheritedWarningsNotAsErrors)),
        _ when Is(property, "Nullable") => !Is(value, "enable"),
        _ when property.StartsWith("AnalysisMode", StringComparison.OrdinalIgnoreCase) => ModeRank(value) < RecommendedRank,
        _ => !Meets(value, modeBeside(property), latestAnalysisLevel),
    };

    private static DiagnosticDescriptor? DescriptorFor(string property) => property switch
    {
        _ when _mustBeTrue.Take(2).Contains(property, StringComparer.OrdinalIgnoreCase) || Is(property, "WarningsNotAsErrors") =>
            HouseDiagnostics.WarningsAsErrorsOff,
        _ when Is(property, "EnableNETAnalyzers") || Is(property, "EnforceCodeStyleInBuild") => HouseDiagnostics.AnalyzersOff,
        _ when Is(property, "Nullable") => HouseDiagnostics.NullableLowered,
        _ when IsAnalysisProperty(property) => HouseDiagnostics.AnalysisLevelLowered,
        _ => null,
    };

    private static bool InheritsCore(string categoryValue, string coreValue) =>
        categoryValue.Trim().Length == 0 || Is(categoryValue.Trim(), coreValue.Trim());

    private static bool IsAnalysisProperty(string property) =>
        Is(property, "AnalysisLevel") || Is(property, "AnalysisMode")
        || _categories.Any(category => Is(property, "AnalysisLevel" + category) || Is(property, "AnalysisMode" + category));

    private static void AddIf(List<SettingFinding> findings, string property, string value, bool lowered)
    {
        var descriptor = DescriptorFor(property);
        if (lowered && descriptor is not null)
        {
            findings.Add(new SettingFinding(descriptor, property, value.Trim(), lineIndex: 0));
        }
    }

    private static bool LevelMeets(string prefix, string? latestAnalysisLevel) =>
        prefix.Length == 0 || Is(prefix, "latest") || Is(prefix, "preview")
        || (double.TryParse(prefix, NumberStyles.Float, CultureInfo.InvariantCulture, out var level)
            && double.TryParse(latestAnalysisLevel, NumberStyles.Float, CultureInfo.InvariantCulture, out var latest)
            && level >= latest);

    private static int ModeRank(string mode) => mode.Trim().ToUpperInvariant() switch
    {
        "" or "DEFAULT" => 2,
        "NONE" or "ALLDISABLEDBYDEFAULT" => 0,
        "MINIMUM" => 1,
        "RECOMMENDED" => RecommendedRank,
        "ALL" or "ALLENABLEDBYDEFAULT" => 4,
        _ => -1,
    };

    private static bool IsTrue(string value) => Is(value.Trim(), "true");

    private static bool Is(string value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
