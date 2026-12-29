using System.Security.Claims;

namespace WebApiTemplate.Api.Auth;

public sealed record CurrentUser(string Subject)
{
    public static ValueTask<CurrentUser?> BindAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var subject = context.User.FindFirstValue("sub")
            ?? throw new InvalidOperationException("The bearer token carries no sub claim.");
        return ValueTask.FromResult<CurrentUser?>(new CurrentUser(subject));
    }
}
