using System.Security.Cryptography;
using System.Text.Json;
using BdeDev.Api;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Todo.Api.Features.Lists;

public sealed class CreateList : IEndpoint
{
    public sealed record Request(string Title);

    public sealed record Response(Guid Id, string Title, DateTimeOffset CreatedAt);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Title).NotEmpty().MaximumLength(200);
        }
    }

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("", Handle)
            .WithName("CreateList")
            .WithSummary("Create a list owned by the caller")
            .AddEndpointFilter<ValidationFilter<Request>>();

    private static async Task<Results<CreatedAtRoute<Response>, Ok<Response>, ProblemHttpResult>> Handle(
        Request request, CurrentUser user, AppDbContext context, HttpContext http, CancellationToken cancellationToken)
    {
        var key = http.Request.Headers["Idempotency-Key"].FirstOrDefault();
        var list = new TodoList(Guid.CreateVersion7(), user.Id, request.Title, NowAsTheDatabaseKeepsIt());

        if (key is null)
        {
            context.TodoLists.Add(list);
            await context.SaveChangesAsync(cancellationToken);
            return Created(list);
        }

        if (key.Length > IdempotencyKey.MaxLength)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: $"Idempotency-Key is longer than {IdempotencyKey.MaxLength} characters.");
        }

        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        context.TodoLists.Add(list);
        await context.SaveChangesAsync(cancellationToken);
        var claimed = await context.Database.ExecuteSqlAsync(
            $"INSERT INTO idempotency_keys (key, request_hash, list_id, created_at) VALUES ({key}, {hash}, {list.Id}, {list.CreatedAt}) ON CONFLICT (key) DO NOTHING",
            cancellationToken);

        if (claimed == 1)
        {
            await transaction.CommitAsync(cancellationToken);
            return Created(list);
        }

        await transaction.RollbackAsync(cancellationToken);
        var existing = await context.IdempotencyKeys.AsNoTracking().SingleAsync(k => k.Key == key, cancellationToken);
        var callersReplay = string.Equals(existing.RequestHash, hash, StringComparison.Ordinal)
            && await context.TodoLists.AnyAsync(l => l.Id == existing.ListId, cancellationToken);
        return callersReplay
            ? TypedResults.Ok(new Response(existing.ListId, request.Title, existing.CreatedAt))
            : TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Idempotency-Key was already used for a different request.");
    }

    private static DateTimeOffset NowAsTheDatabaseKeepsIt()
    {
        var now = DateTimeOffset.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    private static CreatedAtRoute<Response> Created(TodoList list) =>
        TypedResults.CreatedAtRoute(new Response(list.Id, list.Title, list.CreatedAt), "GetList", new { id = list.Id });
}
