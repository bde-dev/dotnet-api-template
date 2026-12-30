using System.Globalization;
using System.Text.Json;

namespace BdeDev.Templates.Tests.Infrastructure;

internal static class TemplateTestUtilities
{
    public static (string Name, string[] Values)[] ChoiceSymbols(StampedTemplate template)
    {
        var templateJson = Path.Combine(template.Source, ".template.config", "template.json");
        using var document = JsonDocument.Parse(File.ReadAllText(templateJson));
        return
        [
            .. document.RootElement.GetProperty("symbols").EnumerateObject()
                .Where(symbol => IsString(symbol.Value, "type", "parameter") && IsString(symbol.Value, "datatype", "choice"))
                .Select(symbol => (
                    $"--{symbol.Name}",
                    symbol.Value.GetProperty("choices").EnumerateArray().Select(choice => choice.GetProperty("choice").GetString() ?? string.Empty).ToArray())),
        ];
    }

    public static IEnumerable<string[]> GetPossibleOptions(ReadOnlyMemory<(string Name, string[] Values)> options)
    {
        if (options.Length == 0)
        {
            yield return [];
            yield break;
        }

        var (name, values) = options.Span[0];

        foreach (var value in values)
        {
            foreach (var otherOptions in GetPossibleOptions(options[1..]))
            {
                yield return [$"{name}={value}", .. otherOptions];
            }
        }
    }

    public static bool HasOption(string[] args, string option, string value) =>
        args.Contains($"{option}={value}", StringComparer.Ordinal);

    public static string OptionValue(string[] args, string option) =>
        args.Select(arg => arg.Split('=', 2))
            .Where(parts => parts.Length == 2 && string.Equals(parts[0], option, StringComparison.Ordinal))
            .Select(parts => parts[1])
            .SingleOrDefault()
        ?? throw new ArgumentException($"The arguments name no value for {option}: {string.Join(' ', args)}", nameof(args));

    public static string GetProjectNameForArgs(string[] args, string prefix)
    {
        var nameParts = args
            .Select(arg => arg.Contains('=', StringComparison.Ordinal) ? arg.Split('=', 2)[1] : arg.TrimStart('-'))
            .Where(part => !string.Equals(part, "none", StringComparison.Ordinal))
            .Select(part => char.ToUpper(part[0], CultureInfo.InvariantCulture) + part[1..])
            .ToArray();

        return nameParts.Length == 0 ? $"{prefix}Defaults" : prefix + string.Concat(nameParts);
    }

    private static bool IsString(JsonElement element, string property, string expected) =>
        element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
        && string.Equals(value.GetString(), expected, StringComparison.Ordinal);
}
