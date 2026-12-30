---
name: add-endpoint
description: Add an HTTP endpoint to this API as a vertical slice, end to end, from the endpoint class through registration to its tests. Use when asked to add, create or expose an endpoint, route or feature.
---

# Add an endpoint

A slice is one endpoint class in `src/Todo.Api/Features/<Area>/`, one line in the route table, and a test class. The existing slices are the reference: `src/Todo.Api/Features/Lists/CreateList.cs` for a write, `src/Todo.Api/Features/Lists/GetList.cs` for a read. Read `AGENTS.md` first for the conventions; this page is the recipe.

Names below in angle brackets are yours to choose: `<Area>` is the plural noun of the folder (`Projects`), `<Verb><Noun>` is the class (`CreateProject`).

## Create the endpoint class

Create `src/Todo.Api/Features/<Area>/<Verb><Noun>.cs`. The class nests its own records and validator, maps itself, and keeps the handler private:

```csharp
using BdeDev.Api;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Todo.Api.Features.<Area>;

public sealed class <Verb><Noun> : IEndpoint
{
    public sealed record Request(string Name);

    public sealed record Response(Guid Id, string Name);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        }
    }

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("", Handle)
            .WithName("<Verb><Noun>")
            .WithSummary("<one line for the OpenAPI document>")
            .AddEndpointFilter<ValidationFilter<Request>>();

    private static async Task<Created<Response>> Handle(Request request, AppDbContext context, CancellationToken cancellationToken)
    {
        var entity = new <Entity>(Guid.CreateVersion7(), request.Name);
        context.<Entities>.Add(entity);
        await context.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/<area>/{entity.Id}", new Response(entity.Id, entity.Name));
    }
}
```

- The route in `Map` is relative; the group it is registered on supplies the prefix.
- An endpoint without a body has no `Request`, no `Validator` and no filter. An endpoint with a `Request` must nest a `Validator`, or `RequestRecordsHaveValidators` fails.
- `Created` takes the address of the route that reads the row back. An area with no such route has no address to give: return `TypedResults.Created((string?)null, new Response(...))`, which sends no `Location`.
- Return `TypedResults` and declare every outcome in the return type, for example `Task<Results<Ok<Response>, NotFound>>`. Errors stay problem+json: return `TypedResults.NotFound()` or `TypedResults.Problem(statusCode: ...)`, never a hand-built body.
- A new `<Area>` folder is a new namespace: add `global using Todo.Api.Features.<Area>;` to `src/Todo.Api/GlobalUsings.cs` and to `tests/Todo.Api.Tests/GlobalUsings.cs`, in sorted position.

## Register it

Add the endpoint to `MapEndpoints` in `src/Todo.Api/Endpoints/EndpointExtensions.cs`. An existing area gains one `.MapEndpoint<<Verb><Noun>>()` line on its group; a new area gets its own group:

```csharp
        app.MapGroup("/<area>")
            .WithTags("<Area>")
            .MapEndpoint<<Verb><Noun>>();
```

## Store the data

The schema belongs to FluentMigrator; EF Core only maps it.

1. Add the migration `src/Todo.Api/Data/Migrations/M<yyyyMMddHHmm>Create<Entities>.cs`, numbered with the current UTC time so it sorts after every existing migration; the class takes the file's name, timestamp included:

   ```csharp
   using FluentMigrator;

   namespace Todo.Api.Data.Migrations;

   [Migration(<yyyyMMddHHmm>)]
   public sealed class M<yyyyMMddHHmm>Create<Entities> : Migration
   {
       public override void Up()
       {
           Create.Table("<entities>")
               .WithColumn("id").AsGuid().PrimaryKey()
               .WithColumn("name").AsString(200).NotNullable();
       }

       public override void Down() => Delete.Table("<entities>");
   }
   ```

   A `Down` that drops more than one table uses a block, as `src/Todo.Api/Data/Migrations/M202610190800CreateTodoLists.cs` does.

   Table and column names are snake_case: the context maps `PropertyName` to `property_name`.
2. Add the entity `src/Todo.Api/Features/<Area>/<Entity>.cs` as a sealed record, `public sealed record <Entity>(Guid Id, string Name);`, and its mapping `<Entity>Configuration.cs` beside it, shaped like `src/Todo.Api/Features/Lists/TodoListConfiguration.cs`.
3. In `src/Todo.Api/Data/AppDbContext.cs`, add `public DbSet<<Entity>> <Entities> => Set<<Entity>>();` and `modelBuilder.ApplyConfiguration(new <Entity>Configuration());`.
4. `SchemaDriftTests` picks the new entity up by itself and fails if the migration and the mapping disagree.

