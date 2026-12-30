namespace BdeDev.Templates.Tests.Infrastructure;

internal sealed record StampedTemplate(string ShortName, string Folder, string AppProjectSuffix, string ComposeService)
{
    public static StampedTemplate WebApi { get; } = new("bde-webapi", "WebApi", AppProjectSuffix: ".Api", ComposeService: "api");

    public static StampedTemplate DiscordBot { get; } = new("bde-discordbot", "DiscordBot", AppProjectSuffix: "", ComposeService: "bot");

    public string Source => Path.Combine(WellKnownPaths.RepositoryRoot, "templates", Folder);
}
