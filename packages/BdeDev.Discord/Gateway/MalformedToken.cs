using NetCord;

namespace BdeDev.Discord.Gateway;

internal sealed class MalformedToken : IEntityToken
{
    private MalformedToken()
    {
    }

    public static MalformedToken Instance { get; } = new();

    public string RawToken => "malformed";

    public string HttpHeaderValue => $"Bot {RawToken}";

    public ulong Id => 0;

    public DateTimeOffset CreatedAt => Snowflake.Timestamp(Id);
}
