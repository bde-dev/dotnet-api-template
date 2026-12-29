using System.Collections.Immutable;

namespace BdeDev.Build.Analyzers;

internal static class BannedConstructList
{
    internal const string ResourceName = "BdeDev.Build.BannedConstructs.txt";
    internal const string Header = "kind | target | label | scope | instead | because";

    private static readonly Lazy<ImmutableArray<BannedConstruct>> _shipped = new(LoadShipped);

    internal static ImmutableArray<BannedConstruct> All => _shipped.Value;

    internal static ImmutableArray<BannedConstruct> Parse(string text)
    {
        var lines = text.Split(['\n'], StringSplitOptions.None).Select(line => line.TrimEnd('\r')).ToList();
        if (lines.Count == 0 || !string.Equals(lines[0], Header, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{ResourceName} must start with the header '{Header}'.");
        }

        var entries = ImmutableArray.CreateBuilder<BannedConstruct>();
        for (var index = 1; index < lines.Count; index++)
        {
            if (lines[index].Trim().Length > 0)
            {
                entries.Add(ParseEntry(lines[index], index + 1));
            }
        }

        return entries.ToImmutable();
    }

    private static BannedConstruct ParseEntry(string line, int lineNumber)
    {
        var fields = line.Split([" | "], StringSplitOptions.None).Select(field => field.Trim()).ToArray();
        if (fields.Length != 6 || fields.Any(field => field.Length == 0))
        {
            throw new InvalidOperationException($"{ResourceName} line {lineNumber} needs six non-empty fields: {Header}.");
        }

        var kind = fields[0] switch
        {
            "package" => BannedKind.Package,
            "member" => BannedKind.Member,
            "declared-type-suffix" => BannedKind.DeclaredTypeSuffix,
            "generic-type" => BannedKind.GenericType,
            _ => throw new InvalidOperationException($"{ResourceName} line {lineNumber} has an unknown kind '{fields[0]}'."),
        };

        var scope = fields[3] switch
        {
            "all" => BannedScope.All,
            "non-test" => BannedScope.NonTest,
            "outside-bdedev" => BannedScope.OutsideBdeDevPackages,
            _ => throw new InvalidOperationException($"{ResourceName} line {lineNumber} has an unknown scope '{fields[3]}'."),
        };

        return new BannedConstruct(kind, fields[1], fields[2], scope, fields[4], fields[5]);
    }

    private static ImmutableArray<BannedConstruct> LoadShipped()
    {
        using var stream = typeof(BannedConstructList).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The house analyser assembly is missing its embedded {ResourceName}.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
