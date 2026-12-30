# Todo

A .NET minimal API stamped from `bde-webapi`. This page carries the shape of the codebase that the build cannot check. Each convention names what enforces it: a test by class name or a command.

## Style authority

The build is the style authority. `BdeDev.Build` and `.editorconfig` make every rule a build error, so write the code, run the commands below, and fix what they report. This page restates none of those rules.

## Commands

```bash
dotnet build
dotnet format --verify-no-changes     # exit 0 or the change is not done
dotnet test --solution Todo.slnx
docker compose up -d collector postgres valkey
dotnet run --project src/Todo.Api
```

These need the .NET 11 SDK and Docker with Compose; the tests start their own containers, so Docker must be running for them too. Compose publishes every port on `127.0.0.1` only.

The image takes the `BdeDev.*` packages and the version file from the repository, which `compose.yaml` passes as a second build context, so `docker compose up` starts the API too once the packages are packed. The commands above run the API on the host instead.

`compose.yaml` refuses to start anything until `AUTH_AUTHORITY` (the URL of an OpenID Connect issuer) and `AUTH_AUDIENCE` (the audience it puts in tokens for this API) are set, and the run on the host reads the same two from `Authentication__Schemes__Bearer__Authority` and `Authentication__Schemes__Bearer__ValidAudience`. The API starts without reaching the issuer and fetches its keys on the first request that carries a token.

Restoring `BdeDev.*` packages reads them from the repository's `../../artifacts/` folder, so run the repository's `../../scripts/pack.sh` first; no feed token is needed (see `nuget.config`).

## Layout

- `src/Todo.Api/Program.cs` wires services and middleware with one call per concern, each from a `BdeDev.*` opinion package that carries the library and its wiring; this service configures no third-party library itself.
- `src/Todo.Api/Features/<Area>/` holds vertical slices: one class per endpoint, named verb plus noun.
- `src/Todo.Api/Endpoints/` holds the `IEndpoint` contract and the explicit route table; the validation filter comes from `BdeDev.Api`.
- `src/Todo.Api/Data/` holds the `AppDbContext`, the migrations and the idempotency key table.
- `src/Todo.Contracts/` holds message records other services deserialise.
- `tests/Todo.Api.Tests/` mirrors the API folders; `tests/Todo.Api.Tests/Architecture/` holds the rules checked by reflection over the built assembly.

## The slice

- An endpoint is a sealed class implementing `IEndpoint`, nesting its own `Request`, `Response` and `Validator`. Enforced: `RequestRecordsHaveValidators`, for one thing only: an endpoint with a nested `Request` has a nested validator for it. An endpoint that binds anything else passes it.
- Validation is FluentValidation run by `ValidationFilter<Request>` before the handler. Enforced: the 400 test each such endpoint is given; no rule notices a route mapped without the filter.
- To add an endpoint, follow `.claude/skills/add-endpoint/SKILL.md`.

## Error contract

An error answers RFC 9457 problem+json to a client that accepts JSON. `AddApi` (which registers problem details) and `UseHttpFloor` in `src/Todo.Api/Program.cs` turn bare status results and unhandled exceptions into problem bodies; the validation filter returns 400 with one `errors` entry per field. Handlers return `TypedResults.NotFound()` or `TypedResults.Problem(statusCode: ...)` and never build an error body by hand. A domain exception that needs a status other than 500 maps in one `IExceptionHandler` registered with `AddExceptionHandler` after `AddApi`. Enforced: the problem+json assertions in `ListsTests`.

The health probes are outside this contract: they answer in plain text, the 503 of a failing readiness check included. Three other kinds of error carry no problem body, so a client reads the status first: one answered to a request whose `Accept` header admits no JSON, one the server refuses before the middleware runs (malformed HTTP, headers over the limit), and one raised after the response has started.

## The HTTP floor

`UseHttpFloor` in `src/Todo.Api/Program.cs` comes from `BdeDev.Api` and is the first middleware, so every request meets it before this service's own code: security headers on every answer, HSTS outside Development, a cap on the request body (413; a body with no declared length is refused as the handler reads past the cap, so a handler that never reads its body still runs), and a request rate for each caller (429 with `Retry-After`), who is the token's subject on an authenticated request and the client's address on any other. The health probes have no rate, and `/health/ready` shares one run of its checks between all callers for a second. The floor authenticates and authorizes when this service registers them, so `src/Todo.Api/Program.cs` calls none of `UseAuthentication`, `UseAuthorization` and `UseRateLimiter`; `UsePathBase`, `UseRouting` and `UseCors`, when a service needs them, go before `UseHttpFloor`, and the service refuses to start when `UseRouting` comes after it. This service sets no header, limit or policy itself. Enforced: `FloorTests`.

Each limit has a default in the package and is changed by an environment variable, never by code. A value that cannot be used stops the service at start, naming the setting.

