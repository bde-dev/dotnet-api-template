using Microsoft.IdentityModel.Tokens;

namespace BdeDev.Auth;

internal sealed class SubjectRequiringTokenHandler(TokenHandler inner) : TokenHandler
{
    public override SecurityToken ReadToken(string token) => inner.ReadToken(token);

    public override async Task<TokenValidationResult> ValidateTokenAsync(string token, TokenValidationParameters validationParameters) =>
        RefuseWithoutASubject(await inner.ValidateTokenAsync(token, validationParameters));

    public override async Task<TokenValidationResult> ValidateTokenAsync(SecurityToken token, TokenValidationParameters validationParameters) =>
        RefuseWithoutASubject(await inner.ValidateTokenAsync(token, validationParameters));

    private static TokenValidationResult RefuseWithoutASubject(TokenValidationResult result) =>
        result.IsValid && string.IsNullOrWhiteSpace(result.ClaimsIdentity.FindFirst("sub")?.Value)
            ? new TokenValidationResult { IsValid = false, Exception = new SecurityTokenValidationException("The token carries no sub claim.") }
            : result;
}
