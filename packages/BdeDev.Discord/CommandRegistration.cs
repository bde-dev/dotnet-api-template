namespace BdeDev.Discord;

/// <summary>Where a starting bot registers the commands it declares.</summary>
public enum CommandRegistration
{
    /// <summary>In the one guild <see cref="DiscordBotOptions.GuildId"/> names.</summary>
    Guild,

    /// <summary>In every guild the application is installed in, replacing its global commands.</summary>
    Global,

    /// <summary>Nowhere: the bot starts without a registration call.</summary>
    Off,
}
