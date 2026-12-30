using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace BdeDev.Build.CodeFixes;

internal static class CommentStripper
{
    internal static SourceText Strip(SourceText text, IEnumerable<TextSpan> comments)
    {
        var removals = comments
            .Select(span => WithoutLineBreak(text, span))
            .Where(span => !span.IsEmpty)
            .OrderBy(span => span.Start)
            .ToList();
        if (removals.Count == 0)
        {
            return text;
        }

        var kept = new List<KeptLine>();
        var removedSinceKept = false;
        foreach (var line in text.Lines)
        {
            var content = text.ToString(line.Span);
            var lineBreak = text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak));
            var cuts = CutsOn(line, removals);
            var remaining = cuts.Count == 0 ? content : Remove(content, cuts);
            if (cuts.Count > 0 && remaining.Trim().Length == 0)
            {
                removedSinceKept = true;
                continue;
            }

            var isBlank = remaining.Trim().Length == 0;
            if (isBlank && removedSinceKept && (kept.Count == 0 || kept[kept.Count - 1].IsBlank))
            {
                continue;
            }

            kept.Add(new KeptLine(remaining, lineBreak, isBlank));
            removedSinceKept = removedSinceKept && isBlank;
        }

        while (removedSinceKept && kept.Count > 0 && kept[kept.Count - 1].IsBlank)
        {
            kept.RemoveAt(kept.Count - 1);
        }

        var builder = new StringBuilder(text.Length);
        foreach (var line in kept)
        {
            builder.Append(line.Content).Append(line.LineBreak);
        }

        return SourceText.From(builder.ToString(), text.Encoding, text.ChecksumAlgorithm);
    }

    private static TextSpan WithoutLineBreak(SourceText text, TextSpan span)
    {
        var end = span.End;
        while (end > span.Start && text[end - 1] is '\r' or '\n')
        {
            end--;
        }

        return TextSpan.FromBounds(span.Start, end);
    }

    private static List<TextSpan> CutsOn(TextLine line, List<TextSpan> removals)
    {
        var cuts = new List<TextSpan>();
        foreach (var removal in removals)
        {
            var start = Math.Max(removal.Start, line.Start);
            var end = Math.Min(removal.End, line.End);
            if (end > start)
            {
                cuts.Add(TextSpan.FromBounds(start - line.Start, end - line.Start));
            }
            else if (line.Span.IsEmpty && removal.Start < line.Start && removal.End > line.Start)
            {
                cuts.Add(new TextSpan(0, 0));
            }
        }

        return cuts;
    }

    private static string Remove(string content, List<TextSpan> cuts)
    {
        var builder = new StringBuilder(content.Length);
        var position = 0;
        foreach (var cut in cuts)
        {
            builder.Append(content, position, Math.Max(0, cut.Start - position));
            position = Math.Max(position, cut.End);
            var next = position;
            while (next < content.Length && content[next] is ' ' or '\t')
            {
                next++;
            }

            var before = builder.Length == 0 ? ' ' : builder[builder.Length - 1];
            var after = next < content.Length ? content[next] : ' ';
            if (after is ',' or ';' or ')' or ']' or '}' or '.' && builder.ToString().Trim().Length > 0)
            {
                TrimTrailingSpace(builder);
                before = builder[builder.Length - 1];
            }

            var joinsTokens = (IsWordChar(before) && IsWordChar(after)) || (IsOperatorChar(before) && IsOperatorChar(after));
            if (char.IsWhiteSpace(before) || !joinsTokens)
            {
                position = next;
            }
            else if (next == position)
            {
                builder.Append(' ');
            }
        }

        builder.Append(content, position, content.Length - position);
        return builder.ToString().TrimEnd();
    }

    private static void TrimTrailingSpace(StringBuilder builder)
    {
        while (builder.Length > 0 && builder[builder.Length - 1] is ' ' or '\t')
        {
            builder.Length--;
        }
    }

    private static bool IsWordChar(char character) => char.IsLetterOrDigit(character) || character is '_' or '@';

    private static bool IsOperatorChar(char character) => "+-*/%&|^!=<>?:~".IndexOf(character) >= 0;

    private sealed class KeptLine(string content, string lineBreak, bool isBlank)
    {
        public string Content { get; } = content;

        public string LineBreak { get; } = lineBreak;

        public bool IsBlank { get; } = isBlank;
    }
}
