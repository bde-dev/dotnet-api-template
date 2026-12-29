using Microsoft.AspNetCore.Http.HttpResults;
#if postgres
using Microsoft.EntityFrameworkCore;
#endif
#if caching
using Microsoft.Extensions.Caching.Hybrid;
#endif

namespace WebApiTemplate.Api.Features.Todos;

public sealed class CompleteTodo : IEndpoint
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPut("{id:guid}/complete", Handle)
            .WithName("CompleteTodo")
            .WithSummary("Mark a todo complete (idempotent)");

#if caching
    private static async Task<Results<NoContent, NotFound>> Handle(
        Guid id,
        HybridCache cache,
#if postgres
        AppDbContext source,
#else
        TodoStore source,
#endif
        CancellationToken cancellationToken)
    {
        if (!await CompleteAsync(id, source, cancellationToken))
        {
            return TypedResults.NotFound();
        }

#if postgres
        await cache.RemoveAsync(GetTodo.CacheKey(id), cancellationToken);
#else
        await cache.RemoveAsync(GetTodo.CacheKey(source, id), cancellationToken);
#endif
        return TypedResults.NoContent();
    }
#else
    private static async Task<Results<NoContent, NotFound>> Handle(
        Guid id,
#if postgres
        AppDbContext source,
#else
        TodoStore source,
#endif
        CancellationToken cancellationToken) =>
        await CompleteAsync(id, source, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();
#endif

#if postgres
    private static async ValueTask<bool> CompleteAsync(Guid id, AppDbContext context, CancellationToken cancellationToken)
    {
        var affected = await context.Todos
            .Where(t => t.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.IsComplete, valueExpression: true), cancellationToken);
        return affected == 1;
    }
#else
    private static ValueTask<bool> CompleteAsync(Guid id, TodoStore store, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(store.CompleteIfExists(id));
    }
#endif
}
