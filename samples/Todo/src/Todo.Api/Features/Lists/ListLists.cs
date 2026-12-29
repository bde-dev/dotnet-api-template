using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Todo.Api.Features.Lists;

public sealed class ListLists : IEndpoint
{
    public sealed record Response(Guid Id, string Title, DateTimeOffset CreatedAt);

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("", Handle)
            .WithName("ListLists")
            .WithSummary("The caller's lists");

    private static async Task<Ok<IReadOnlyCollection<Response>>> Handle(
        CurrentUser user, AppDbContext context, CancellationToken cancellationToken)
    {
        IReadOnlyCollection<Response> lists = await context.TodoLists.AsNoTracking()
            .OrderBy(l => l.Id)
            .Select(l => new Response(l.Id, l.Title, l.CreatedAt))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(lists);
    }
}
