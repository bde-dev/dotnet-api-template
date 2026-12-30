using System.Xml.Linq;

namespace BdeDev.Build.Analyzers;

internal static class DiscordPrereleaseException
{
    private const string File = "BdeDev.Build.targets";
    private const string OnlyForDiscord = "'$(PackageId)' == 'BdeDev.Discord'";
    private const string PrereleaseDependency = "$(NoWarn);NU5104";

    internal static bool Is(string path, XElement noWarn) =>
        string.Equals(Path.GetFileName(path), File, StringComparison.Ordinal)
        && string.Equals((string?)noWarn.Attribute("Condition"), OnlyForDiscord, StringComparison.Ordinal)
        && string.Equals(noWarn.Value, PrereleaseDependency, StringComparison.OrdinalIgnoreCase);
}
