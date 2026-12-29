#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "canary-pins-at: $1" >&2
  exit 1
}

[[ $# -eq 2 ]] || {
  echo "usage: scripts/canary-pins-at.sh <Directory.Packages.props> <version>" >&2
  exit 2
}
[[ -f "$1" ]] || fail "no $1"
props="$(realpath "$1")"
version="$2"
reader="$(dirname "$(realpath "$0")")/PinsRead.proj"

json="$(dotnet msbuild "$reader" -nologo -t:Read -p:PinsFile="$props" -getItem:PinId -getItem:PinVersion)" ||
  fail "could not read $props as XML"
pins="$(jq -r '[.Items.PinId[]?.Identity] as $ids | [.Items.PinVersion[]?.Identity] as $versions
  | range(0; $ids | length) | "\($ids[.])\t\($versions[.] // "")"' <<<"$json")" || fail "MSBuild returned no pins for $props"
[[ -n "$pins" ]] || fail "$props pins no BdeDev.* package"
echo "$pins"
others="$(awk -F'\t' -v version="$version" '$2 != version' <<<"$pins")"
[[ -z "$others" ]] || fail "these BdeDev.* pins of $props are not at $version: $(paste -sd';' - <<<"$others")"
echo "canary-pins-at: all $(wc -l <<<"$pins") BdeDev.* pins of $props are at $version"
