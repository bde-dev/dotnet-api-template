#!/usr/bin/env bash
# Pack every opinion package and the template pack into one folder (default: artifacts/).
#
#   scripts/pack.sh              # -> artifacts/, which the repo nuget.config serves to in-place builds
#   scripts/pack.sh out/release  # CI packs here before pushing to the feed
set -euo pipefail
cd "$(dirname "$0")/.."

out="${1:-artifacts}"
version="$(scripts/version.sh "${2:-}")"
mkdir -p artifacts "$out"
rm -f artifacts/*.nupkg

rm -rf obj/packages/bdedev.*

# Everything packs into artifacts/ first: the library packages restore BdeDev.Build
# from there (repo nuget.config), so Build must be packed and present before them.
build_rules=packages/BdeDev.Build/BdeDev.Build.csproj
dotnet pack "$build_rules" -c Release -o artifacts --nologo
for proj in packages/*/*.csproj; do
  [[ "$proj" == "$build_rules" ]] && continue
  dotnet pack "$proj" -c Release -o artifacts --nologo
done
dotnet pack BdeDev.Templates.csproj -c Release -o artifacts --nologo

if [[ "$(realpath "$out")" != "$(realpath artifacts)" ]]; then
  cp artifacts/*.nupkg "$out"/
fi

echo
echo "pack: $version"
ls -1 "$out"/*.nupkg
