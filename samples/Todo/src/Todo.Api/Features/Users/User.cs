namespace Todo.Api.Features.Users;

public sealed record User(Guid Id, string Subject, string DisplayName, DateTimeOffset CreatedAt)
{
    public const int DisplayNameMaxLength = 256;
}
