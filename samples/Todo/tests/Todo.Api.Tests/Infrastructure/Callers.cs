using System.Security.Claims;
using BdeDev.Testing.Jwt;

namespace Todo.Api.Tests.Infrastructure;

public static class Callers
{
    public static HttpClient As(this ApiFixture fixture, string subject, string? displayName = null)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var claims = displayName is null ? [] : new[] { new Claim("name", displayName) };
        return fixture.CreateClient().UseBearer(fixture.Jwt.CreateToken(subject, claims));
    }
}
