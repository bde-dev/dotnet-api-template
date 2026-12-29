namespace Todo.Api.Features.Lists;

public sealed record TodoList(Guid Id, Guid OwnerId, string Title, DateTimeOffset CreatedAt) : IOwnedByCaller;
