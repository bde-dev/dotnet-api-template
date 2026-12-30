namespace BdeDev.Templates.Tests.Infrastructure;

internal static class RequiredSettings
{
    public const string UnreachableDatabase = "127.0.0.1:1";

    private const string DatabaseKey = "ConnectionStrings:Database";
    private const string DatabaseError = "ConnectionStrings:Database is required";
    private const string Database = "Host=127.0.0.1;Port=1;Database=app;Username=app;Password=app";

    public static RequiredSetting[] WebApiWithoutMessaging { get; } =
    [
        new("BdeDev.Auth", "Authentication:Schemes:Bearer:Authority", "https://issuer.example", "Authentication:Schemes:Bearer needs an Authority"),
        new("BdeDev.Auth", "Authentication:Schemes:Bearer:ValidAudience", "stamp-api", "Authentication:Schemes:Bearer needs a ValidAudience"),
        new("BdeDev.Data.Postgres", DatabaseKey, Database, DatabaseError),
        new("BdeDev.Caching.Valkey", "ConnectionStrings:Cache", "127.0.0.1:1", "ConnectionStrings:Cache is required"),
    ];

    public static RequiredSetting[] Messaging { get; } =
    [
        new("BdeDev.Messaging", DatabaseKey, Database, DatabaseError),
    ];

    public static RequiredSetting[] DiscordBot { get; } =
    [
        new("BdeDev.Discord", "Discord:Token", "not-a-token", "Discord:Token is not set"),
        new("BdeDev.Discord", "Discord:GuildId", "123456789012345678", "Discord:GuildId is not set"),
    ];

    public static string[] PackagesWhoseEverySettingHasADefault { get; } = ["BdeDev.Api", "BdeDev.Observability"];

    public static string[] KnownPackages { get; } =
    [
        .. new[] { WebApiWithoutMessaging, Messaging, DiscordBot }
            .SelectMany(settings => settings)
            .Select(setting => setting.Package)
            .Concat(PackagesWhoseEverySettingHasADefault)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];
}
