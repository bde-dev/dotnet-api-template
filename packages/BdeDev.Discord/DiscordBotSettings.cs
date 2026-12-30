using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace BdeDev.Discord;

internal static class DiscordBotSettings
{
    public const ulong UnreadableGuildId = 0;
    public const CommandRegistration UnreadableRegistration = (CommandRegistration)(-1);

    public static void ReadInto(DiscordBotOptions options, IConfiguration configuration)
    {
        options.Token = configuration[DiscordBotOptions.TokenKey] ?? options.Token;
        if (configuration[DiscordBotOptions.GuildIdKey]?.Trim() is { Length: > 0 } guildId)
        {
            options.GuildId = ulong.TryParse(guildId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : UnreadableGuildId;
        }

        if (configuration[DiscordBotOptions.RegistrationKey]?.Trim() is { Length: > 0 } registration)
        {
            options.Registration = Enum.GetValues<CommandRegistration>()
                .Where(scope => string.Equals(scope.ToString(), registration, StringComparison.OrdinalIgnoreCase))
                .DefaultIfEmpty(UnreadableRegistration)
                .First();
        }
    }
}