A create takes an `Idempotency-Key` header when a second row would do harm, such as an order or a payment, or when its client retries by itself. Any other create leaves it out, and a retry makes a second row. The `idempotency_keys` table belongs to `todo_lists`, through its foreign key `list_id`, so another area adds a table of its own in its migration, the same shape with a foreign key to its own rows, and maps it as `IdempotencyKey` is mapped.

Such a create reads the header the way `CreateList` does: the key row is inserted with `ON CONFLICT DO NOTHING` in the same transaction as the write, and the unique key decides between 201, a replayed 200 and 409. Never check for a duplicate in memory first. Answer 400 to a key longer than `IdempotencyKey.MaxLength`. Build the replayed response from the request and the key row, never from the entity as it is now: a replay repeats the first answer. `IdempotencyTests` is the test to copy.

## Scope it to the caller

Every route already requires a token through the fallback policy; add nothing for authentication. Ownership comes from `BdeDev.Ownership` and is declared on the entity, never written into a query:

- Decide first whose the data is: when one caller must not see another's rows, it belongs to its caller. When the request does not say, ask whoever wants the endpoint and do not guess, because a row stored without an owner cannot safely be given one later.
- Take `CurrentUser user` as a handler parameter, also in a slice that never reads `user`: binding it provisions the caller's `users` row and enters the caller, and `user.Id` is the owner id.
- An entity the caller owns carries `Guid OwnerId` and declares it: `public sealed record <Entity>(Guid Id, Guid OwnerId, string Name) : IOwnedByCaller;`. Set `OwnerId` from `user.Id` on create.
- The migration gains the column: `.WithColumn("owner_id").AsGuid().NotNullable().ForeignKey("fk_<entities>_users", "users", "id").Indexed("ix_<entities>_owner_id")`.
- An entity owned through a parent declares that instead, `: IOwnedThrough<<Parent>>`, and its configuration maps the one foreign key to the parent, as `src/Todo.Api/Features/Items/TodoItemConfiguration.cs` does with `HasOne<TodoList>().WithMany().HasForeignKey(i => i.ListId)`.
- Queries name only the row: `.Where(x => x.Id == id)`. The caller's filter is already in every LINQ query and the guard in every `SaveChanges`, so a row owned by someone else comes back missing and the handler returns `TypedResults.NotFound()`, exactly as for an unknown id.
- The package does not check what `ExecuteUpdate` writes, so never set an owner or a parent key with it, and it does not see `ExecuteSql`, so never touch an owned table with that. A save that races a transfer of its parent to another owner is not caught either: a slice that transfers rows makes the transfer safe itself.
- A read across owners is `.AcrossOwners()` on the query, and nothing else. It hands the handler every caller's rows, so a route that uses it decides who may call it, and its test proves an ordinary caller is refused.
- A deliberately public route calls `.AllowAnonymous()` in `Map`, and its test proves it answers without a token.

## Cache the read, invalidate in the write

Only read endpoints for a single item are cached; list endpoints are not.

- The read endpoint owns the key and puts the caller in it, so a cached row never crosses callers: `public static string CacheKey(Guid ownerId, Guid id) => $"<noun>:{ownerId}:{id}";`.
- The read handler takes `HybridCache cache` and loads through `cache.GetOrCreateAsync(key, state, static (state, entry, token) => FillAsync(...), cancellationToken: cancellationToken)`. Copy `FillAsync` from `src/Todo.Api/Features/Lists/GetList.cs`: it turns off the cache's own write, stores the row itself, reads the row again and removes the entry when the two differ, so a write that commits during the fill leaves no stale entry behind. A missing row is never stored.
- Every write slice that changes that data takes `HybridCache cache` and calls `await cache.RemoveAsync(<Read>.CacheKey(...), cancellationToken);` after the write has committed, as `src/Todo.Api/Features/Items/CompleteItem.cs` does.
- A create never invalidates anything: a miss is never cached, so there is no key to remove; only a write that changes an existing row removes its key.
- Both need `using Microsoft.Extensions.Caching.Hybrid;`.

## Publish an event

When other code reacts to the write, publish a message through the outbox inside the write's transaction.

