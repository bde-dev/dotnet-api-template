namespace BdeDev.Testing.Discord;

/// <summary>A part of a message or modal that a person can act on: a button, a select menu, a text input or the modal itself.</summary>
/// <param name="CustomId">The id to send back through <see cref="FakeDiscord"/> when a person uses it.</param>
/// <param name="Label">The label, placeholder or title a person reads on it; empty when it has none.</param>
/// <param name="Disabled">Whether Discord would refuse a press.</param>
public sealed record DiscordComponent(string CustomId, string Label, bool Disabled);
