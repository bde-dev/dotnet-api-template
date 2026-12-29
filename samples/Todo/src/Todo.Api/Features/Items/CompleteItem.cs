using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Wolverine.EntityFrameworkCore;

namespace Todo.Api.Features.Items;

public sealed class CompleteItem : IEndpoint
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPut("{listId:guid}/items/{id:guid}/complete", Handle)
            .WithName("CompleteItem")
            .WithSummary("Mark an item in one of the caller's lists complete (idempotent)");

    private static async Task<Results<NoContent, NotFound>> Handle(
        Guid listId, Guid id, CurrentUser user, HybridCache cache, IDbContextOutbox<AppDbContext> outbox, CancellationToken cancellationToken)
    {
        var context = outbox.DbContext;
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var affected = await context.TodoItems
            .Where(i => i.Id == id && i.ListId == listId)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.IsComplete, valueExpression: true), cancellationToken);
        if (affected != 1)
        {
            await transaction.RollbackAsync(cancellationToken);
            return TypedResults.NotFound();
        }

        await outbox.PublishAsync(new ItemCompleted(listId, id));
        await transaction.CommitAsync(cancellationToken);
        await outbox.FlushOutgoingMessagesAsync();
        await cache.RemoveAsync(GetList.CacheKey(user.Id, listId), cancellationToken);
        return TypedResults.NoContent();
    }
}