1. Add the message `src/Todo.Contracts/<Area>/<Noun><PastVerb>.cs` as a sealed record with a wire identity, `[MessageIdentity("<area>.<noun>-<past-verb>")] public sealed record <Noun><PastVerb>(Guid Id, string Name);` with `using Wolverine.Attributes;`, where both parts of the identity are lowercase kebab-case (for example `projects.project-created`), and add `global using Todo.Contracts.<Area>;` to `src/Todo.Api/GlobalUsings.cs`, and to `tests/Todo.Api.Tests/GlobalUsings.cs` together with the first test that reads the message.
2. In the write handler, take `IDbContextOutbox<AppDbContext> outbox` in place of `AppDbContext context` (with `using Wolverine.EntityFrameworkCore;`), then:

   ```csharp
   var context = outbox.DbContext;
   context.<Entities>.Add(entity);
   await outbox.PublishAsync(new <Noun><PastVerb>(entity.Id, entity.Name));
   await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
   ```

   Inside an explicit transaction, publish before the commit and call `await outbox.FlushOutgoingMessagesAsync();` after it, as `CompleteItem` does.
3. Add the handler `src/Todo.Api/Features/<Area>/<Noun><PastVerb>Handler.cs` with a `public void Handle(<Noun><PastVerb> message)` method, shaped like `src/Todo.Api/Features/Items/ItemCompletedHandler.cs`.
4. Register both in the `AddMessaging` routes in `src/Todo.Api/Program.cs`: chain `.Handler<<Noun><PastVerb>Handler>()`, and `.PublishTo<<Noun><PastVerb>>(queue)` and `.ListenTo(queue)` for its queue. A handler missing from the routes fails the build.

## Test it

Create `tests/Todo.Api.Tests/Features/<Area>/<Area>Tests.cs`. Every test class joins the shared host and calls the real app over HTTP:

```csharp
using System.Net;

namespace Todo.Api.Tests.Features.<Area>;

[Collection(ApiHost.Name)]
public sealed class <Area>Tests(ApiFixture fixture)
{
    private static readonly Uri _route = new("/<area>", UriKind.Relative);

    [Fact]
    public async Task <Verb>WithNameReturnsCreated()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(_route, new <Verb><Noun>.Request("First"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
```

Cover, at least:

- the success status and body;
- an invalid request answering 400 `application/problem+json` with the field in `errors` (copy `CreateWithEmptyTitleReturnsValidationProblem` in `tests/Todo.Api.Tests/Features/Lists/ListsTests.cs`);
- an unknown id answering 404 `application/problem+json`, for routes that take an id.
- Data persists across test classes in one container. A class that counts rows implements `IAsyncLifetime` and calls `await fixture.ResetDatabaseAsync();` in `InitializeAsync`; any other test asserts only on rows it created.
- The client carries a token for `AppFixture.DefaultSubject`. Prove ownership with a second caller: `using var stranger = fixture.As("someone-else");` (from `tests/Todo.Api.Tests/Infrastructure/Callers.cs`) must get 404 on the first caller's row and, when the area has a list endpoint, must not see it in that list. `OwnershipTests` is the test to copy; `ProvisioningTests` shows reading the provisioned `users` row back.
- When the area has a write that changes an existing row, prove the invalidation: read, change the data through that write endpoint, read again and see the change; an area with only a create and a read proves the cache with a read, a change made outside the endpoints, and a stale second read. `tests/Todo.Api.Tests/Infrastructure/CacheTests.cs` is the shape.
- Prove the publish with Wolverine's tracked session, as `tests/Todo.Api.Tests/Features/Items/MessagingTests.cs` does. The session sees every message the shared host handles, so assert on a payload value the test itself sent (a unique name), never on a count.

Add a request for the new route to `src/Todo.Api/Todo.Api.http` so it can be tried by hand, with the `Authorization` header on jwt stamps.
A route that takes an id uses the id returned by the named create request above it, `{{create.response.body.$.id}}`, as the file's own requests do.

## Prove it

From the repository root, in this order, and fix what each reports before moving on:

```bash
dotnet build
dotnet format --verify-no-changes
dotnet test --solution Todo.slnx
```

The tests start their own containers, so Docker must be running.
Judge `dotnet format` by its exit code: it may print `Warnings were encountered while loading the workspace` and still exit 0, and then there is nothing to fix.
The build and `dotnet format` are the authority on style: when they reject the new code, change the code to what they ask for.
