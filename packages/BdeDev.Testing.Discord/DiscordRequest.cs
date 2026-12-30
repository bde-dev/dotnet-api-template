namespace BdeDev.Testing.Discord;

/// <summary>A request the bot sent to Discord's REST API.</summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="Path">The path without the API version, such as <c>/channels/1/messages</c>.</param>
/// <param name="Body">The body as sent; Discord's JSON escapes some characters, so read words from <see cref="Text"/>.</param>
public sealed record DiscordRequest(string Method, string Path, string Body)
{
    /// <summary>Every word a person would read in the message, in order, one line for each part; empty for a request that shows nothing, such as a deferral.</summary>
    public string Text => string.Join('\n', MessageBody.Texts(Body));

    /// <summary>The buttons, menus, inputs and modal the request shows, in order.</summary>
    public IReadOnlyList<DiscordComponent> Components => [.. MessageBody.Components(Body)];
}
