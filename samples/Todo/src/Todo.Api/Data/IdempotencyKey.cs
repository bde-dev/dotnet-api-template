namespace Todo.Api.Data;

public sealed record IdempotencyKey(string Key, string RequestHash, Guid ListId, DateTimeOffset CreatedAt);
