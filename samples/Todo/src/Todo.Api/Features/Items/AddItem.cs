using BdeDev.Api;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace Todo.Api.Features.Items;

public sealed class AddItem : IEndpoint
{
    public sealed record Request(string Title);

    public sealed record Response(Guid Id, Guid ListId, string Title, bool IsComplete);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Title).NotEmpty().MaximumLength(200);
        }
    }

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("{listId:guid}/items", Handle)
            .WithName("AddItem")
            .WithSummary("Add an item to one of the caller's lists")
            .AddEndpointFilter<ValidationFilter<Request>>();

    private static async Task<Results<CreatedAtRoute<Response>, NotFound>> Handle(
        Guid listId, Request request, CurrentUser user, HybridCache cache, AppDbContext context, CancellationToken cancellationToken)
    {
        var owned = await context.TodoLists.AnyAsync(l => l.Id == listId, cancellationToken);
        if (!owned)
        {
            return TypedResults.NotFound();
        }

        var item = new TodoItem(Guid.CreateVersion7(), listId, request.Title, IsComplete: false, DateTimeOffset.UtcNow);
        context.TodoItems.Add(item);
        await context.SaveChangesAsync(cancellationToken);
        await cache.RemoveAsync(GetList.CacheKey(user.Id, listId), cancellationToken);
        var response = new Response(item.Id, item.ListId, item.Title, item.IsComplete);
        return TypedResults.CreatedAtRoute(response, "GetList", new { id = listId });
    }
}
