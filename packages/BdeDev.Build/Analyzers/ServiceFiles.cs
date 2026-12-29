using System.Collections.Immutable;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

internal sealed class ServiceFiles
{
    internal const string OwnInput = "MSBuild";
    internal const string NestedInput = "NestedMSBuild";

    private const string ThisFileDirectory = "$(MSBuildThisFileDirectory)";
    private static readonly TimeSpan _matchTimeout = TimeSpan.FromSeconds(1);

    private readonly Lazy<ImmutableHashSet<string>> _importedFromNested;

    internal ServiceFiles(AnalyzerOptions options, CancellationToken cancellationToken)
    {
        _importedFromNested = new(() => ImportedFromNested(options, cancellationToken));
    }

    internal static string? InputOf(AdditionalText file, AnalyzerOptions options) =>
        options.AnalyzerConfigOptionsProvider.GetOptions(file).TryGetValue(HouseScope.HouseInputKey, out var input) ? input.Trim() : null;

    internal bool IsReadAsMSBuild(AdditionalText file, AnalyzerOptions options) => InputOf(file, options) switch
    {
        OwnInput => true,
        NestedInput => _importedFromNested.Value.Contains(Slashed(file.Path)),
        _ => false,
    };

    private static ImmutableHashSet<string> ImportedFromNested(AnalyzerOptions options, CancellationToken cancellationToken)
    {
        var nested = options.AdditionalFiles.Where(file => InputOf(file, options) is NestedInput).ToList();
        if (nested.Count == 0)
        {
            return ImmutableHashSet.Create<string>(StringComparer.Ordinal);
        }

        var own = options.AdditionalFiles.Where(file => InputOf(file, options) is OwnInput).ToList();
        var ownPaths = own.Select(file => Slashed(file.Path)).ToList();
        var imported = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        var unread = new Queue<AdditionalText>(own);
        while (unread.Count > 0)
        {
            var file = unread.Dequeue();
            foreach (var import in ImportsIn(file, cancellationToken))
            {
                var matches = Matcher(import, Slashed(file.Path), ownPaths);
                foreach (var found in nested.Where(candidate => matches(Slashed(candidate.Path)) && imported.Add(Slashed(candidate.Path))))
                {
                    unread.Enqueue(found);
                }
            }
        }

        return imported.ToImmutable();
    }

    private static IEnumerable<string> ImportsIn(AdditionalText file, CancellationToken cancellationToken)
    {
        try
        {
            return
            [
                .. XDocument.Parse(file.GetText(cancellationToken)?.ToString() ?? "").Descendants()
                    .Where(element => string.Equals(element.Name.LocalName, "Import", StringComparison.Ordinal) && element.Attribute("Sdk") is null)
                    .Select(element => Slashed((string?)element.Attribute("Project") ?? "").Trim())
                    .Where(import => import.Length > 0),
            ];
        }
        catch (XmlException)
        {
            return [];
        }
    }

    private static Func<string, bool> Matcher(string import, string importingFile, List<string> ownPaths)
    {
        var directory = importingFile.Substring(0, importingFile.LastIndexOf('/') + 1);
        var written = import.StartsWith(ThisFileDirectory, StringComparison.OrdinalIgnoreCase) ? directory + import.Substring(ThisFileDirectory.Length) : import;
        if (!written.Contains("$("))
        {
            var isRooted = written.StartsWith("/", StringComparison.Ordinal) || (written.Length > 1 && written[1] == ':');
            var whole = Pattern("^", isRooted ? written : directory + written);
            return whole.IsMatch;
        }

        var tail = written.Substring(written.LastIndexOf(')') + 1).TrimStart('/');
        if (tail.Length == 0)
        {
            return _ => false;
        }

        var ending = Pattern("/", tail.Substring(tail.LastIndexOf("../", StringComparison.Ordinal) is var up and >= 0 ? up + 3 : 0));
        return ownPaths.Any(path => ending.IsMatch(path)) ? _ => false : ending.IsMatch;
    }

    private static Regex Pattern(string start, string path)
    {
        var wild = Regex.Escape(Normalized(path)).Replace(@"\*\*/", "(.*/)?").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new Regex(start + wild + "$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, _matchTimeout);
    }

    private static string Normalized(string path)
    {
        var kept = new List<string>();
        foreach (var segment in path.Split('/'))
        {
            if (string.Equals(segment, "..", StringComparison.Ordinal) && kept.Count > 0)
            {
                kept.RemoveAt(kept.Count - 1);
            }
            else if (!string.Equals(segment, ".", StringComparison.Ordinal) && (segment.Length > 0 || kept.Count == 0))
            {
                kept.Add(segment);
            }
        }

        return string.Join("/", kept);
    }

    private static string Slashed(string path) => path.Replace('\\', '/');
}
