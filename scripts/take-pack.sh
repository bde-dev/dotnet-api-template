#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "take-pack: $1" >&2
  exit 1
}

[[ $# -eq 2 ]] || { echo "usage: scripts/take-pack.sh <downloaded pack> <digests scripts/packed-digests.sh write printed>" >&2; exit 2; }
packages="$(realpath "$1")" || fail "$1 is not a folder"
cd "$(dirname "$0")/.."

scripts/packed-digests.sh check "$packages" "$2"
template="$(find "$packages" -name 'BdeDev.Templates.*.nupkg' -printf '%f\n')"
[[ -n "$template" && "$template" != *$'\n'* ]] || fail "$packages holds no template pack, or more than one, so the version packed is not known"
version="${template#BdeDev.Templates.}"
version="${version%.nupkg}"

mkdir -p artifacts
rm -f artifacts/*.nupkg
rm -rf obj/packages/bdedev.*
cp "$packages"/*.nupkg artifacts/
scripts/version-props.sh "$version"
echo "take-pack: artifacts/ holds this Build's pack, $version"