| Variable | Sets |
|---|---|
| `HttpFloor__MaxRequestBodyBytes` | the largest request body, in bytes |
| `HttpFloor__RequestsPerMinutePerSubject` | requests a minute for each token subject |
| `HttpFloor__RequestsPerMinutePerAddress` | requests a minute for each client address, an IPv6 client counted by its /64 |
| `HttpFloor__TrustedProxies` | the proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` are believed: the IP address of each proxy itself, separated by commas |

Behind a proxy or an ingress, set `HttpFloor__TrustedProxies`. Without it every visitor arrives from the proxy's address and shares one allowance, and a request the proxy received over HTTPS looks like plain HTTP; the service logs one warning naming the address when it ignores a forwarded header. A stranger can send that header too, so check that the address is the proxy's before naming it. Name the proxy, not the network it shares with other machines: a network is accepted, and any machine inside it can then choose the address it is counted by. Each running instance keeps its own count, so the rate a caller sees grows with the number of instances. The test fixtures lift the rate, because a suite is one caller.

## Adding a dependency

This service pins no third-party package. `Directory.Packages.props` holds the `BdeDev.*` opinion packages at one version, plus the entries in `.config/pin-exceptions.tsv`, each with the reason no package can carry it: `xunit.v3`, whose build targets turn whichever project references it into a test executable. A library this service needs arrives through an opinion package, on one path:

1. The library goes into the opinion package for the concern it serves, together with the wiring that uses it, in the bde-dev/dotnet-api-template repository. A concern no package covers gets a new `BdeDev.*` package there, and a `BdeDev.Testing.*` package beside it when its tests need fixtures.
2. That repository pins the library's version once, in its own central `Directory.Packages.props`.
3. The next `../../scripts/pack.sh` carries it here, because this sample's `BdeDev.*` pins read the version just packed. A stamp takes it as a `BdeDev.*` bump once it is released.

Enforced: `scripts/check-pins.sh`, which the repository's Build runs on this sample and which reads MSBuild's evaluation of every project and fails on a pin that is neither `BdeDev.*` nor listed, a pin outside `Directory.Packages.props`, or a version on a reference.

## Tests

- Tests run the real app in process through `ApiFixture` (an alias in `tests/Todo.Api.Tests/GlobalUsings.cs`) and join `[Collection(ApiHost.Name)]` to share one host.
- Postgres runs in a Testcontainers container; `ResetDatabaseAsync()` empties the `public` schema for a class that counts rows. Docker must be running.
- `tests/Todo.Api.Tests/Infrastructure/AppFixture.cs` composes the house fixture with what this stamp's symbols need. A fixture class derived from a house fixture never reuses the base's simple name, or xUnit loses the fixture source.
- OpenAPI and the Scalar page exist in Development only. Enforced: `OpenApiTests`.
- Health probes stay anonymous because the platform calling them holds no token. Enforced: `AuthTests`.

## Persistence

- FluentMigrator owns the schema; EF Core only maps and queries it. A schema change is a new migration in `src/Todo.Api/Data/Migrations/`, never an EF migration. Enforced: `SchemaDriftTests` loads every mapped entity against the migrated schema.
- Idempotency is enforced by the database: a retried create carries an `Idempotency-Key` header, and the unique key row inserted in the write's transaction decides between a 201, a replayed 200 and a 409. Enforced: `IdempotencyTests`.
- `dotnet run --project src/Todo.Api -- --migrate` migrates and exits; Development migrates on start.

## Callers

Every route needs a bearer token through the fallback policy. The health probes are anonymous everywhere; the OpenAPI document and the Scalar page are anonymous too, and exist in Development only. A handler takes `CurrentUser` as a parameter; binding it provisions the caller's `users` row from the token on first use and enters the caller for the request, so `user.Id` is the owner id. A slice over owned data takes `CurrentUser` even when it never reads `user`, because without the binding it sees no owned rows.

Ownership comes from the `BdeDev.Ownership` package. An entity owned by the caller declares `IOwnedByCaller`; one owned through a parent declares `IOwnedThrough<TParent>`. Every LINQ query and every `SaveChanges` over it is scoped to the caller binding `CurrentUser`, so another caller's row answers 404 like a missing one, and a slice writes no owner predicate. The package does not check an owner written by `ExecuteUpdate`, does not catch a parent moved to another owner while a save on its children is in flight, and does not see SQL that is not a query over the entity, such as `ExecuteSql`; a slice that does one of these guards it itself. Reading across owners is `.AcrossOwners()`, the one opt-out. Ownership is a query predicate, never an authorization policy. Enforced: `AuthTests` and `OpenApiTests` for the token, `ProvisioningTests` for the row, `OwnershipTests` and `OwnedRowsTests` for ownership.

## Caching

HybridCache sits behind read slices only: the read endpoint owns its `CacheKey` and goes through `GetOrCreateAsync`, and every write slice that changes the data removes that key after the write. A miss is removed right after the lookup, never cached. List endpoints are not cached. Enforced: `CacheTests`.

## Messaging

- Wolverine publishes through `IDbContextOutbox<AppDbContext>` inside the write's transaction, so a rolled-back write sends nothing and a committed one is delivered. Enforced: `MessagingTests`.
- A message is a sealed record in the Contracts project with `[MessageIdentity("area.event")]`; a breaking change is a new record with a new version, never an edit. Enforced: `MessagesAreImmutableContracts` for the shape of each record as it stands. It has no earlier version to compare with, so keeping a published message unedited is by hand.
- Wolverine's tracked session spans the whole shared host, so a test asserts on the payload it sent itself, never on a message count.
