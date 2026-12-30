using System.Xml.Linq;

namespace BdeDev.Build.Analyzers;

internal static class AdvisoryAudit
{
    private const string Suppression = "NuGetAuditSuppress";
    private const string ListPrefix = "BdeDev";
    private const string Mode = "NuGetAuditMode";
    private const string SetMode = "add <NuGetAuditMode>all</NuGetAuditMode> to the project or Directory.Build.props, since the SDK's own default below .NET 10 is direct";

    private static readonly string[] _failing = ["NU1903", "NU1904", "NU1905"];
    private static readonly string[] _reported = ["NU1901", "NU1902", "NU1903", "NU1904", "NU1905"];
    private static readonly string[] _settings = ["NuGetAudit", "NuGetAuditLevel", Mode, "EmitAssetsLogMessages"];
    private static readonly string[] _lists = [Suppression, "MSBuildWarningsAsMessages", "MSBuildWarningsNotAsErrors"];
    private static readonly char[] _separators = [';', ',', ' ', '\t', '\r', '\n'];

    internal static SettingFinding? FindInFile(XElement element, int lineIndex)
    {
        var name = element.Name.LocalName;
        var value = Is(name, Suppression)
            ? (element.Attribute("Include") ?? element.Attribute("Update"))?.Value.Trim() ?? ""
            : element.Value.Trim();
        return TurnsDown(name, value) ? Finding(name, value, lineIndex) : null;
    }

    internal static IReadOnlyList<SettingFinding> FindEvaluated(Func<string, string> property)
    {
        var errors = property(ListPrefix + "MSBuildWarningsAsErrors").Trim();
        return
        [
            .. _settings.Select(name => (Name: name, Value: property(name).Trim()))
                .Concat(_lists.Select(name => (Name: name, Value: property(ListPrefix + name).Trim())))
                .Where(setting => TurnsDown(setting.Name, setting.Value))
                .Select(setting => Is(setting.Name, Mode)
                    ? new SettingFinding(HouseDiagnostics.AdvisoryAuditTurnedDown, setting.Name, setting.Value, lineIndex: 0, SetMode)
                    : Finding(setting.Name, setting.Value, lineIndex: 0)),
            .. _failing.All(code => Names(errors, code)) ? [] : new[] { Finding("MSBuildWarningsAsErrors", errors, lineIndex: 0) },
        ];
    }

    private static bool TurnsDown(string name, string value) => name switch
    {
        _ when Is(name, "NuGetAudit") || Is(name, "EmitAssetsLogMessages") => !Is(value, "true"),
        _ when Is(name, "NuGetAuditLevel") => !Is(value, "low"),
        _ when Is(name, Mode) => !Is(value, "all"),
        _ when Is(name, Suppression) => value.Length > 0,
        _ when Is(name, "MSBuildWarningsAsMessages") => _reported.Any(code => Names(value, code)),
        _ when Is(name, "MSBuildWarningsNotAsErrors") => _failing.Any(code => Names(value, code)),
        _ => false,
    };

    private static SettingFinding Finding(string name, string value, int lineIndex) =>
        new(HouseDiagnostics.AdvisoryAuditTurnedDown, name, value, lineIndex);

    private static bool Names(string codes, string code) =>
        codes.Split(_separators, StringSplitOptions.RemoveEmptyEntries).Any(listed => Is(listed, code));

    private static bool Is(string value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
