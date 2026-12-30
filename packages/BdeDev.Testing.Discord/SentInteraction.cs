namespace BdeDev.Testing.Discord;

/// <summary>An interaction <see cref="FakeDiscord"/> sent to the bot.</summary>
/// <param name="Id">The interaction's id.</param>
/// <param name="Token">The token the bot answers with.</param>
public sealed record SentInteraction(ulong Id, string Token)
{
    /// <summary>The path of the bot's first answer.</summary>
    public string CallbackPath => $"/interactions/{Id}/{Token}/callback";

    /// <summary>The path every later answer starts with: an edit of the first, or a follow-up message.</summary>
    public string FollowUpPath => $"/webhooks/{FakeDiscord.ApplicationId}/{Token}";

    internal bool IsAnsweredAt(string path) =>
        string.Equals(path, CallbackPath, StringComparison.Ordinal)
        || string.Equals(path, FollowUpPath, StringComparison.Ordinal)
        || path.StartsWith($"{FollowUpPath}/", StringComparison.Ordinal);
}
