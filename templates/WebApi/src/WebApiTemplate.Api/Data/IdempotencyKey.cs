namespace WebApiTemplate.Api.Data;

public sealed record IdempotencyKey(string Key, string RequestHash, Guid TodoId, DateTimeOffset CreatedAt)
{
    public const int MaxLength = 128;
}
