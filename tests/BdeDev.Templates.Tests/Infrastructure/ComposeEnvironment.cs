using System.Text.RegularExpressions;

namespace BdeDev.Templates.Tests.Infrastructure;

internal static partial class ComposeEnvironment
{
    public static (string Name, string Value)[] OfApiService(string compose, (string Name, string Value)[] inputs)
    {
        var block = ApiEnvironment().Match(compose);
        var entries = block.Success
            ? block.Groups["entries"].Value
            : throw new InvalidOperationException("compose.yaml has no api service with an environment list.");

        return
        [
            .. entries
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => !line.StartsWith('#'))
                .Select(line => Read(line, inputs)),
        ];
    }

    private static (string Name, string Value) Read(string line, (string Name, string Value)[] inputs)
    {
        var entry = Entry().Match(line);
        if (!entry.Success)
        {
            throw new InvalidOperationException($"compose.yaml's api environment has a line this test cannot read: {line}");
        }

        var name = entry.Groups["name"].Value;
        var written = entry.Groups["value"].Value;
        var value = Interpolation().Replace(written, variable => Input(variable.Groups["name"].Value, inputs));
        return value.Contains('$', StringComparison.Ordinal)
            ? throw new InvalidOperationException($"compose.yaml's api environment sets {name} with an interpolation this test cannot expand: {written}")
            : (name, value);
    }

    private static string Input(string name, (string Name, string Value)[] inputs)
    {
        (string Name, string Value)[] supplied = [.. inputs.Where(input => string.Equals(input.Name, name, StringComparison.Ordinal))];
        return supplied.Length == 1
            ? supplied[0].Value
            : throw new InvalidOperationException($"compose.yaml interpolates {name}, which the test supplies {supplied.Length} times.");
    }

    [GeneratedRegex("""^  api:\n(?:    .*\n)*?    environment:\n(?<entries>(?:      .*\n)+)""", RegexOptions.ExplicitCapture | RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ApiEnvironment();

    [GeneratedRegex("""^-\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)=(?<value>.*)$""", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Entry();

    [GeneratedRegex("""\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)(:\?[^}]*)?\}""", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Interpolation();
}
