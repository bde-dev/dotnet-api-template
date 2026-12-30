using System.Xml;
using System.Xml.Linq;

namespace BdeDev.Build.Analyzers;

internal static class MSBuildNoWarn
{
    private const string Inherited = "$(NoWarn)";
    private static readonly char[] _separators = [';', ',', ' ', '\t', '\r', '\n'];

    internal static IReadOnlyList<ConfigFinding> Find(string path, string text)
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

        var findings = new List<ConfigFinding>();
        foreach (var element in document.Descendants())
        {
            if (string.Equals(element.Name.LocalName, "NoWarn", StringComparison.OrdinalIgnoreCase) && !DiscordPrereleaseException.Is(path, element))
            {
                Add(findings, element, element.Value);
            }

            foreach (var attribute in element.Attributes())
            {
                if (string.Equals(attribute.Name.LocalName, "NoWarn", StringComparison.OrdinalIgnoreCase))
                {
                    Add(findings, attribute, attribute.Value);
                }
            }
        }

        return findings;
    }

    private static void Add(List<ConfigFinding> findings, IXmlLineInfo position, string value)
    {
        var added = value
            .Split(_separators, StringSplitOptions.RemoveEmptyEntries)
            .Where(code => !string.Equals(code, Inherited, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (added.Count > 0)
        {
            findings.Add(new ConfigFinding(position.LineNumber - 1, string.Join(";", added)));
        }
    }
}
