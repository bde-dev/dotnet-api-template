# DiscordBotTemplate

A .NET Discord bot stamped from `bde-discordbot`. This page carries the shape of the codebase that the build cannot check. Each convention names what enforces it: a test by class name or a command.

## Style authority

The build is the style authority. `BdeDev.Build` and `.editorconfig` make every rule a build error, so write the code, run the commands below, and fix what they report. This page restates none of those rules.

## Commands

```bash
dotnet build                          # warnings are errors
dotnet format --verify-no-changes     # exit 0 or the change is not done
dotnet test --solution DiscordBotTemplate.slnx
docker compose up --build             # the bot and the OTel collector
```

These need the .NET 11 SDK, and Docker with Compose for the last one. The tests need neither Docker, nor a token, nor a connection to Discord.

Restoring `BdeDev.*` packages, in the image build as well, needs `GITHUB_TOKEN` in the environment: a classic personal access token of any GitHub account with `read:packages` and no other scope. `nuget.config` reads it from there and never holds it. Set it without showing it:

```bash
printf 'GitHub token (read:packages only): '; read -rs GITHUB_TOKEN; echo; export GITHUB_TOKEN
```

## Running it

The bot needs two values of yours, a bot token and a server id:

1. In the Discord developer portal, create an application. On its Bot page, Reset Token makes a token and shows it once, so keep it somewhere safe such as a password manager. Its General Information page gives the application id.
2. Invite it to a server you manage, with your application id in this address: `https://discord.com/oauth2/authorize?client_id=APPLICATION_ID&scope=bot+applications.commands`
3. Copy the server's id: turn on Developer Mode in Discord's Advanced settings, then right-click the server.

The token is the bot: whoever holds it can act as it. It goes in the environment and never in `src/DiscordBotTemplate/appsettings.json`, `src/DiscordBotTemplate/appsettings.Development.json`, `src/DiscordBotTemplate/Properties/launchSettings.json` or any other tracked file. If one leaks, Reset Token on the Bot page makes a new one and stops the old one working.

Give both to Compose, which reads them from the shell or from an untracked `.env` beside `compose.yaml`:

```bash
printf 'Discord bot token: '; read -rs DISCORD_TOKEN; echo; export DISCORD_TOKEN
export DISCORD_GUILD_ID=000000000000000000
docker compose up --build
```

Then type `/ping` in the server and press the button. The collector prints the traces, metrics and logs of both.

If Discord says the application did not respond, look at Interactions Endpoint URL on the application's General Information page. A new application has none set, but an old one may, and then Discord sends every command and click there instead of to this bot. Clear it. The bot logs a Warning at start while it is set.

To run the bot outside Compose, start the collector and pass the same two values under the names the bot binds. `dotnet run` does not read `.env`, so they have to be set in this shell, as above:

```bash
docker compose up -d collector
Discord__Token="$DISCORD_TOKEN" Discord__GuildId="$DISCORD_GUILD_ID" dotnet run --project src/DiscordBotTemplate
```

A bot started without one of them stops at once with an error naming the setting. A token Discord refuses is one Error line, and the bot stays up, unhealthy and offline until it is restarted with another.

Until the bot has connected to Discord, `/health/ready` answers 503 and a probe of it writes an Error line saying the bot holds no ready session. A few of those at start are normal; if they go on, the bot is not connected.

## Layout

- `src/DiscordBotTemplate/Program.cs` wires the bot with one call per concern, each from a `BdeDev.*` opinion package that carries the library and its wiring; this bot configures no third-party library itself.
- `src/DiscordBotTemplate/Features/<Area>/` holds one folder per thing the bot does: its command, its buttons and the messages they share.
- `tests/DiscordBotTemplate.Tests/` mirrors those folders.

## Handlers

- A handler is a method on a sealed module class, declared once in `AddDiscordBot` in `src/DiscordBotTemplate/Program.cs`. A module that is not declared there never runs, and nothing at build time notices. Enforced: the test each handler is given.
- Discord waits three seconds for a first answer. Work that can take longer answers with a deferral first and edits it when done; the skill shows how. By hand: the span of a late one is tagged `discord.interaction.acknowledgement.late`.
- A button carries what it needs in its custom id, after a colon, so it still works after a restart. The id is at most 100 characters and anyone who can see the message can press it, so a handler checks who pressed it when that matters. By hand.
- To add one, follow `.claude/skills/add-handler/SKILL.md`.

## What the package does for a handler

Write none of this in a handler:

