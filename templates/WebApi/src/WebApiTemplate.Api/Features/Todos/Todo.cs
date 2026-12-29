namespace WebApiTemplate.Api.Features.Todos;

public sealed record Todo(Guid Id, string Title, bool IsComplete);
