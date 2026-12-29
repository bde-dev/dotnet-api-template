#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

fail() {
  echo "take-pack: $1" >&2
  exit 1
}

[[ $# -eq 2 ]] || { echo "usage: scripts/take-pack.sh <downloaded pack> <digests scripts/packed-digests.sh write printed>" >&2; exit 2; }
packages="$1/out/build"
props="$1/artifacts/version.props"

scripts/packed-digests.sh check "$packages" "$2"
[[ -f "$props" ]] || fail "$1 holds no artifacts/version.props, so the version packed is not known"
version="$(sed -nE 's|^ *<BdeDevVersion>([^<]+)</BdeDevVersion>$|\1|p' "$props")"
[[ -n "$version" && -f "$packages/BdeDev.Templates.$version.nupkg" ]] || fail "version.props says '$version', which is not the version of the template pack in $packages"

mkdir -p artifacts
rm -f artifacts/*.nupkg
cp "$packages"/*.nupkg "$props" artifacts/
echo "take-pack: artifacts/ holds this Build's pack, $version"
