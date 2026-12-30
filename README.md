# dotnet-api-template

`dotnet new webapi` gives you an API with no style rules, no telemetry and no tests, so every new
project gets set up slightly differently. This is the setup I use instead, as a `dotnet new`
template pack called `BdeDev.Templates`.

A project made from it:

- fails its build on a style or design rule, which also catches coding agents that guess;
- sends traces, metrics and logs over OpenTelemetry;
- runs its tests against real Postgres and Valkey containers when you pick those options.

The rules and the wiring are in NuGet packages under `packages/`. To take a newer set, bump the
package versions; you don't need to generate the project again.

## Install and stamp

You need:

- the .NET 11 SDK, and `bash` or `zsh` for the commands on this page;
- a GitHub account and a token. The `BdeDev.*` packages are public, but GitHub's NuGet feed asks
  every caller for a token, and takes only a *classic* personal access token. Any account will
  do. [Create one](https://github.com/settings/tokens/new?scopes=read:packages&description=BdeDev%20packages)
  with an expiry and `read:packages` as its only scope;
- Docker with Compose, to run the stamp's `compose.yaml` or build its image, and to run the tests
  of a stamp made with `--database postgres`, `--messaging wolverine` or `--cache valkey`, which
  start their own containers.

First the token, which stays in this shell:

```bash
printf 'GitHub token (read:packages only): '; read -rs GITHUB_TOKEN; echo; export GITHUB_TOKEN
```

Then the install and, only if it succeeded, the stamp:

```bash
(
  : "${GITHUB_TOKEN:?set it first, as above}"
  feed="$(mktemp -d)" || exit
  trap 'rm -r "$feed"' EXIT
  cat > "$feed/nuget.config" <<'XML' &&
<configuration>
  <packageSources>
    <clear />
    <add key="bde-dev" value="https://nuget.pkg.github.com/bde-dev/index.json" />
  </packageSources>
  <disabledPackageSources>
    <clear />
  </disabledPackageSources>
  <packageSourceMapping>
    <clear />
  </packageSourceMapping>
  <packageSourceCredentials>
    <bde-dev>
      <add key="Username" value="bde-dev" />
      <add key="ClearTextPassword" value="%GITHUB_TOKEN%" />
    </bde-dev>
  </packageSourceCredentials>
</configuration>
XML
  cd "$feed" && dotnet new install BdeDev.Templates
) && dotnet new bde-webapi -n Acme.Api
```

Add symbols to the last line as needed, such as `--database postgres --auth jwt`.

For a Discord bot, end it with `dotnet new bde-discordbot -n Acme.Bot` instead. That template has no
symbols. Its stamp runs on two values of yours, a bot token and a server id, connects out to
Discord's gateway so it needs no public address, and starts with one command and one button. Its
tests need no token and no Docker.

The install runs in a folder whose NuGet configuration names one source, because `dotnet new
install` otherwise takes the highest version any of your own sources offers, and anyone can
publish the same id somewhere else. Your own NuGet configuration is not changed, and the token
is read from the environment, never written to a file. An install that fails stamps nothing, so an
older pack already on the machine is never used in its place. Take a newer pack by running the
second block again, not with `dotnet new update`, which asks your own sources. To install one version
exactly, a release candidate among them, name it: `BdeDev.Templates@<version>`.

After it stamps, `dotnet new` may print `Failed to check update`, saying the package is not available
in configured NuGet feeds. The stamp is complete: the check asks your own sources, and this feed is
not one of them.

The name given to `-n` is PascalCase: each dot-separated part is an upper-case letter followed
by letters and digits only, as in `MyApi`, `Acme.Orders`, `AcmeAPI` or `Api2`. The template
names its solution and projects after it, and the house rules name every project that way
(`BDE0022`), so a stamp named `my-api`, `my_api`, `myApi` or `backend` is refused by its first
build with one error per project that quotes the project's name. The template engine has no
declarative way to refuse a name at `dotnet new` time: a template constraint reads the
environment, never a parameter. The template writes the name as given into every file, so a
refused stamp's solution and project references still resolve and the refusal is the first
error it shows.

`dotnet new bde-webapi --help` lists the symbols and their values; the source of truth is
`templates/WebApi/.template.config/template.json`. The consumer canary (`.github/workflows/consumer.yml`)
runs this same path against the exact version every Release publishes, release candidates
included, against the latest release every Monday, and by hand, never on a push. It keeps only what needs the published feed: each template's default
stamp and, where the template has symbols, the stamp with every one, each checked to pin the installed pack, run through its own CI,
its Dockerfile held to its shape and built as an image, beside a Renovate job for each template that proves a
stale pin is found. Each default stamp also runs through its own `compose.yaml`, and
`scripts/canary-telemetry.sh` fails unless its traces, metrics and logs reach that file's collector under
the stamp's `service.name`. The bot runs there on a malformed token, which it never sends to Discord, so
its signals are those of a bot that stays offline: the span is a health probe's, and no span of an
interaction and no measurement of a connected gateway is shown. Every supported combination is proven earlier, from the pack each commit
builds, by the template tests (see [Testing the template](#testing-the-template)).

## After stamping

Read the stamped `AGENTS.md` first. It carries the shape the build cannot check (slice
layout, error contract, persistence, messaging) and names what enforces each convention, or says
that nothing does.
The stamp also ships one skill under `.claude/skills/`: `add-endpoint`, for a vertical slice
end to end, or `add-handler` in a bot, for a command, button, menu or modal. The stamped `nuget.config` maps `BdeDev.*` to the GitHub feed and reads
`GITHUB_TOKEN` from the environment, so the same token is needed wherever the stamp
restores: locally, in Actions, and as a BuildKit secret in the Dockerfile.

**`--auth jwt` authenticates callers; it does not separate their data.** Every route but the
health probes then needs a bearer token (in Development the OpenAPI document and the Scalar page
are open too), but the example todos belong to nobody: every caller with a valid token reads and
completes the same ones. The stamped `AGENTS.md` says how to give rows an owner, and
`samples/Todo` does it. Without the symbol every route is open to anyone who can reach it.

**Every stamp stands behind the HTTP floor**, one call into `BdeDev.Api`; the stamped
`AGENTS.md` lists what it does and its settings, and a service behind a proxy has one to set. A
body with no declared length answers 413 when the handler reads past the cap, so a handler that
never reads its body still runs. A service that needs `UsePathBase` and `UseRouting` calls them
before `UseHttpFloor`, which has to know the endpoint to leave the health probes unlimited; it
refuses to start when `UseRouting` comes after.

**`compose.yaml` is for one developer's machine.** It runs the API in Development over plain HTTP
with a known database password, so it publishes every port on `127.0.0.1` only; TLS is for
whatever you put in front of a deployed service. Its image build restores from the feed, so it
needs `GITHUB_TOKEN`. On a JWT stamp Compose also refuses to start until two variables name your
OpenID Connect issuer:

```bash
export AUTH_AUTHORITY=https://login.example.com/
export AUTH_AUDIENCE=acme-api
docker compose up -d
```

The first is the issuer's URL, which serves `.well-known/openid-configuration`; the second is the
audience the issuer puts in tokens for this API.

The API starts and answers its health probes without reaching the issuer. It fetches the
issuer's keys on the first request that carries a token, so until the authority is a real one
the todos answer 401.

The stamp carries its own check, `.github/workflows/ci.yml`. On every pull request, with no
path filter, and on pushes to `main` it restores, builds with warnings as errors, verifies
formatting and runs the tests, so a dependency bump is compiled and tested before its checks
read green. The NuGet packages folder is cached under a hash of the restore inputs with a
fallback to the nearest earlier cache, so a bump downloads only what moved. A second job
builds the image with buildx from scratch, keeping no layer cache between runs, so a broken
Dockerfile shows as its own check; it never pushes. The workflow
reads the feed with the run's own token, which reads the `BdeDev.*` packages because they are
public, so no package has to grant the new repository access.

The stamped Dockerfile names one project, the API's, and runs no tool. Its build stage copies
the build context whole and restores that project, whose references bring in the rest, so a
project the API references needs no Dockerfile change. The publish step restores nothing, since
the token is mounted for the restore step alone. It mounts no BuildKit
cache: the packages restore into the image's own layers, so nothing outside the image can
make a build pass or fail, and any change to the context runs the restore again from the
feed.

## House rules

`BdeDev.Build` carries the house analysers, so every rule below is a build error in a
stamp and arrives with a version bump. Each rule's message says what to do instead. While a
project references that package they are hard to lower by accident: they are tagged
not-configurable, and the usual ways to lower a rule (`#pragma warning disable`, `[SuppressMessage]`, `NoWarn`, a severity key or
`generated_code` in the service's `.editorconfig` or `.globalconfig`, warnings-as-errors or
the .NET analysers switched off, a lower `AnalysisLevel`, the package advisory audit turned down,
`#nullable disable` or a project
`Nullable` other than `enable`, analysers removed or not run) are themselves errors. The guards
arrive in the package too, so a project that drops its reference to `BdeDev.Build` drops the
rules and the guards with it, and no check in the stamp requires that reference. A rule that is wrong changes here, for every consumer.

The project-file rules read every `.props`, `.targets` and project file in the service's git checkout,
imported or not, because a file nothing imports today can be imported tomorrow. So a repository that
also holds an unrelated project is refused on that project's `NoWarn`. `bin`, `obj` and `node_modules`
are not read. Of another checkout nested inside this one, such as a worktree or a submodule, only the
files an `<Import>` reaches are read. The import is followed as it is written, so a path built
entirely by a function or a property is not followed. An import path that starts with a property is
matched by the part after it, so a file in a nested checkout whose path ends the same way is read
too, unless the service has such a file of its own.

- A project's name is PascalCase, each dot-separated part an upper-case letter followed by
  letters and digits only (`BDE0022`), checked before anything else builds.
- No comments in `.cs` files, tests included (`BDE0001`). The `BdeDev.*` packages keep `///`
  on public API, because it ships to their callers. A project elsewhere whose name starts with
  `BdeDev.` is a service like any other.
- Banned constructs, from one list in `packages/BdeDev.Build/BannedConstructs.txt`: MediatR,
  Scrutor, a service enumerating its own assembly's types, a repository type, `Result<T>`, and
  a direct `IgnoreQueryFilters` outside the `BdeDev.*` packages.
- Every `IEndpoint` is named in the route table class, `EndpointExtensions`, and every Wolverine
  handler is declared with `.Handler<T>()` or registered in a class called `Messaging`, as older
  stamps do. The rule catches the one that was forgotten: the type, one of its methods or an
  instance has to be put to use there, so a bare `nameof`, or a `typeof` or an instance whose
  value is dropped, satisfies nothing. In doubt it accepts: it does not follow where the value
  leads, so a `.Handler<T>()` on routes no host uses still passes. A type reached only through its
  name written as text is refused, though it does register: name the type there.
- The project's own namespaces are imported in `GlobalUsings.cs` only, and an `extension(...)`
  block holds extension properties or static members, never only instance methods.
- SQL handed to EF as raw text, or to an ADO.NET command, is a compile-time constant
  (`BDE0021` with EF's own `EF1002` and `EF1003` and `CA2100` raised to errors); a value
  travels as a parameter through `ExecuteSql`, `FromSql` or `SqlQuery`.
- A known advisory at high or critical severity on any package in the graph, direct or transitive,
  fails the build (`NU1903`, `NU1904`); a low or moderate one is a warning (`NU1901`, `NU1902`),
  under `dotnet build --no-restore -warnaserror` too. Restore reads no package's build files, so
  `-warnaserror` given to the restore itself, or `TreatWarningsAsErrors` in the service's own files,
  makes every advisory an error: leave the property to the package and restore first, as the
  stamped CI does. Turning the audit down is an error of its own (`BDE0023`): `NuGetAudit` off,
  `NuGetAuditLevel` above `low`, `NuGetAuditMode` `direct`, a `NuGetAuditSuppress` item, or one of
  those codes silenced. The way out is to bump the package, or to pin the patched version of a
  transitive one, which a stamp does through its exception list. The build also reads what the restore
  itself recorded in `project.assets.json`, so an audit turned down for the restore alone, by a switch
  or by a file no rule reads, is refused too. The stamped `nuget.config` names nuget.org under
  `auditSources`, so the audit survives a move of the package sources to a mirror. A restore that used
  neither nuget.org nor an audit source is refused, and so is an audit source that carries no advisory
  data (`NU1905`). A project that targets a framework below .NET 10 sets
  `<NuGetAuditMode>all</NuGetAuditMode>` itself, because the SDK audits only direct packages there
  and restore reads nothing this package could set.
- A FluentMigrator migration's type carries its file's name, timestamp included
  (`M202610172100CreateTodos`), so the file-name rule holds everywhere.

The comment rule ships with a code fix, so one command removes every comment it reports:

```bash
dotnet format --diagnostics BDE0001
```

Suppressions and the other rules have no fix; their messages say what to change.

## Adding a dependency

A third-party version is named in one place, the root `Directory.Packages.props`, and reaches
a consumer only as a `BdeDev.*` bump. The flow is opinion package, then template, then
sample, each consuming the one before and none pinning again. A new dependency takes one path:

1. **Pick its opinion package.** It belongs to the package for the stamp symbol or concern
   that uses it, together with the wiring that uses it, so stamped source configures nothing
   the package carries:

   | Concern | Package | Testing twin |
   |---|---|---|
   | always-on API surface (OpenAPI, Scalar, HTTP floor, problem+json, health, validation) | `BdeDev.Api` | |
   | observability | `BdeDev.Observability` | |
   | `--auth jwt` | `BdeDev.Auth` | `BdeDev.Testing.Jwt` |
   | `--database postgres` | `BdeDev.Data.Postgres` | `BdeDev.Testing.Postgres` |
   | `--cache hybrid` | `BdeDev.Caching` | |
   | `--cache valkey` | `BdeDev.Caching.Valkey` | `BdeDev.Testing.Valkey` |
   | `--messaging wolverine` | `BdeDev.Messaging` | |
   | a Discord bot | `BdeDev.Discord` | `BdeDev.Testing.Discord` |
   | message records in a Contracts project | `BdeDev.Messaging.Contracts` | |
   | `--benchmarks` | `BdeDev.Benchmarks` | |

   A concern no package covers gets a new `packages/BdeDev.<Opinion>/`, built under the house
   rules by `packages/Directory.Build.props`. When its tests need fixtures it gets a
   `packages/BdeDev.Testing.<Opinion>/` twin that references the new package and
   `BdeDev.Testing` and repeats nothing either of them carries, directly or transitively.
2. **Pin it centrally.** Add one `PackageVersion` with a literal version to the root
   `Directory.Packages.props`, and reference it from the package's project with no version
   and `PrivateAssets="none"`. Every opinion and testing package passes every third-party
   dependency on whole that way, so the consumer gets its analysers and build files exactly
   as if it referenced the library itself; EF Core's raw-SQL rules reach a stamp this way.
3. **Reference a new package from the stamp and the sample.** A dependency added to an
   existing package changes neither. A new package does, in every place a stamp names its
   packages:
   - a `BdeDev.*` pin in `templates/WebApi/Directory.Packages.props` and
     `samples/Todo/Directory.Packages.props` whose version is `$(BdeDevVersion)`, never a
     literal: the template pack writes the version it packs in its place (see
     [Versions and releasing](#versions-and-releasing));
   - a `PackageReference` with no version in the stamped project that uses it
     (`templates/WebApi/src/WebApiTemplate.Api/WebApiTemplate.Api.csproj`, or the test or
     benchmark project), and the same in the sample's project;
   - when only some stamps take it, a symbol (or a computed symbol) in
     `templates/WebApi/.template.config/template.json`, the pin and the reference wrapped in
     `<!--#if (symbol) -->`, the symbol added to `templates/WebApi/Directory.Build.targets`
     so the in-place build compiles its branch (a stamp does not carry that file), and the
     call in `Program.cs` under `#if`;
   - the call that wires it in `Program.cs`, the stamp's and the sample's.
4. **Release.** The next release publishes the package with the dependency inside it, and a
   consumer takes it with the `BdeDev.*` bump. Later updates follow the same road: Renovate
   bumps the central pin here, and the release after it carries the bump out.

If you use the packages and do not maintain them, the path starts with an issue or a pull request
here, and whether an opinion package takes the library is this repository's call. When it says no,
or until the release that says yes, the library goes on your own project's exception list with
that as its reason: a pin in your `Directory.Packages.props`, a reference with no version, and a
line in your `.config/pin-exceptions.tsv` holding the id, a tab and the reason. Your CI then
passes, and the library's wiring and updates are yours.

A dependency no package can carry goes on the exception list every stamp starts with,
`templates/WebApi/.config/pin-exceptions.tsv`, one id and its reason per line; the bot template
and the sample hold the same file. A listed entry appears in the stamp and the sample at the central
version.

Two checks hold this, and both read MSBuild's own evaluation of each project (its
`PackageVersion` and `PackageReference` items, where each was defined, and the properties
that place the central file), not the text of a line:

- `scripts/check-pins.sh`, a step of Build, fails on: a project that does not
  manage versions centrally or reads another `Directory.Packages.props`; a `PackageVersion`
  defined anywhere but the root `Directory.Packages.props` or a stamp's or sample's; a
  version on a `PackageReference`, `GlobalPackageReference` or `PackageDownload`, however
  it is spelt or supplied; an `Update` on a package item; a pin whose version comes from a
  property, except a `BdeDev.*` pin in the root's, the template's or the sample's
  `Directory.Packages.props`; a `BdeDev.*` pin whose version is anything but
  `$(BdeDevVersion)`; a tracked file that defines `BdeDevVersion`, or, outside the template
  and the sample, sets `Version`, `VersionPrefix`, `VersionSuffix` or `PackageVersion` to
  anything but `$(BdeDevVersion)`; a package pinned twice, ignoring case; `xunit.v3` and
  `xunit.v3.extensibility.core` at different versions; a local tool manifest anywhere, the
  template's and the sample's included; an opinion package dependency without `PrivateAssets="none"`; a testing twin
  that misses `BdeDev.Testing` or a base, or references a package its bases already bring,
  read from their restored `project.assets.json`; a Contracts project that references
  anything but `BdeDev.Messaging.Contracts` and the private `BdeDev.Build`, or that package bringing EF Core, Npgsql,
  Serilog or OpenTelemetry; and, through the stamp's own check, a stamp or sample pin that is
  neither `BdeDev.*` nor listed, or a listed entry at two versions or used nowhere. A
  package version written as text inside a C# source (a test that generates a project file)
  is caught by a text match on `.cs` files, the one place the check reads text.
- `templates/WebApi/scripts/check-pins.sh`, which the bot template and the sample hold a copy of, is stamped. The stamp's own CI runs it before
  restore, so a consumer that later pins a third-party package outside its exception list,
  or gives a reference a version, goes red in its own pull request. The template tests' full
  layer replays that CI on every supported combination, and `check-stamped-ci.sh --breaks`
  proves a seeded pin turns it red.

## Taking a new version

Bump every `BdeDev.*` pin in `Directory.Packages.props` to the same version, then build. A
project that fails stops the projects that reference it, so a fix can reveal errors further
down. The notes of each GitHub Release list the pull requests merged since the one before; they
are not migration steps, and each rule's error message says what to change.

The stamped `renovate.json` groups those pins into one pull request, but it does nothing by
itself: a Renovate instance has to run on your repository (the hosted GitHub app, or one of your
own) with a host rule for `nuget.pkg.github.com` holding a `read:packages` token. Without one,
bump by hand.

A bump moves the packages and nothing else. The files a stamp starts with are yours from then
on: its source, `Dockerfile`, `compose.yaml`, workflow, scripts and `nuget.config`. A fix to one
of those, a security fix included, reaches an existing project only by hand. To see what
changed, stamp the new version beside your project with the same name and symbols and compare.

## Layout

- `templates/WebApi/` and `templates/DiscordBot/` are the two templates' content, built in place by
  `build.yml` so each stamp is tested as source, not only as a pack. `nuget.stamp.config` is renamed to `nuget.config`
  at stamp time so in-place builds never pick it up.
- `packages/` holds the opinion packages:
  - `BdeDev.Build`: rule severities and build settings imported through `buildTransitive`,
    and the house analysers with the comment code fix, shipped inside it under
    `analyzers/dotnet/cs`. Its `Analyzers/`, `CodeFixes/` and `SelfCheck/` projects take the
    house rules from this folder's source rather than a published package, so it packs from a
    clean clone at any version; `SelfCheck/` compiles the analyser code with the analysers just
    built, and a rule broken there fails the pack.
  - `BdeDev.Observability`: OTel wiring, three signals configured through `OTEL_*` and
    `LOG_LEVEL` environment variables; see [Observability settings](#observability-settings).
  - `BdeDev.Ownership`: caller-owned rows for EF Core. An entity declares that the caller owns
    it, directly or through a parent; a named query filter scopes every LINQ query over it, a
    guard checks every `SaveChanges`, and a row that is not the caller's answers a 404 like a
    missing one. `AcrossOwners()` is the one opt-out. Three things are outside it, and a service
    that needs them guards them itself: `ExecuteUpdate` and `ExecuteDelete` never reach the save
    guard, so the filter limits which rows they touch but nothing checks an owner they write; a
    parent moved to another owner while a save on its children is in flight is not caught; and
    SQL that is not a query over the entity, such as `ExecuteSql`, sees no filter at all.
  - `BdeDev.Api`, `BdeDev.Auth`, `BdeDev.Data.Postgres`, `BdeDev.Caching`,
    `BdeDev.Caching.Valkey`, `BdeDev.Messaging` and `BdeDev.Benchmarks`: one package per stamp
    symbol, each carrying its libraries and the wiring that uses them, so a stamped
    `Program.cs` makes one call per concern; see [Adding a dependency](#adding-a-dependency).
    `BdeDev.Data.Postgres`'s `AddDatabase` always registers the context's options as a
    singleton, on every stamp with a database, because a message bus builds contexts outside
    a request; the context itself stays scoped. `BdeDev.Auth` answers 401 to a token whose
    `sub` is missing or blank. One check sits in the token handlers and one in the bearer events, so a
    service that steps around either keeps the other; a service that steps around both, such as one that
    adds a token handler of its own and events that call no base, or whose own events accept the caller
    themselves, makes that refusal itself.
    `BdeDev.Benchmarks` runs every benchmark in the benchmark host's own process, because the
    project BenchmarkDotNet would otherwise generate for each one breaks the house rules, and
    BenchmarkDotNet knows no runtime newer than its own release. The benchmarks share one runtime,
    its heap and what it has already compiled, so the numbers of one run compare with each other;
    they are less isolated than a process each, and one run cannot compare two runtimes.
  - `BdeDev.Discord`: a Discord bot on NetCord, wired by one call, `AddDiscordBot`, in which the
    app declares its command, button, select menu and modal modules. Text, user, role, mentionable
    and channel select menus each have their own declaration. The bot connects out over
    Discord's gateway, so it needs no public endpoint; see
    [Discord bot settings](#discord-bot-settings). NetCord is a prerelease and this package
    ships at the same stable version as every other, so `BdeDev.Build` lifts the pack error for
    a prerelease dependency (`NU5104`) for the package id `BdeDev.Discord` and no other.
  - `BdeDev.Messaging.Contracts`: what a Contracts project needs to declare its messages
    (Wolverine's identity attributes), which live in `WolverineFx`, so a service that consumes the
    contracts takes that library and what it depends on, `Microsoft.Extensions.Hosting` and its
    logging providers among them. It takes no EF Core, Npgsql, Serilog or OpenTelemetry.
    `BdeDev.Messaging` references it. The project also takes `BdeDev.Build`, as every project of
    a stamp does, and keeps it private, so the contracts pass no house rule on.
  - `BdeDev.Testing*`: fixtures for the host, Postgres, Valkey, JWT and Discord. Each twin references
    its base opinion package and `BdeDev.Testing`. `BdeDev.Testing.Discord` fakes Discord in
    process; see [Testing a Discord bot](#testing-a-discord-bot).
- `tests/` holds the packages' own tests, which `build.yml` runs beside the in-place
  template and the sample, from one pack: `BdeDev.Observability.Tests` boots real hosts
  through `ConfigureObservability` against an in-process OTLP receiver, a listener that never
  answers and a Testcontainers OpenTelemetry Collector (pinned image, read back through its
  file exporter); `BdeDev.Api.Tests` holds the HTTP floor over a real Kestrel, with sockets bound
  to other loopback addresses as proxies and strangers, and runs the in-place template with every
  symbol behind it; `BdeDev.Ownership.Tests` proves ownership against a real Postgres;
  `BdeDev.Discord.Tests` drives the real gateway client through `BdeDev.Testing.Discord`, so it
  needs no token and no connection to Discord, and starts the small bot in
  `BdeDev.Discord.Tests.Bot` through `ApiFixture` as a consumer's tests do;
  `BdeDev.Build.Analyzers.Tests` proves each house rule both ways, in memory and through real
  builds.
- `tests/BdeDev.Templates.Tests` proves the template pack in `artifacts/`, shared out
  between workers in `build.yml`; see [Testing the template](#testing-the-template).
- `tests/zap/scan.sh` stamps the default service from this checkout, runs it as Production over
  HTTPS and attacks it with OWASP ZAP, which reads the OpenAPI document the stamp's build wrote,
  since a Production service serves none. The request rate is lifted for the scan, or every attack
  would meet a 429. It fails on any alert whose rule is not in `tests/zap/rules.tsv`, where each
  rule carries its reason, and, through `tests/zap/coverage.sh`, when an operation of that document
  never answered the scan with one of its documented 2xx statuses. An answer counts for the one
  operation routing gives the request to, the one with the most literal path, and a request with a
  percent-encoded path counts for none. ZAP runs silent, with the rules of
  the image `tests/zap/Dockerfile` pins and no download of newer ones. `zap.yml` runs it weekly.
- `samples/Todo/` is the reference consumer: a stamped project grown into a real slice,
  restored from `artifacts/` at the version of the last pack. Its pins read `$(BdeDevVersion)`
  like the template's, and its `Directory.Build.targets` supplies the property, so it is not
  a byte-for-byte stamp. Its image takes the packages and the version file from a second build
  context: from `samples/Todo`, after `scripts/pack.sh`, run
  `docker build --build-context repository=../.. -f src/Todo.Api/Dockerfile .`
- `scripts/pack.sh` packs every package and the template pack into `artifacts/`, which the
  repo `nuget.config` serves to in-place builds, at the version `scripts/version.sh` derives
  from the release tags. `check-pins.sh` holds every third-party version
  to the root `Directory.Packages.props`, with `PinScan.proj` reading package items out of
  every project file through MSBuild's `XmlPeek`.
- `scripts/check-template-conditions.sh` refuses a template condition that negates or joins
  symbols without parentheses around the whole, because the template engine takes a bare
  `#if !postgres` as true and reads only the first symbol of a bare join. In a C# file it
  refuses the parentheses too, because the in-place build does: a C# condition is one symbol,
  with `#else` or a computed symbol in `template.json` for the rest.
- `scripts/check-stamped-ci.sh` replays a stamp's own CI steps from its workflow file, and
  with `--breaks` seeds a compile error, a formatting violation, a failing test and a
  third-party pin and expects each to turn them red. `scripts/check-stamped-image.sh` holds a
  stamp's Dockerfile to its shape: no hand-listed project, the token on the restore step only,
  stock Microsoft base images.
- `scripts/proof.sh` records and finds a tree's proof, holding it to the combinations
  `scripts/template-combinations.sh` works out, `scripts/evidence.sh` reads that a
  record came from a successful run, `scripts/shards.sh` shares the template tests out between
  workers and puts their reports together, `scripts/packed-digests.sh` holds what one job hands
  another to what was packed, `scripts/take-pack.sh` puts a Build's pack into `artifacts/`, `scripts/release-gate.sh`, `scripts/tag-still.sh`,
  `scripts/check-candidate.sh` and `scripts/feed.sh` hold a release to its rules (`feed.sh`
  reads each nuspec as XML through `scripts/NuspecRead.proj`), `scripts/release-version.sh`
  holds every version to its normalised form, `scripts/auto-release.sh` cuts and promotes
  release candidates, and the `scripts/canary-*.sh` scripts are the canary's steps, reading and
editing a stamp's pins as XML through `scripts/PinsRead.proj` (see
  [Versions and releasing](#versions-and-releasing)). `tests/scripts/release-flow.sh` runs each
  of them against scratch git repositories with `gh`, `dotnet nuget push` and `docker` stubbed.

## Testing the template

`tests/BdeDev.Templates.Tests` takes its shape from dotnet/extensions' `test/ProjectTemplates`:
the command runners, the execution fixture and its collection and the option product do the
jobs extensions' do, under the names extensions gives them wherever
this repository's analysers allow, and are adapted from it in part
([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)). It proves the template pack this commit packed and nothing
else: run `scripts/pack.sh` first, then `dotnet test` in the project's folder.

- **Execution tests**, one class for each template, stamp every supported combination of its choice
  symbols (one stamp for a template with none), read from `template.json` and generated as their full product, with only the combinations that
  stamp the same project as another pruned, each stamped once beside that other and compared with
  it byte for byte; `--benchmarks` has one case, on the stamp with every
  other symbol set, which also runs the stamped benchmarks as a dry job, counts those that ran and fails when one of them did. The default stamp also runs its own `FloorTests` in the default layer. Stamps also start as Production without
  each setting a package requires, unset and then empty, and must exit with an error that names it before they listen;
  the settings are listed in `Infrastructure/RequiredSettings.cs`. A package whose packed assembly reads configuration,
  validates options at start or reads the environment fails a test until it is listed there, and a setting a listed
  package starts to require at boot stops the stamp that is given only the listed ones. Each case stamps from a custom hive the template is installed into from
  `artifacts/`, checks the agent files with `scripts/check-agent-files.sh`, checks that every
  `BdeDev.*` version written in a stamped project file is the version of the pack and that no
  stamped file names `BdeDevVersion`, restores and builds with warnings as errors, then stamps the
  same arguments again and fails if the stamp under test differs from it by a byte outside
  `bin/`, `obj/` and `TestResults/`. Restores read a sandbox NuGet config passed as
  `RestoreConfigFile`, which takes `BdeDev.*` from `artifacts/` and the rest from nuget.org,
  so no stamped file is edited
  and no feed token is needed: every command a case starts runs without `GITHUB_TOKEN`. Each
  restored `BdeDev.*` package is checked against the one in `artifacts/` by source and hash,
  and the sandbox drops its `BdeDev.*` packages at the start of every run, because two
  commits at the same height above a release derive the same version. The cases share one xUnit
  collection and run one at a time. Every command a case starts runs on the SDK that built
  the tests, through the `dotnet` of the runtime they run on, with MSBuild node reuse and the
  shared compiler off, and past its timeout it is killed with its whole process tree. The
  sandbox is described in
  `tests/BdeDev.Templates.Tests/Infrastructure/TemplateSandbox/README.md`.
- **The full layer** is opt-in, as extensions gates its slow project-name variants: with
  `BDEDEV_TEMPLATE_TESTS_FULL` set to `true` or `1` it replays every combination's own stamped
  CI through `scripts/check-stamped-ci.sh`, on the default stamp proves each seeded break
  turns that CI red, and builds the project names the template refuses and those it accepts.
  Without the variable those cases are reported as skipped. Its cases carry
  the trait `Layer=Full`, so the cases a default run may skip are named by the test project
  itself. It needs Docker for the stamps' Testcontainers tests.

In CI the tests run in `build.yml` after its pack, as extensions' pipeline runs its template
tests after its pack. Pull requests and pushes to `main` run the default layer. The full layer
runs on:

- the Monday schedule, unless `main`'s tree got a full-layer proof within the last day;
- a release whose tree has no full-layer proof;
- Renovate's weekly patch pull request, because its merge is what the next automatic release
  publishes, so the release finds the proof and tests nothing again;
- a pull request that carries the label `full-layer`, for the same reason before a release by
  hand. A Build reads the labels its event carried when it started, so a label added to an open
  pull request counts from the next push, or from closing and reopening it.

The Monday schedule also fails on a known advisory at any severity in the in-place templates, the
sample or a stamp the template tests made, so one that only warns in a build is seen within the
week. No other run makes that check, so an advisory with no fix yet never holds back a release.
`scripts/check-advisories.sh` reads NuGet's vulnerable-package listing of each restored solution, and
a listing it cannot read fails too.

Every run that reaches the tests uploads the `template-tests` artifact, pass or fail: a TRX file
holding each case's outcome and duration (each worker's own report, with its output, is beside it
as `template-tests-<worker>`), and the cases the tree's test project defines and
those marked `Layer=Full`, each listed by `dotnet test --list-tests`.

### Build packs once and checks side by side

`build.yml` starts with one job, `pack`. It looks for the tree's proof and, when there is none,
packs once and uploads the packages. Every other job but `advisories` waits for it, installs the pinned toolchain
and takes that pack through `.github/actions/this-pack`, whose `scripts/take-pack.sh` holds the
download to the SHA-256 digests `pack` handed over as a job output and reads the version from the
packages themselves. Those jobs also check out the commit `pack` resolved, so a branch that moves
during the run changes nothing. All of them test the same bytes on the same tree.

- `applications` runs the pin checks, the in-place templates and the sample.
- `advisories` runs on the Monday schedule alone. It waits for no other job, packs for itself and
  checks the in-place templates and the sample even when the tree is already proven, because an
  advisory can be published after the proof. The stamps are checked by the `template-tests`
  workers, so only when that run builds them.
- `release-flow` runs the script tests.
- `observability` and `discord` each run their package's suite.
- `analysers` runs the analyser and ownership suites and checks the format of the template tests.
- `template-tests` runs the template tests on several workers, three for the default layer and
  five for the full one.
- `proof` puts the workers' reports together and records the tree's proof.

A suite runs whether or not another one passed, so one red run names everything that is broken;
only a failed pack stops them, since there is then nothing to test.

The template tests are shared out by `scripts/shards.sh`. Each worker lists the cases the test
project defines, sorts them and takes every third (or fifth) one, starting from its own number.
The file `BDEDEV_TEMPLATE_TESTS_CASES` names tells the test project which cases are its own; it
reports the others as skipped, and without the variable it runs them all. Cases still run one at
a time within a worker, and no two workers share a machine.

`shards.sh merge` then takes each case's result from the one worker it was given to. It refuses
a missing or extra worker, workers that list different cases, and a case run by a worker it was
not given to. A case its own worker skipped or left out stays that way in the combined report,
which `scripts/proof.sh` then refuses as it would from a single run.

### A tree is proven once

A proof belongs to a tree, the hash of the files a commit holds, not to a commit or a branch,
because a merge to `main` lands the very tree its pull request's Build tested when `main` did
not move in between, and building that tree again proves nothing new. When every job of a Build
passes, its last job runs `scripts/proof.sh record` on the template tests' report and
upload `proof-<tree>-<layer>` (`default` or `full`) holding the tree, the commit, the layer, the
count of cases, passed and skipped, and the count of combinations built. It records nothing,
and the Build goes red, unless the report holds exactly the cases the tree's test project
defines, each once, every one passed, and, for the default layer, the skipped ones are all
marked `Layer=Full`; a full-layer proof skips none. The set of cases is read from the compiled
test project of that tree, so no list is kept by hand beside it.

That alone would trust the test project to list every combination, so the combinations are held to
a second source. `scripts/template-combinations.sh` works them out from each template's
`template.json` without the test project: the full product of its choice symbols, one empty combination for a template with none, where
combinations that give every computed symbol the same value stamp the same project and only the
one that names the most symbols is kept. The combinations that passed the build theory must be
exactly that set and, in the full layer, so must those that passed the replay of the stamp's CI.
A run that tested less than the tree asks for therefore never excuses the next one.

Every Build starts by asking `scripts/proof.sh find` for a proof of its tree at its layer (a
full proof stands for the default layer too) and, when one exists, skips every other job. A push to `main` whose tree some pull request already proved therefore costs a checkout
and one lookup. A branch that was behind `main` lands a tree no run tested, finds no proof and
gets its own Build. The Monday schedule is there to catch drift from outside the tree (the SDK, nuget.org, base images), which a proof
says nothing about once it is old. So it accepts only a full-layer proof younger than a day
(`--younger-than-days`, counted from the proof's upload): it skips the run a full-layer Build of
the same tree has just made, and since any older proof is passed over, no more than about a week
goes by without the full layer.

`scripts/evidence.sh` is the one reader of these records: it lists every page of the artifacts
with the name asked for and takes one only from a completed, successful run of this repository
(never a fork's pull request) whose workflow is the one named or calls it, so a proof made
inside a Release run counts and a proof uploaded by any other workflow does not. The release
gate and Auto release also take a record from the run they are part of, since its later jobs
read what its earlier jobs proved. A proof counts only when the record inside names the tree
and layer its name claims. Artifacts are kept 90 days; an older tree is simply built again.

### Dependency updates arrive once a week

Each merged version bump is a tree to prove and usually a release to publish, so `renovate.json`
gathers third-party updates instead of taking each as it ships. Renovate creates and updates
its branches in one window, early on Monday, and sorts what it finds into lanes:

- patches in one pull request, the group `third-party`, on the branch
  `renovate/patch-third-party`, the one `build.yml` runs the full layer for. Renovate adds the
  `patch-` itself, because `separateMinorPatch` is on;
- minors in another, the group `third-party minors`, on `renovate/third-party-minors`, so a minor
  that needs work never holds the patches back. `separateMinorPatch` keeps that true within one
  package: its patch is offered beside a newer minor, not replaced by it;
- each major only on request, from the checkbox on Renovate's dependency dashboard issue, so
  none is built before someone means to take it.

A high or critical advisory does not wait for Monday. When a Build of `main` goes red on one
(`NU1903`, `NU1904`), `.github/workflows/urgent-renovate.yml` ticks the patch and minor lanes on the
dependency dashboard issue, which Renovate reads as leave to skip its schedule, so its next nightly
run proposes them. It does so on every such red Build, since a fix may ship after the first, and leaves one
comment there for each advisory, naming the package. A pull request someone edited by hand is left
alone, because Renovate would discard the edits. The lanes' names in `renovate.json` keep to plain
letters, digits, spaces and hyphens, from which the script works out their branches. An advisory neither lane lifts, such as one on a transitive package
no parent has moved past, needs the patched version pinned by hand. A low or moderate advisory starts
nothing, and Renovate's own vulnerability pull requests are off because they ignore severity: its fix
comes with a Monday pull request.

The third-party actions in `.github/` ride the same lanes. Each names the full commit it runs, with
its version after it (`@<commit> # v4.4.0`), because a tag can be moved to other code and a commit
cannot. Renovate reads the version and moves both together. When a version's own tag is moved to
another commit it proposes nothing, since that is the change the pin is there to refuse.
`tests/scripts/release-flow.sh` fails on an action written any other way.

`xunit.v3` and `xunit.v3.extensibility.core` release together, so a rule groups them wherever no
lane does. `BdeDev.*` pins are never proposed here, since `scripts/pack.sh` derives them, and the
next .NET major is held until `mise.toml` names it.

## Observability settings

Settings are environment variables, as a compose file or a manifest passes them. The package
reads the keys below through `IConfiguration` (so `appsettings.json` can carry a default for them
and the environment wins) and hands the log sink the endpoint and the resolved service name;
the sink reads the rest from the process environment itself.

| Key | Default |
| --- | --- |
| `OTEL_SERVICE_NAME` | the application name |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | the exporters' own default (gRPC to `localhost:4317`) |
| `OTEL_EXPORTER_OTLP_TIMEOUT` (`OTEL_EXPORTER_OTLP_LOGS_TIMEOUT` for logs only) | the package's own, per export request; see below |
| `LOG_LEVEL` | `Information`; one of `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical` (also `Verbose`, `Info`, `Warn`, `Fatal`; any case); anything else stops the host at start |

`OTEL_EXPORTER_OTLP_PROTOCOL` and `OTEL_RESOURCE_ATTRIBUTES` (`service.namespace` and the
rest) are read from the environment, by the log sink and by the OpenTelemetry SDK for traces and
metrics; the package does not read them from configuration, so set them in the environment.
Batching is the sink's and the SDK's own default.

`LOG_LEVEL` applies to every category, the framework's included: at `Debug` the framework's
own Debug lines are exported too.

The package's export timeout (`packages/BdeDev.Observability/ObservabilityExtensions.cs`) is
short on purpose: shutdown disposes the three exporters in turn, each costing up to one
timeout against a collector that accepts connections and never answers, so a host stops in
about three timeouts.

A service does not trace its own telemetry: the log sink's HTTP handler propagates no trace
context, so the HTTP client instrumentation starts no span for a log export.

## Discord bot settings

`AddDiscordBot` reads these keys through `IConfiguration` (`Discord__Token` as an environment
variable) and checks them when the host starts, so a bot missing one it needs stops at boot with
an error naming the key. Give the token as the environment variable, never in a file you commit.

| Key | Default |
| --- | --- |
| `Discord:Token` | none; the host does not start without it |
| `Discord:GuildId` | none; the host does not start without it while `Discord:Registration` is `Guild` |
| `Discord:Registration` | `Guild`; one of `Guild`, `Global`, `Off` |

`Discord:Registration` says where a starting bot registers its commands: in the one guild
`Discord:GuildId` names, in the application's global list, which registering replaces whole, or
nowhere. The default is one guild because an application's global commands are shared by every
guild it is installed in. A value that cannot be read stops the host too, with an error that names the
key and never prints the value, in case it is a token under the wrong key.

An application with an **Interactions Endpoint URL** set in Discord's developer portal gets its commands and
clicks there and none over the gateway, so a bot on it registers its commands, reads as ready and never
hears a person. The bot reads its application's record once it is connected and writes one Warning when the
field is set. Readiness stays as it is, because the connection is sound and a restart would not help.

A bot maps `MapHealth` and calls no `UseHttpFloor`: it answers nothing but the two probes, which take no input
and have no request rate even behind the floor. A bot that serves routes of its own needs `AddApi` and the
floor like any other service.

Call `AddDiscordBot` once and declare every module in it; a second call is refused. Interaction handlers an
app adds to NetCord itself, for a context type of its own, are outside the package.

NetCord's own settings (`ConfigureDiscordGateway`, `ConfigureApplicationCommands`,
`ConfigureComponentInteractions`) can be set before or after `AddDiscordBot`. The package applies its
own last: it wraps the REST transport and gateway connection the app chose, so token redaction, spans
and acknowledgement tracking stay, and it alone decides command registration, when the bot connects
and what answers a failure. A REST logger the app sets is replaced by one that writes to the
host's logging, because NetCord hands it addresses with the tokens in them.

A person whose command or click fails reads one generic sentence and the trace id; a person a
precondition refuses reads that precondition's own message, so write it for them.

### What a failure leaves in telemetry

A failed interaction is recorded, on its span and in one Error log line, by the exception's type, its
stack trace frames and the types of its causes. The exception's message is left out, and so is each
cause's, because a message can quote what a person typed, in a form no search would recognise. In its
place the record says that it was left out and how to allow it. The span also has the ids of the
interaction, person, guild and channel, and the calls the handler made are its child spans, so the
trace id a person quotes still leads to what happened.

Allow the messages of a type whose text never quotes a person, one you wrote yourself for example:

```csharp
builder.AddDiscordBot(bot => bot
    .Commands<PollCommands>()
    .AllowExceptionMessages<PollClosedException>());
```

- It covers that exact type. A type derived from it needs its own line, so allowing `Exception` allows
  only a plain `Exception`.
- Each cause is judged by its own type, whatever the exception around it is. An allowed message is
  recorded as written, so a type that copies its cause's message into its own should not be allowed.
- `AggregateException` and types derived from it are refused, because their message repeats those of
  their causes. Allow the causes' types instead.
- The bot's token and the interaction's token are removed from an allowed message.

The same rule holds for every exception `AddDiscordBot` or NetCord's clients log: a request to Discord
that failed, a refused command registration, a connection that failed or dropped, an event handler the
app added to the gateway client itself. The codes that say what went wrong stay, as fields and in the
line: the HTTP status, Discord's error code, the socket's error and the gateway's close code. A line the
app logs and the address of a call a handler makes to another service are the app's own, and are
recorded as it wrote them.

When the host stops, the bot closes its connection first, so it takes nothing new, and then waits for the
handlers still running, so each person gets an answer and each trace is exported. The wait ends with the
host's shutdown timeout, and a warning counts the handlers left behind.

### Testing a Discord bot

A bot's tests give their own `Program` to `ApiFixture` and point it at a `FakeDiscord`, which
sends what a person would do and records every request the bot makes:

```csharp
public sealed class BotFixture : ApiFixture<Program>
{
    public FakeDiscord Discord { get; } = new();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Discord.Dispose();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseDiscord(Discord);
    }
}

var poll = await fixture.Discord.AnswerToAsync(await fixture.Discord.SlashCommandAsync("poll"));
var close = poll.Components.Single(button => button.Label == "Close");
var closed = await fixture.Discord.AnswerToAsync(await fixture.Discord.ButtonAsync(close.CustomId));
Assert.Contains("Closed", closed.Text);
```

Discord refuses a bot's whole command list when one name or description breaks its limits, and the bot
runs on without its new commands. The fake does the same, and then every interaction a test sends throws,
naming the command and the limit.

`ReplyToAsync` returns the bot's first answer, a deferral included; `AnswerToAsync` returns the
first one that shows a person something. `RepliesTo` holds every answer to one interaction,
`ChannelMessages` what the bot posted in a channel by itself, and `Requests` everything.

## Versions and releasing

No file in the repository names the version of the `BdeDev.*` packages: the release tags
do. Every package and the template pack share one version, so a stamp's pins move together.
`scripts/pack.sh` asks `scripts/version.sh` for it, which reads the tags with git alone, so
deriving a version needs no tool to install or keep current, and writes the answer to
`artifacts/version.props`:

- on a commit that carries a release tag `v<version>`, the tag's version, stable or release
  candidate alike; with a release candidate and the stable tag on the same commit, the stable
  one, which is the higher version;
- on any other commit, a prerelease that no tag names and that sorts above the nearest
  release tag, counting the commits since it as the height: `<next patch>-alpha.0.<height>`
  after a stable tag, `<candidate>.<height>` after a release candidate;
- in a clone that cannot see the release tags (none fetched, or history that stops short of
  the last one), no version: the pack fails and says what is missing, because a default
  version would publish or test packages nobody can place. Every job in the workflows that
  packs checks out with `fetch-depth: 0` for that reason.

Every package packs at that version, and the template pack writes it as a literal over
`$(BdeDevVersion)` in every file of every template under `templates/` that names it, so a
stamp pins exactly the pack it came from and never names the property, and a new template
needs no change to the pack's project file. The repository's own projects, the in-place
template and the sample read `artifacts/version.props` through `BdeDevVersion.props`, which no
stamp carries; a build or pack started before `scripts/pack.sh` has run stops with an error
that says to run it. The same file has them restore into the checkout's own `obj/packages/`,
whatever `NUGET_PACKAGES` says, and each pack first deletes the `BdeDev.*` packages there:
two commits at the same height above a release derive the same version, so from a folder that
checkouts share, or that keeps an earlier pack, a restore would take the other copy.

A release is two tags on one commit of `main`, and nothing is uploaded by hand: first a
release candidate `v<version>-rc.<n>`, then, once the candidate's canary is green, the
release `v<version>`. The candidate is a real package on the feed, so the consumer checks run
against what will become the release before any stable stamp can take it.

Each tag push runs `release.yml`. Its gate (`scripts/release-gate.sh`) checks out the
qualified `refs/tags/<tag>` and fails unless the tag is `v<major>.<minor>.<patch>` or
`v<major>.<minor>.<patch>-rc.<n>` in normalised form (no leading zero, checked by
`scripts/release-version.sh`), is on the commit checked out and that commit is on `main`. It
resolves that commit once, and every later job checks out that commit, never the tag's name,
so all of them work on one tree. For a release it also fails unless a candidate of the same
version on the same commit has a green canary from the Release run that published that
candidate: the canary records the version, tag, commit and run it was given, and the gate reads
that record back. So a release is never the first thing a stamp from the feed sees. The gate
then asks for the tree's full-layer proof: when one exists no test runs before `publish`; when
none does, the whole of `build.yml` runs with the full layer first, and its proof serves the
release that follows.

Two jobs then take the release from source to feed, because building runs third-party code
(analysers and MSBuild targets out of NuGet packages, and the toolchain) and publishing needs a
token that can write packages. No job does both.

`pack` checks out with no git credentials left on disk, holds a token that can only read the
repository, and passes it to no step that builds. It packs at exactly the version of the tag
that started the run (`scripts/pack.sh out/release v<version>`), whatever other tags the commit
carries, uploads the packages as an artifact of the run, and hands the SHA-256 of each to the
next job as a job output, which a change to the artifact cannot reach.

`publish` holds `packages: write`, and restores, builds and packs nothing. It takes no toolchain
action either; it uses the .NET SDK the hosted runner carries. `scripts/packed-digests.sh check`
first fails unless the download is, file for file and byte for byte, what `pack` packed. Every
other check runs after that, in this job, so what is checked is what is pushed and no build code
runs in between:

1. `scripts/feed.sh check-set` reads every nuspec and fails unless the folder holds exactly the
   packages the tree packs, each at that version. Here and in every comparison below, a package
   whose archive holds a path twice (in any case or encoding), a link, or anything but plain
   files is refused before it is unpacked.
2. For a release, `scripts/check-candidate.sh` holds every package against its candidate on the
   feed: the same files both ways, each compared byte for byte, except in the places that carry
   the package's own version, where only that version may differ. Those places are the nuspec's
   `<version>` and its `BdeDev.*` dependency versions, the `BdeDev.*` pins of each template's
   `Directory.Packages.props`, and the `<version>` of the `.psmdcp`, which are all a real
   candidate and its release differ by. The nuspec is read as XML, the attributes of
   `<metadata>` included, with whitespace inside values kept, and both packages must name the
   commit checked out.
3. `scripts/tag-still.sh` checks the tag still points at the commit the gate resolved, so a tag
   moved before that moment publishes nothing. It is one check, not a lock: a tag moved after it
   does not stop the push.
4. `scripts/publish.sh` reads again whether a newer release supersedes this one, then
   `scripts/feed.sh push` pushes the packages one after another. When one is already on the feed
   at that version, it fetches it and accepts it only if it holds the same content.
5. `scripts/feed.sh verify` fetches every package back from the feed and holds it against what
   was pushed.

Reading a nuspec is the one use these checks make of MSBuild. `scripts/NuspecRead.proj` names no
SDK, imports nothing and references no package: it runs the `XmlPeek` task that ships in the
SDK, so it belongs in `publish`, beside the push it guards.

A push that stops part way leaves the packages already pushed on the feed. "Re-run failed jobs"
finishes it: `pack` has succeeded, so its artifact and digests are used again, and the packages
already there are recognised as the same. Packing again for the release is a minute with no test;
it is done rather than renaming the candidate's packages because the template's pins carry the
version written at pack time.

Only once every package is verified does the run call `consumer.yml` with the version, tag and
commit it published. The canary installs exactly that version from a NuGet config that holds the feed alone (waiting for the feed to index it) and,
when every job passes, uploads `canary-<version>`. The GitHub Release (a prerelease for a
candidate) is written last, only once the canary is green, so a tag with every package on the
feed and a GitHub Release is a finished release. Pre-1.0 releases go to GitHub Packages; 1.0
moves to NuGet.org.

A stamp pinned at a release is never offered a candidate: Renovate does not propose an
unstable version to a dependency whose current version is stable (`ignoreUnstable`, its
default). The canary checks it on every candidate: it makes every `BdeDev.*` pin of a fresh
stamp stale, runs Renovate with a JSON report, and fails unless every `BdeDev.*` pin of the
stamp's `Directory.Packages.props`, read as XML, was looked up cleanly in that file's own entry
of the report, and none was offered a prerelease. On a candidate, each pin whose package already
has a release on the feed must also move on the grouped branch; a package the candidate
releases for the first time has no release to move to, since Renovate offers no unstable
version, and Renovate resolves its pin to nothing. That passes only when the report shows the feed
answered for the package and the feed's package API lists its versions, none of them a release.
For a release every pin must move to exactly the installed version, or, for a package whose only
release it is on the feed's package API, already resolve to it.

`auto-release.yml` judges each push to `main` (`scripts/auto-release.sh cut`): when every
commit that touches what a consumer receives since the last release came from a pull request that
looks like Renovate's (a `renovate/` branch of this repository on which every commit GitHub lists
names Renovate's author address), it tags
the next patch's `rc.1` on the commit it judged, pushes that tag and nothing else, and
publishes the candidate through `release.yml` in the same run. When that candidate's canary in
this run is green, the `promote` job (`scripts/auto-release.sh promote`) checks the candidate is
on the commit the run judged and reads the canary's record from this run, tags the release on
the same commit and publishes it through `release.yml`, still in the same run. The cut, the
candidate, the promotion and the release share one run and one concurrency group, so a merge
that lands meanwhile waits and is judged against the release that just landed. Auto release
promotes nothing it did not cut. A hand change or a change to tooling alone cuts nothing. A change
to the workflows, the release scripts or the toolchain is not judged, though the next automatic
release is built with it.

A tag is a finished release once every package its own commit packs is on the feed at its
version and its GitHub Release exists. Before it cuts, Auto release fails the run, naming what it
found, whenever a release is half-finished: the newest release tag it can reach is not finished
(some packages missing, none published, or no GitHub Release because its canary did not pass);
the judged commit carries a candidate with packages on the feed that was never promoted; or
the next version is already tagged and unfinished. A finished release of any higher version on a
commit that descends from the judged one supersedes the run, which then declines before it
looks at candidates. Every irreversible push checks the same rule again itself, from tags and
feed state read fresh at that moment: `promote` just before it pushes the release tag, and
`scripts/publish.sh` in the publish step just before the stable packages are pushed, because
"Re-run failed jobs" reuses the outputs of jobs that already succeeded. When a newer release's
state cannot be read, the push stops, so re-running the failed jobs of an older run never ships
an obsolete release. A candidate number that published nothing is passed over for the next one.

A failed release run stays red, and Auto release ends it with a `summary` job that names the
unfinished state and the hand step. The fix is "Re-run failed jobs" on that run while that failed
attempt is its latest and the run is under 30 days old, since GitHub allows re-runs only within
30 days; otherwise it is the next release cut by hand. Local prerelease versions from
`scripts/version.sh` may still count from an unfinished tag, since they never reach the feed.

The pipeline trusts the repository's writers: its owner, Renovate and these workflows. It
guards against their accidents, not against them, because anyone who can push here can change
the workflows that would do the guarding. So it does not defend against a forged proof or
canary artifact, a release tag moved by hand, a release candidate pushed by hand to look like
Auto release's, or a commit that forges Renovate's author: an address in a commit is a claim, and
GitHub lists no more than 250 commits of a pull request.

It trusts build code less. An analyser or an MSBuild target from a package never runs beside a
token that can write, so it cannot publish anything itself. It can still change what is packed,
and the comparison with the candidate shows only that both packs came out the same, so a release
is still only as sound as the dependency updates merged into it.

By hand, for anything that is not Renovate's work alone:

```bash
git switch main && git pull
git tag v<version>-rc.1 && git push origin v<version>-rc.1
```

and once that Release run is green, its canary included, on the same commit:

```bash
git tag v<version> v<version>-rc.1 && git push origin v<version>
```

A person tags because only a person can judge a change that is not a dependency update, and a
person promotes a candidate they cut because Auto release promotes only its own. A red
candidate is fixed on `main` and cut again as the next `rc.<n>`.

## Working on the template

Clone the repository with its tags, because the version comes from them, and open it in its
devcontainer, or install [mise](https://mise.jdx.dev) and Docker on Linux. Then, with no token:

```bash
mise trust && mise install
mise run test      # packs, then tests the packages, the in-place templates and the sample
```

The toolchain is named in one place, `mise.toml` with `mise.lock`. The devcontainer
(`.devcontainer/`) installs it when it is created. The CI jobs that build this checkout
(`build.yml`, and `pack` in `release.yml`) take the same pin through `.github/actions/toolchain`, which fails
a job whose `dotnet` is any other SDK (`scripts/check-toolchain.sh`). SDKs install isolated,
because `dotnet` runs the newest SDK it can see and a newer one beside the pinned one would
take over. The consumer workflows (`consumer.yml`, `benchmarks.yml`) take the newest SDK of
the same .NET major through `setup-dotnet` on purpose, a major `scripts/check-dotnet-major.sh`
holds to the one `mise.toml` names: they stamp from the feed the way a consumer's machine
would, so drift within the major shows there first. The Testcontainers fixtures need Docker,
which the devcontainer carries. In-place builds and the sample take `BdeDev.*` from
`artifacts/` and nowhere else, by the source mapping in their `nuget.config` (run
`scripts/pack.sh` first), so `GITHUB_TOKEN` is only needed there when stamping a consumer project
that restores from the feed. `mise run test` writes a JUnit report per suite to the folder
`JUNIT_DIR` names, when it names one.

## Security and licence

Report a vulnerability privately, as [SECURITY.md](SECURITY.md) describes.

The source and every `BdeDev.*` package are under the [MIT licence](LICENSE), and each package
carries its text. The files `dotnet new` writes into your project are yours to license as you like,
with no notice to keep; [GENERATED-PROJECTS.md](GENERATED-PROJECTS.md) gives that permission. What
this repository adapts from elsewhere is in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
