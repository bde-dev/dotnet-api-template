using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BdeDev.Testing.Jwt;

/// <summary>
/// Mints bearer tokens for tests, signed with a key generated per instance. Pass the
/// instance to <see cref="TestJwtExtensions.UseTestJwt"/> and the app under test
/// trusts exactly this issuer; a token from any other instance is a stranger's token.
/// </summary>
public sealed class TestJwtIssuer
{
    public string Issuer { get; init; } = "bdedev-test";

    public string Audience { get; init; } = "bdedev-test-api";

    public SymmetricSecurityKey Key { get; } = new(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// A token for <paramref name="subject"/> (the <c>sub</c> claim) with any extra
    /// <paramref name="claims"/>, valid from now for <paramref name="lifetime"/>
    /// (five minutes by default; negative values mint an already-expired token).
    /// </summary>
    public string CreateToken(string subject, IEnumerable<Claim>? claims = null, TimeSpan? lifetime = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity([new Claim("sub", subject), .. claims ?? []]),
            IssuedAt = now,
            NotBefore = now,
            Expires = now + (lifetime ?? TimeSpan.FromMinutes(5)),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
