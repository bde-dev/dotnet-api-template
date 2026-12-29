# Security

## Reporting a vulnerability

Report it privately through GitHub: open this repository's **Security** tab and choose
**Report a vulnerability**. Please do not open a public issue for it.

Say which package or template it affects, the version, and how to reproduce it. A failing
test or a stamped project that shows the problem is the quickest route to a fix.

## Supported versions

The pack is pre-1.0. Fixes go into the next release, and older versions are not patched. How a
project takes a fix depends on where it is:

- **In a `BdeDev.*` package:** bump every `BdeDev.*` pin to the latest release.
- **In a file the template wrote** (source, `Dockerfile`, `compose.yaml`, the CI workflow,
  scripts, `nuget.config`): a bump does not touch it, so change it by hand in each project. A
  fresh stamp of the fixed version, made with the same name and options, shows what differs.

## What counts

- The `BdeDev.*` packages and the code a stamp starts with.
- This repository's workflows and release scripts.

## What does not

- **Todos shared between callers.** With `--auth jwt` every caller must hold a valid token, but the
  example todos have no owner and every caller sees the same ones. Without it every route is
  anonymous. A service that keeps data for its callers has to declare who owns it.
- **What `BdeDev.Ownership` says it leaves out.** It does not check an owner written by
  `ExecuteUpdate`, a parent moved to another owner while a save on its children is in flight, or
  SQL that is not a query over the entity.
- **The local development setup.** The Postgres password in `compose.yaml` and
  `appsettings.Development.json` is a default, not a secret, and Compose serves plain HTTP. It
  publishes its ports on `127.0.0.1` only.