- **A trace.** Every command, button, select menu and modal runs in its own root span, with the ids of the person, server and channel, and the calls it makes as child spans.
- **A failure reply.** Let an exception escape: the person reads one plain sentence and the trace id, and the log gets one Error line in that trace.
- **Command registration.** On start the commands are registered in the one server `Discord:GuildId` names. `Discord:Registration` set to `Global` registers them everywhere instead, replacing the application's whole global list; `Off` registers nothing.
- **A clean stop.** A stopping bot takes nothing new and waits for the handlers still running, up to the host's shutdown timeout of 30 seconds. A platform that kills the container sooner cuts that short, and the people waiting get no answer: Docker allows 10 seconds unless told otherwise, which is why `compose.yaml` sets `stop_grace_period`. Wherever this bot runs, give it a grace period longer than the shutdown timeout.

An exception's message is left out of traces and logs, because it can quote what a person typed. `AllowExceptionMessages<TException>()` in the `AddDiscordBot` call lets one exact type's messages in; allow only a type whose text never quotes a person.

A precondition that refuses someone is not a failure: they read its own message, so write it for them.

## Running it for real

The bot connects out to Discord's gateway, so it needs no public address, no inbound route and no published port. It serves `/health/live` and `/health/ready` on port 8080 for the platform that runs it; ready means it holds a session on the gateway, as of the last second. Enforced: `HealthTests`. Run one instance per token: a second one answers every interaction too.

It calls no `UseHttpFloor`, which protects a service strangers can call, because it serves nothing but those two probes. A bot given a route of its own needs `AddApi` and `UseHttpFloor` from `BdeDev.Api` first.

`compose.yaml` is for one machine, not a deployment. It publishes one port, the collector's, on `127.0.0.1`, for a bot run outside Compose.

## Adding a dependency

This bot pins no third-party package. `Directory.Packages.props` holds the `BdeDev.*` opinion packages at one version, plus the entries in `.config/pin-exceptions.tsv`, each with the reason no package can carry it: `xunit.v3`, whose build targets turn whichever project references it into a test executable. A library this bot needs arrives through an opinion package, on one path:

1. Propose it in the bde-dev/dotnet-api-template repository, as an issue or a pull request. The library goes into the opinion package for the concern it serves, together with the wiring that uses it. A concern no package covers gets a new `BdeDev.*` package there, and a `BdeDev.Testing.*` package beside it when its tests need fixtures.
2. That repository pins the library's version once, in its own central `Directory.Packages.props`.
3. The release that carries it reaches this bot as a `BdeDev.*` bump, and every later update of the library arrives the same way.

That repository may say no, and a release takes time. Until one carries the library, it goes on this bot's exception list with that as its reason: a pin in `Directory.Packages.props`, a reference with no version, and a line in `.config/pin-exceptions.tsv` holding the id, a tab and the reason. Its wiring and its updates are then this bot's own.

Enforced: `scripts/check-pins.sh`, which `.github/workflows/ci.yml` runs before restore and which reads MSBuild's evaluation of every project and fails on a pin that is neither `BdeDev.*` nor listed, a pin outside `Directory.Packages.props`, or a version on a reference.

A known advisory on any package in the graph, direct or transitive, fails the build when it is high or critical (`NU1903`, `NU1904`) and is a warning when it is low or moderate (`NU1901`, `NU1902`). Take the `BdeDev.*` bump that carries the patched version. Until one does, pin the patched version of the package the advisory names, on this bot's exception list as above, and remove the pin when the bump arrives. Turning the audit down or suppressing the advisory fails the build. Enforced: `BdeDev.Build` (`BDE0023`).

## Taking a new version

Move every `BdeDev.*` pin to the same version and build; each rule's error says what to change. `renovate.json` groups the pins into one pull request, but only when a Renovate instance runs on this repository, with a host rule for `nuget.pkg.github.com` that holds a `read:packages` token. Without one, bump by hand.

A bump changes the packages only. The files this project was stamped with (its source, `src/DiscordBotTemplate/Dockerfile`, `compose.yaml`, `.github/workflows/ci.yml`, `scripts/check-pins.sh`, `nuget.config`) never move with it, so a fix to one of them, a security fix included, is made here by hand. A fresh stamp of the new version, cut with the same name, shows what differs.

## Tests

- Tests run the real bot in process through `BotFixture` in `tests/DiscordBotTemplate.Tests/Infrastructure/BotFixture.cs`, against a `FakeDiscord` that does what a person would and records every answer. They join `[Collection(BotHost.Name)]` to share one bot.
- One `FakeDiscord` serves one bot. A test that breaks the connection starts a bot of its own, as `HealthTests` does.
- `AnswerToAsync` waits for the first answer that shows something, so it skips a deferral. Its `Text` holds every word the person reads, button labels included, one line for each part.
