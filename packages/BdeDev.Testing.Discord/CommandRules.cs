using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BdeDev.Testing.Discord;

internal static partial class CommandRules
{
    private const int SlashCommand = 1;
    private const int LongestName = 32;
    private const int LongestDescription = 100;
    private const int LongestChoiceName = 100;
    private const int MatchTimeoutMilliseconds = 1000;

    public static IReadOnlyList<string> Broken(string registration)
    {
        var commands = JsonNode.Parse(registration)?.AsArray().OfType<JsonObject>() ?? [];
        return [.. commands.SelectMany(BrokenBy)];
    }

    private static IEnumerable<string> BrokenBy(JsonObject command)
    {
        var name = TextAt(command, "name");
        var length = LengthOf(name);
        return ((int?)command["type"] ?? SlashCommand, length) switch
        {
            (SlashCommand, _) => BrokenByPart($"the command '{name}'", command),
            (_, >= 1 and <= LongestName) => [],
            _ => [$"the command '{name}' has a name of {length} characters, not 1 to {LongestName}"],
        };
    }

    private static IEnumerable<string> BrokenByPart(string part, JsonObject described)
    {
        var name = TextAt(described, "name");
        if (!AllowedName().IsMatch(name) || !string.Equals(name, name.ToLowerInvariant(), StringComparison.Ordinal))
        {
            yield return $"{part} has a name that is not 1 to {LongestName} lower-case letters, digits, hyphens or underscores";
        }

        var description = LengthOf(TextAt(described, "description"));
        if (description is < 1 or > LongestDescription)
        {
            yield return $"{part} has a description of {description} characters, not 1 to {LongestDescription}";
        }

        foreach (var choice in PartsAt(described, "choices").Select(choice => TextAt(choice, "name")).Where(choice => LengthOf(choice) is < 1 or > LongestChoiceName))
        {
            yield return $"{part} has the choice '{choice}' of {LengthOf(choice)} characters, not 1 to {LongestChoiceName}";
        }

        foreach (var broken in PartsAt(described, "options").SelectMany(option => BrokenByPart($"the option '{TextAt(option, "name")}' of {part}", option)))
        {
            yield return broken;
        }
    }

    private static IEnumerable<JsonObject> PartsAt(JsonObject described, string name) => described[name]?.AsArray().OfType<JsonObject>() ?? [];

    private static string TextAt(JsonObject described, string name) => (string?)described[name] ?? "";

    private static int LengthOf(string text) => text.EnumerateRunes().Count();

    [GeneratedRegex(@"^[-_\u02BC\p{L}\p{N}\p{IsDevanagari}\p{IsThai}]{1,32}\z", RegexOptions.CultureInvariant, MatchTimeoutMilliseconds)]
    private static partial Regex AllowedName();
}
