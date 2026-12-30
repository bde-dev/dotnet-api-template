namespace BdeDev.Discord;

/// <summary>The bot's settings, read from <see cref="Section"/> and validated at start.</summary>
public sealed class DiscordBotOptions
{
    /// <summary>The configuration section that holds the settings.</summary>
    public const string Section = "Discord";

    /// <summary>The configuration key of the bot's token.</summary>
    public const string TokenKey = $"{Section}:{nameof(Token)}";

    /// <summary>The configuration key of the guild the commands are registered in.</summary>
    public const string GuildIdKey = $"{Section}:{nameof(GuildId)}";

    /// <summary>The configuration key of the registration scope.</summary>
    public const string RegistrationKey = $"{Section}:{nameof(Registration)}";

    /// <summary>The bot's token; the app refuses to start without one.</summary>
    public string Token { get; set; } = "";

    /// <summary>The guild the commands are registered in; required while <see cref="Registration"/> is <see cref="CommandRegistration.Guild"/>.</summary>
    public ulong? GuildId { get; set; }

    /// <summary>Where the bot registers its commands when it starts.</summary>
    public CommandRegistration Registration { get; set; } = CommandRegistration.Guild;
}
