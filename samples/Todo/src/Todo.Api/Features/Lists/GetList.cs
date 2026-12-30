using System.Text.Json;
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
            (key, id, cache, context),
            static (state, entry, token) => FillAsync(state.key, state.id, state.cache, state.context, entry, token),
            cancellationToken: cancellationToken);
        return list is null ? TypedResults.NotFound() : TypedResults.Ok(list);
    }

    private static async ValueTask<Response?> FillAsync(
        string key, Guid id, HybridCache cache, AppDbContext context, HybridCacheEntryContext entry, CancellationToken cancellationToken)
    {
        entry.Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite;
        if (await LoadAsync(id, context, cancellationToken) is not { } stored)
        {
            return null;
        }

        Response? reread = null;
        try
        {
            await cache.SetAsync(key, stored, cancellationToken: cancellationToken);
            reread = await LoadAsync(id, context, cancellationToken);
            return reread;
        }
        finally
        {
            if (!SameContent(stored, reread))
            {
                await cache.RemoveAsync(key, CancellationToken.None);
            }
        }
    }

    private static bool SameContent(Response stored, Response? reread) =>
        string.Equals(JsonSerializer.Serialize(stored), JsonSerializer.Serialize(reread), StringComparison.Ordinal);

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
