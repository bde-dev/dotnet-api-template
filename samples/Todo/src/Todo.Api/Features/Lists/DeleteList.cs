using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace Todo.Api.Features.Lists;

public sealed class DeleteList : IEndpoint
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapDelete("{id:guid}", Handle)
            .WithName("DeleteList")
            .WithSummary("Delete one of the caller's lists and its items");

    private static async Task<Results<NoContent, NotFound>> Handle(
        Guid id, CurrentUser user, HybridCache cache, AppDbContext context, CancellationToken cancellationToken)
    {
        var deleted = await context.TodoLists
            .Where(l => l.Id == id)
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted != 1)
        {
            return TypedResults.NotFound();
        }

        await cache.RemoveAsync(GetList.CacheKey(user.Id, id), cancellationToken);
        return TypedResults.NoContent();
    }
}
