---
name: add-endpoint
description: Add an HTTP endpoint to this API as a vertical slice, end to end, from the endpoint class through registration to its tests. Use when asked to add, create or expose an endpoint, route or feature.
---

# Add an endpoint

A slice is one endpoint class in `src/WebApiTemplate.Api/Features/<Area>/`, one line in the route table, and a test class. The existing slices are the reference: `src/WebApiTemplate.Api/Features/Todos/CreateTodo.cs` for a write, `src/WebApiTemplate.Api/Features/Todos/GetTodo.cs` for a read. Read `AGENTS.md` first for the conventions; this page is the recipe.

Names below in angle brackets are yours to choose: `<Area>` is the plural noun of the folder (`Projects`), `<Verb><Noun>` is the class (`CreateProject`).

## Create the endpoint class

Create `src/WebApiTemplate.Api/Features/<Area>/<Verb><Noun>.cs`. The class nests its own records and validator, maps itself, and keeps the handler private:

```csharp
using BdeDev.Api;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;

namespace WebApiTemplate.Api.Features.<Area>;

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

<!--#if (postgres) -->
    private static async Task<Created<Response>> Handle(Request request, AppDbContext context, CancellationToken cancellationToken)
    {
        var entity = new <Entity>(Guid.CreateVersion7(), request.Name);
        context.<Entities>.Add(entity);
        await context.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/<area>/{entity.Id}", new Response(entity.Id, entity.Name));
    }
<!--#else -->
    private static Created<Response> Handle(Request request, <Area>Store store)
    {
        var entity = store.Add(request.Name);
        return TypedResults.Created($"/<area>/{entity.Id}", new Response(entity.Id, entity.Name));
    }
<!--#endif -->
}
```

- The route in `Map` is relative; the group it is registered on supplies the prefix.
- An endpoint without a body has no `Request`, no `Validator` and no filter. An endpoint with a `Request` must nest a `Validator`, or `RequestRecordsHaveValidators` fails.
- `Created` takes the address of the route that reads the row back. An area with no such route has no address to give: return `TypedResults.Created((string?)null, new Response(...))`, which sends no `Location`.
- Return `TypedResults` and declare every outcome in the return type, for example `Task<Results<Ok<Response>, NotFound>>`. Errors stay problem+json: return `TypedResults.NotFound()` or `TypedResults.Problem(statusCode: ...)`, never a hand-built body.
- A new `<Area>` folder is a new namespace: add `global using WebApiTemplate.Api.Features.<Area>;` to `src/WebApiTemplate.Api/GlobalUsings.cs` and to `tests/WebApiTemplate.Api.Tests/GlobalUsings.cs`, in sorted position.

## Register it

Add the endpoint to `MapEndpoints` in `src/WebApiTemplate.Api/Endpoints/EndpointExtensions.cs`. An existing area gains one `.MapEndpoint<<Verb><Noun>>()` line on its group; a new area gets its own group:

```csharp
        app.MapGroup("/<area>")
            .WithTags("<Area>")
            .MapEndpoint<<Verb><Noun>>();
```

<!--#if (postgres) -->
## Store the data

The schema belongs to FluentMigrator; EF Core only maps it.

