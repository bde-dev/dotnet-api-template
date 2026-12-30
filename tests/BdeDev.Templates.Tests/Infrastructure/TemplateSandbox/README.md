# Template test sandbox

This folder is copied to `tests/BdeDev.Templates.Tests/bin/Sandbox/<short name>/` for each template,
`bde-webapi` for one, at the start of its execution tests, so each stamp is built away from this repository's
own build files.

- `nuget.config` is the only NuGet configuration a stamp's restore reads. The tests pass it as
  `RestoreConfigFile`, because a stamp carries its own `nuget.config` pointing at the feed and a
  consumer's stamp must stay byte for byte what `dotnet new` wrote. It takes `BdeDev.*` from
  `LOCAL_SHIPPING_PATH` (the repository's `artifacts/`) and everything else from nuget.org.
- `projects/Directory.Build.props` and `projects/Directory.Build.targets` are empty, so nothing
  above a stamp reaches its build.
- `.editorconfig` is a root, so no editor settings above a stamp reach it.

The tests also create `install/` (the custom template hive), `projects/` (the stamps under test)
and `references/` (stamps that are only compared, never restored: a fresh one of each stamp under
test, and each pruned combination beside the one it stands for).
Restores go to `bin/Sandbox/packages/`, whose `BdeDev.*` folders are deleted at the start of every
run, because two commits at the same height above a release derive the same version.

## Debugging a stamp

Nothing here is cleared until the next run starts, so a failed case's stamp can be built by hand.
Run `scripts/pack.sh` first, then from the stamp's folder:

```sh
export LOCAL_SHIPPING_PATH="$(git rev-parse --show-toplevel)/artifacts"
export NUGET_PACKAGES="$(git rev-parse --show-toplevel)/tests/BdeDev.Templates.Tests/bin/Sandbox/packages"
export RestoreConfigFile="$(git rev-parse --show-toplevel)/tests/BdeDev.Templates.Tests/bin/Sandbox/bde-webapi/nuget.config"
dotnet restore
dotnet build --no-restore -warnaserror
```
