namespace Todo.Api.Features.Items;

public sealed record TodoItem(Guid Id, Guid ListId, string Title, bool IsComplete, DateTimeOffset CreatedAt) : IOwnedThrough<TodoList>;