1. Add the migration `src/WebApiTemplate.Api/Data/Migrations/M<yyyyMMddHHmm>Create<Entities>.cs`, numbered with the current UTC time so it sorts after every existing migration. The class takes the file's name, timestamp included:

   ```csharp
   using FluentMigrator;

   namespace WebApiTemplate.Api.Data.Migrations;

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

   A `Down` that drops more than one table uses a block, as `src/WebApiTemplate.Api/Data/Migrations/M202610172100CreateTodos.cs` does.

   Table and column names are snake_case: the context maps `PropertyName` to `property_name`.
2. Add the entity `src/WebApiTemplate.Api/Features/<Area>/<Entity>.cs` as a sealed record, `public sealed record <Entity>(Guid Id, string Name);`, and its mapping `<Entity>Configuration.cs` beside it, shaped like `src/WebApiTemplate.Api/Features/Todos/TodoConfiguration.cs`.
3. In `src/WebApiTemplate.Api/Data/AppDbContext.cs`, add `public DbSet<<Entity>> <Entities> => Set<<Entity>>();` and `modelBuilder.ApplyConfiguration(new <Entity>Configuration());`.
4. `SchemaDriftTests` picks the new entity up by itself and fails if the migration and the mapping disagree.

A create takes an `Idempotency-Key` header when a second row would do harm, such as an order or a payment, or when its client retries by itself. Any other create leaves it out, and a retry makes a second row. The `idempotency_keys` table belongs to `todos`, through its foreign key `todo_id`, so another area adds a table of its own in its migration, the same shape with a foreign key to its own rows, and maps it as `IdempotencyKey` is mapped.

Such a create reads the header the way `CreateTodo` does: the key row is inserted with `ON CONFLICT DO NOTHING` in the same transaction as the write, and the unique key decides between 201, a replayed 200 and 409. Never check for a duplicate in memory first. Answer 400 to a key longer than `IdempotencyKey.MaxLength`. Build the replayed response from the request and the key row, never from the entity as it is now: a replay repeats the first answer. `IdempotencyTests` is the test to copy.

<!--#else -->
## Store the data

The default stamp keeps data in memory. A new area gets its own store class shaped like `src/WebApiTemplate.Api/Features/Todos/TodoStore.cs` (a `ConcurrentDictionary` behind small methods), registered as a singleton in `src/WebApiTemplate.Api/Program.cs` next to `TodoStore`.

<!--#endif -->
<!--#if (jwt) -->
## Scope it to the caller

Every route already requires a token through the fallback policy; add nothing for authentication.

- Decide first whose the data is: when one caller must not see another's rows, it belongs to its caller. When the request does not say, ask whoever wants the endpoint and do not guess, because a row stored without an owner cannot safely be given one later.
- Take `CurrentUser user` as a handler parameter; `user.Subject` is the token's `sub`.
- A deliberately public route calls `.AllowAnonymous()` in `Map`, and its test proves it answers without a token.

Data that belongs to one caller is owned through the `BdeDev.Ownership` package, never through a predicate written in each query: the package scopes every LINQ query and every `SaveChanges` over a declared entity, so a slice that forgets the caller does not leak a row that way. It does not check what `ExecuteUpdate` writes, so never set an owner or a parent key with it, and it does not see `ExecuteSql`, so never touch an owned table with that. A save that races a transfer of its parent to another owner is not caught either: a service that transfers rows makes the transfer safe itself.
<!--#if (postgres) -->
This stamp does not reference the package, so the first owned entity brings it in. The Todo sample in the bde-dev/dotnet-api-template repository shows every step:

1. Give the caller a row: a `users` table keyed by the token's subject, provisioned when `CurrentUser` binds, so the caller has a `Guid` id.
2. Reference `BdeDev.Ownership` at the version of the other `BdeDev.*` pins in `Directory.Packages.props`, and import it in `src/WebApiTemplate.Api/GlobalUsings.cs`, and in `tests/WebApiTemplate.Api.Tests/GlobalUsings.cs` together with the first test that names one of its types (an unused using fails the build).
3. Wire it once. `AppDbContext` takes a `CallerScope`, implements `IOwnershipContext` and calls `modelBuilder.ApplyOwnership(this)`. `src/WebApiTemplate.Api/Program.cs` passes `options => options.AddInterceptors(new OwnershipGuard())` to `AddDatabase`, registers `CallerScope` as scoped and adds `OwnedRowNotFoundHandler` as an exception handler. The `CurrentUser` binding enters the caller's id on the scope.
4. Declare the entity: `public sealed record <Entity>(Guid Id, Guid OwnerId, string Name) : IOwnedByCaller;`, with an `owner_id` column that is a foreign key to `users`, set from the caller's id on create. An entity owned through a parent declares `IOwnedThrough<<Parent>>` instead and maps its one foreign key to that parent.
5. Queries name only the row, `.Where(x => x.Id == id)`. Another caller's row comes back missing and the handler returns `TypedResults.NotFound()`, exactly as for an unknown id, so ids never leak. A read across owners is `.AcrossOwners()` on the query, and nothing else. It hands the handler every caller's rows, so a route that uses it decides who may call it, and its test proves an ordinary caller is refused.
<!--#else -->
The package scopes database queries, and this stamp keeps its data in memory, where there is no query to scope. Data that belongs to one caller goes in a database; a stamp cut with `--database postgres` carries the steps.
<!--#endif -->

<!--#endif -->
<!--#if (caching) -->
## Cache the read, invalidate in the write

Only read endpoints for a single item are cached; list endpoints are not.

<!--#if (jwt) -->
- The read endpoint owns the key: `public static string CacheKey(Guid id) => $"<noun>:{id}";`. A read of data owned by a caller puts the owner in the key as well, so a cached row never crosses callers: `public static string CacheKey(Guid ownerId, Guid id) => $"<noun>:{ownerId}:{id}";`.
<!--#else -->
- The read endpoint owns the key: `public static string CacheKey(Guid id) => $"<noun>:{id}";`.
<!--#endif -->
<!--#if (!postgres) -->
- The data lives in this process and the cache may be shared, so the key carries the store as well: `CacheKey(<Area>Store store, Guid id)` puts `store.Id` in the key, as `src/WebApiTemplate.Api/Features/Todos/GetTodo.cs` does.
<!--#endif -->
- The read handler takes `HybridCache cache` and loads through `cache.GetOrCreateAsync(key, state, static (state, entry, token) => FillAsync(...), cancellationToken: cancellationToken)`. Copy `FillAsync` from `src/WebApiTemplate.Api/Features/Todos/GetTodo.cs`: it turns off the cache's own write, stores the row itself, reads the row again and removes the entry when the two differ, so a write that commits during the fill leaves no stale entry behind. A missing row is never stored.
- Every write slice that changes that data takes `HybridCache cache` and calls `await cache.RemoveAsync(<Read>.CacheKey(...), cancellationToken);` after the write has committed, as `src/WebApiTemplate.Api/Features/Todos/CompleteTodo.cs` does.
- A create never invalidates anything: a miss is never cached, so there is no key to remove; only a write that changes an existing row removes its key.
- Both need `using Microsoft.Extensions.Caching.Hybrid;`.

<!--#endif -->
<!--#if (wolverine) -->
## Publish an event

When other code reacts to the write, publish a message through the outbox inside the write's transaction.

1. Add the message `src/WebApiTemplate.Contracts/<Area>/<Noun><PastVerb>.cs` as a sealed record with a wire identity, `[MessageIdentity("<area>.<noun>-<past-verb>")] public sealed record <Noun><PastVerb>(Guid Id, string Name);` with `using Wolverine.Attributes;`, where both parts of the identity are lowercase kebab-case (for example `projects.project-created`), and add `global using WebApiTemplate.Contracts.<Area>;` to `src/WebApiTemplate.Api/GlobalUsings.cs`, and to `tests/WebApiTemplate.Api.Tests/GlobalUsings.cs` together with the first test that reads the message (an unused using fails the build).
2. In the write handler, take `IDbContextOutbox<AppDbContext> outbox` in place of `AppDbContext context` (with `using Wolverine.EntityFrameworkCore;`), then:

   ```csharp
   var context = outbox.DbContext;
   context.<Entities>.Add(entity);
   await outbox.PublishAsync(new <Noun><PastVerb>(entity.Id, entity.Name));
   await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
   ```

   Inside an explicit transaction, publish before the commit and call `await outbox.FlushOutgoingMessagesAsync();` after it, as `CreateTodo` does.
3. Add the handler `src/WebApiTemplate.Api/Features/<Area>/<Noun><PastVerb>Handler.cs` with a `public void Handle(<Noun><PastVerb> message)` method, shaped like `src/WebApiTemplate.Api/Features/Todos/TodoCreatedHandler.cs`.
4. Register both in the `AddMessaging` routes in `src/WebApiTemplate.Api/Program.cs`: chain `.Handler<<Noun><PastVerb>Handler>()`, and `.PublishTo<<Noun><PastVerb>>(queue)` and `.ListenTo(queue)` for its queue. A handler missing from the routes fails the build.

<!--#endif -->
## Test it

Create `tests/WebApiTemplate.Api.Tests/Features/<Area>/<Area>Tests.cs`. Every test class joins the shared host and calls the real app over HTTP:

```csharp
using System.Net;

