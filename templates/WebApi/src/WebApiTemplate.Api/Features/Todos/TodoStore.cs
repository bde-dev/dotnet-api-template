using System.Collections.Concurrent;

namespace WebApiTemplate.Api.Features.Todos;

public sealed class TodoStore
{
    private readonly ConcurrentDictionary<Guid, Todo> _todos = new();

    public Guid Id { get; } = Guid.CreateVersion7();

    public Todo Add(string title)
    {
        var todo = new Todo(Guid.CreateVersion7(), title, IsComplete: false);
        _todos[todo.Id] = todo;
        return todo;
    }

    public Todo? Get(Guid id) => _todos.GetValueOrDefault(id);

    public IReadOnlyCollection<Todo> List() => [.. _todos.Values.OrderBy(t => t.Id)];

    public bool CompleteIfExists(Guid id)
    {
        while (true)
        {
            if (!_todos.TryGetValue(id, out var current))
            {
                return false;
            }

            if (current.IsComplete || _todos.TryUpdate(id, current with { IsComplete = true }, current))
            {
                return true;
            }
        }
    }
}
