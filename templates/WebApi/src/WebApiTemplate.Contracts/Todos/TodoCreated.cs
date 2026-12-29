using Wolverine.Attributes;

namespace WebApiTemplate.Contracts.Todos;

[MessageIdentity("todos.todo-created")]
public sealed record TodoCreated(Guid Id, string Title);
