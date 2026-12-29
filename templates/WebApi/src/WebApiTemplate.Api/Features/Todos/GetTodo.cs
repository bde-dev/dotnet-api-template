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
#if postgres
    public static string CacheKey(Guid id) => $"todo:{id}";
#else
    public static string CacheKey(TodoStore store, Guid id)
    {
        ArgumentNullException.ThrowIfNull(store);
        return $"todo:{store.Id}:{id}";
    }
#endif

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
#if postgres
        var key = CacheKey(id);
#else
        var key = CacheKey(source, id);
#endif
        var todo = await cache.GetOrCreateAsync(
            key,
            (key, id, cache, source),
            static (state, entry, token) => FillAsync(state.key, state.id, state.cache, state.source, entry, token),
            cancellationToken: cancellationToken);
        return todo is null ? TypedResults.NotFound() : TypedResults.Ok(todo);
    }

    private static async ValueTask<Response?> FillAsync(
        string key,
        Guid id,
        HybridCache cache,
#if postgres
        AppDbContext source,
#else
        TodoStore source,
#endif
        HybridCacheEntryContext entry,
        CancellationToken cancellationToken)
    {
        entry.Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite;
        if (await LoadAsync(id, source, cancellationToken) is not { } stored)
        {
            return null;
        }

        Response? reread = null;
        try
        {
            await cache.SetAsync(key, stored, cancellationToken: cancellationToken);
            reread = await LoadAsync(id, source, cancellationToken);
            return reread;
        }
        finally
        {
            if (reread != stored)
            {
                await cache.RemoveAsync(key, CancellationToken.None);
            }
        }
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