namespace WebApiTemplate.Api.Tests.Features.<Area>;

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
- an invalid request answering 400 `application/problem+json` with the field in `errors` (copy `CreateWithEmptyTitleReturnsValidationProblem` in `tests/WebApiTemplate.Api.Tests/Features/Todos/TodosTests.cs`);
- an unknown id answering 404 `application/problem+json`, for routes that take an id.
<!--#if (postgres) -->
- Data persists across test classes in one container. A class that counts rows implements `IAsyncLifetime` and calls `await fixture.ResetDatabaseAsync();` in `InitializeAsync`; any other test asserts only on rows it created.
<!--#endif -->
<!--#if (jwt) -->
- The client carries a token for `AppFixture.DefaultSubject`. Where the area's data is owned, prove it with a second caller: `client.UseBearer(fixture.Jwt.CreateToken("someone-else"));` (with `using BdeDev.Testing.Jwt;`) must get 404 on the first caller's row and, when the area has a list endpoint, must not see it in that list.
<!--#endif -->
<!--#if (caching) -->
- When the area has a write that changes an existing row, prove the invalidation: read, change the data through that write endpoint, read again and see the change; an area with only a create and a read proves the cache with a read, a change made outside the endpoints, and a stale second read. `tests/WebApiTemplate.Api.Tests/Infrastructure/CacheTests.cs` is the shape.
<!--#endif -->
<!--#if (wolverine) -->
- Prove the publish with Wolverine's tracked session, as `tests/WebApiTemplate.Api.Tests/Features/Todos/MessagingTests.cs` does. The session sees every message the shared host handles, so assert on a payload value the test itself sent (a unique name), never on a count.
<!--#endif -->

<!--#if (jwt) -->
Add a request for the new route to `src/WebApiTemplate.Api/WebApiTemplate.Api.http` so it can be tried by hand, with the `Authorization` header on jwt stamps.
<!--#else -->
Add a request for the new route to `src/WebApiTemplate.Api/WebApiTemplate.Api.http` so it can be tried by hand.
<!--#endif -->
A route that takes an id uses the id returned by the named create request above it, `{{create.response.body.$.id}}`, as the file's own requests do.

## Prove it

From the repository root, in this order, and fix what each reports before moving on:

```bash
dotnet build                          # warnings are errors
dotnet format --verify-no-changes
dotnet test --solution WebApiTemplate.slnx
```

<!--#if (postgres || valkey) -->
The tests start their own containers, so Docker must be running.
<!--#endif -->
Judge `dotnet format` by its exit code: it may print `Warnings were encountered while loading the workspace` and still exit 0, and then there is nothing to fix.
The build and `dotnet format` are the authority on style: when they reject the new code, change the code to what they ask for.
