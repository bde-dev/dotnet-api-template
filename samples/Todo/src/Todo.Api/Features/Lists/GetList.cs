using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace Todo.Api.Features.Lists;

public sealed class GetList : IEndpoint
{
    public sealed record Item(Guid Id, string Title, bool IsComplete);

    public sealed record Response(Guid Id, string Title, DateTimeOffset CreatedAt, IReadOnlyCollection<Item> Items);

    public static string CacheKey(Guid ownerId, Guid listId) => $"list:{ownerId}:{listId}";

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("{id:guid}", Handle)
            .WithName("GetList")
            .WithSummary("Get one of the caller's lists with its items");

    private static async Task<Results<Ok<Response>, NotFound>> Handle(
        Guid id, CurrentUser user, HybridCache cache, AppDbContext context, CancellationToken cancellationToken)
    {
        var key = CacheKey(user.Id, id);
        var list = await cache.GetOrCreateAsync(
            key,
            (id, context),
            static (state, token) => LoadAsync(state.id, state.context, token),
            cancellationToken: cancellationToken);
        if (list is null)
        {
            await cache.RemoveAsync(key, cancellationToken);
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(list);
    }

    private static async ValueTask<Response?> LoadAsync(Guid id, AppDbContext context, CancellationToken cancellationToken)
    {
        var list = await context.TodoLists.AsNoTracking()
            .SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (list is null)
        {
            return null;
        }

        IReadOnlyCollection<Item> items = await context.TodoItems.AsNoTracking()
            .Where(i => i.ListId == id)
            .OrderBy(i => i.Id)
            .Select(i => new Item(i.Id, i.Title, i.IsComplete))
            .ToListAsync(cancellationToken);
        return new Response(list.Id, list.Title, list.CreatedAt, items);
    }
}
