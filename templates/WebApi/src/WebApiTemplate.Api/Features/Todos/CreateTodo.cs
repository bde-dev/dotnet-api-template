#if postgres
using System.Security.Cryptography;
using System.Text.Json;
#endif
using BdeDev.Api;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
#if postgres
using Microsoft.EntityFrameworkCore;
#endif
#if wolverine
using Wolverine.EntityFrameworkCore;
#endif

namespace WebApiTemplate.Api.Features.Todos;

public sealed class CreateTodo : IEndpoint
{
    public sealed record Request(string Title);

    public sealed record Response(Guid Id, string Title, bool IsComplete);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Title).NotEmpty().MaximumLength(200);
        }
    }

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("", Handle)
            .WithName("CreateTodo")
            .WithSummary("Create a todo")
            .AddEndpointFilter<ValidationFilter<Request>>();

#if postgres
    private static async Task<Results<CreatedAtRoute<Response>, Ok<Response>, ProblemHttpResult>> Handle(
#if wolverine
        Request request, IDbContextOutbox<AppDbContext> outbox, HttpContext http, CancellationToken cancellationToken)
    {
        var context = outbox.DbContext;
#else
        Request request, AppDbContext context, HttpContext http, CancellationToken cancellationToken)
    {
#endif
        var key = http.Request.Headers["Idempotency-Key"].FirstOrDefault();
        var todo = new Todo(Guid.CreateVersion7(), request.Title, IsComplete: false);

        if (key is null)
        {
            context.Todos.Add(todo);
#if wolverine
            await outbox.PublishAsync(new TodoCreated(todo.Id, todo.Title));
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
#else
            await context.SaveChangesAsync(cancellationToken);
#endif
            return Created(todo);
        }

        if (key.Length > IdempotencyKey.MaxLength)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: $"Idempotency-Key is longer than {IdempotencyKey.MaxLength} characters.");
        }

        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        context.Todos.Add(todo);
        await context.SaveChangesAsync(cancellationToken);
#if wolverine
        await outbox.PublishAsync(new TodoCreated(todo.Id, todo.Title));
#endif
        var claimed = await context.Database.ExecuteSqlAsync(
            $"INSERT INTO idempotency_keys (key, request_hash, todo_id, created_at) VALUES ({key}, {hash}, {todo.Id}, {DateTimeOffset.UtcNow}) ON CONFLICT (key) DO NOTHING",
            cancellationToken);

        if (claimed == 1)
        {
            await transaction.CommitAsync(cancellationToken);
#if wolverine
            await outbox.FlushOutgoingMessagesAsync();
#endif
            return Created(todo);
        }

        await transaction.RollbackAsync(cancellationToken);
        var existing = await context.IdempotencyKeys.AsNoTracking().SingleAsync(k => k.Key == key, cancellationToken);
        return string.Equals(existing.RequestHash, hash, StringComparison.Ordinal)
            ? TypedResults.Ok(new Response(existing.TodoId, request.Title, IsComplete: false))
            : TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Idempotency-Key was already used with a different request body.");
    }

    private static CreatedAtRoute<Response> Created(Todo todo) =>
        TypedResults.CreatedAtRoute(new Response(todo.Id, todo.Title, todo.IsComplete), "GetTodo", new { id = todo.Id });
#else
    private static CreatedAtRoute<Response> Handle(Request request, TodoStore store)
    {
        var todo = store.Add(request.Title);
        var response = new Response(todo.Id, todo.Title, todo.IsComplete);
        return TypedResults.CreatedAtRoute(response, "GetTodo", new { id = todo.Id });
    }
#endif
}
