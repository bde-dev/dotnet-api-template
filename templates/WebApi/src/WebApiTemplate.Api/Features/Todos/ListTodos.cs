using Microsoft.AspNetCore.Http.HttpResults;
#if postgres
using Microsoft.EntityFrameworkCore;
#endif

namespace WebApiTemplate.Api.Features.Todos;

public sealed class ListTodos : IEndpoint
{
    public sealed record Response(Guid Id, string Title, bool IsComplete);

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("", Handle)
            .WithName("ListTodos")
            .WithSummary("List all todos");

#if postgres
    private static async Task<Ok<IReadOnlyCollection<Response>>> Handle(AppDbContext context, CancellationToken cancellationToken)
    {
        IReadOnlyCollection<Response> todos = await context.Todos.AsNoTracking()
            .OrderBy(t => t.Id)
            .Select(t => new Response(t.Id, t.Title, t.IsComplete))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(todos);
    }
#else
    private static Ok<IReadOnlyCollection<Response>> Handle(TodoStore store)
    {
        IReadOnlyCollection<Response> todos =
            [.. store.List().Select(t => new Response(t.Id, t.Title, t.IsComplete))];
        return TypedResults.Ok(todos);
    }
#endif
}
