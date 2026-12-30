using System.Text.RegularExpressions;
using NetCord;

namespace BdeDev.Discord.Interactions;

internal sealed partial class Redactor
{
    private const string Placeholder = "REDACTED";
    private const string LeftOut = $"[message left out: allow this exception type with {nameof(DiscordBotModules.AllowExceptionMessages)}<TException>() in {nameof(DiscordBotExtensions.AddDiscordBot)} to record it]";
    private const int MatchTimeoutMilliseconds = 1000;

    private readonly IReadOnlyList<string> _tokens;
    private readonly AllowedExceptionMessages _allowed;

    public Redactor(string? botToken, AllowedExceptionMessages allowed)
        : this(string.IsNullOrEmpty(botToken) ? [] : [botToken], allowed)
    {
    }

    private Redactor(IReadOnlyList<string> tokens, AllowedExceptionMessages allowed)
    {
        _tokens = tokens;
        _allowed = allowed;
    }

    public Redactor For(Interaction interaction) => new([.. _tokens, interaction.Token], _allowed);

    public string RedactTokens(string text) =>
        _tokens.Aggregate(
            InteractionTokenInAddress().Replace(text, $"/${{resource}}/${{id}}/{Placeholder}"),
            (redacted, token) => redacted.Replace(token, Placeholder, StringComparison.Ordinal));

    public string MessageOf(Exception exception)
    {
        if (!_allowed.Includes(exception))
        {
            return LeftOut;
        }

        try
        {
            return RedactTokens(exception.Message);
        }
        catch (Exception)
        {
            return LeftOut;
        }
    }

    [GeneratedRegex("""/(?<resource>interactions|webhooks)/(?<id>[0-9]+)/[^/?#\s'"]+""", RegexOptions.ExplicitCapture, MatchTimeoutMilliseconds)]
    private static partial Regex InteractionTokenInAddress();
}
