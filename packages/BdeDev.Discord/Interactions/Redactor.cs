using System.Text.RegularExpressions;
using NetCord;

namespace BdeDev.Discord.Interactions;

internal sealed partial class Redactor
{
    private const string Placeholder = "REDACTED";
    private const int ShortestTextReplacedInsideWords = 4;
    private const int MatchTimeoutMilliseconds = 1000;

    private readonly IReadOnlyList<string> _tokens;
    private readonly IReadOnlyList<string> _personal;

    public Redactor(string? botToken)
        : this(string.IsNullOrEmpty(botToken) ? [] : [botToken], [])
    {
    }

    private Redactor(IReadOnlyList<string> tokens, IReadOnlyList<string> personal)
    {
        _tokens = tokens;
        _personal = personal;
    }

    public Redactor For(Interaction interaction, char? customIdSeparator) =>
        new([.. _tokens, interaction.Token], PersonalText.In(interaction, customIdSeparator));

    public string RedactTokens(string text) =>
        _tokens.Aggregate(
            InteractionTokenInAddress().Replace(text, $"/${{resource}}/${{id}}/{Placeholder}"),
            (redacted, token) => redacted.Replace(token, Placeholder, StringComparison.Ordinal));

    public string Redact(string text) => _personal.Aggregate(RedactTokens(text), WithoutPersonalText);

    private static string WithoutPersonalText(string text, string personal) =>
        personal.Length >= ShortestTextReplacedInsideWords
            ? text.Replace(personal, Placeholder, StringComparison.OrdinalIgnoreCase)
            : Regex.Replace(
                text,
                $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(personal)}(?![\p{{L}}\p{{N}}])",
                Placeholder,
                RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
                TimeSpan.FromMilliseconds(MatchTimeoutMilliseconds));

    [GeneratedRegex("""/(?<resource>interactions|webhooks)/(?<id>[0-9]+)/[^/?#\s'"]+""", RegexOptions.ExplicitCapture, MatchTimeoutMilliseconds)]
    private static partial Regex InteractionTokenInAddress();
}
