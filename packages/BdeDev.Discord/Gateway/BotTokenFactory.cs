using NetCord;
using NetCord.Hosting;

namespace BdeDev.Discord.Gateway;

internal sealed class BotTokenFactory : ITokenFactory
{
    public IToken CreateToken(string token)
    {
        if (!token.All(IsSafeInAHeader))
        {
            return MalformedToken.Instance;
        }

        try
        {
            return new BotToken(token);
        }
        catch (ArgumentException)
        {
            return MalformedToken.Instance;
        }
    }

    private static bool IsSafeInAHeader(char character) => character is > ' ' and <= '~';
}
