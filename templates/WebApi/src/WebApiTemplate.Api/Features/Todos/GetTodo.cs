using Microsoft.AspNetCore.Http.HttpResults;
#if postgres
using Microsoft.EntityFrameworkCore;
#endif
#if caching
using Microsoft.Extensions.Caching.Hybrid;
#endif

namespace WebApiTemplate.Api.Features.Todos;

public sealed class GetTodo : IEndpoint
{
    public sealed record Response(Guid Id, string Title, bool IsComplete);

#if caching
    public static string CacheKey(Guid id) => $"todo:{id}";

#endif
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("{id:guid}", Handle)
            .WithName("GetTodo")
            .WithSummary("Get a todo by id");

#if caching
    private static async Task<Results<Ok<Response>, NotFound>> Handle(
        Guid id,
        HybridCache cache,
#if postgres
        AppDbContext source,
#else
        TodoStore source,
#endif
        CancellationToken cancellationToken)
    {
        var key = CacheKey(id);
        var todo = await cache.GetOrCreateAsync(
            key,
            (id, source),
            static (state, token) => LoadAsync(state.id, state.source, token),
            cancellationToken: cancellationToken);
        if (todo is null)
        {
            await cache.RemoveAsync(key, cancellationToken);
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(todo);
    }
#else
    private static async Task<Results<Ok<Response>, NotFound>> Handle(
        Guid id,
#if postgres
        AppDbContext source,
#else
        TodoStore source,
#endif
        CancellationToken cancellationToken) =>
        await LoadAsync(id, source, cancellationToken) is { } todo
            ? TypedResults.Ok(todo)
            : TypedResults.NotFound();
#endif

#if postgres
    private static async ValueTask<Response?> LoadAsync(Guid id, AppDbContext context, CancellationToken cancellationToken) =>
        await context.Todos.AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new Response(t.Id, t.Title, t.IsComplete))
            .SingleOrDefaultAsync(cancellationToken);
#else
    private static ValueTask<Response?> LoadAsync(Guid id, TodoStore store, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(store.Get(id) is { } todo ? new Response(todo.Id, todo.Title, todo.IsComplete) : null);
    }
#endif
}
