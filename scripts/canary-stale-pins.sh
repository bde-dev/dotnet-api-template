#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "canary-stale-pins: $1" >&2
  exit 1
}

[[ $# -eq 1 ]] || {
  echo "usage: scripts/canary-stale-pins.sh <Directory.Packages.props>" >&2
  exit 2
}
[[ -f "$1" ]] || fail "no $1"
props="$(realpath "$1")"
reader="$(dirname "$(realpath "$0")")/PinsRead.proj"
stale="$(dotnet msbuild "$reader" -nologo -getProperty:StaleVersion)" || fail "could not read the stale version from $reader"
[[ -n "$stale" ]] || fail "$reader names no stale version"

own_pins() {
  local json
  json="$(dotnet msbuild "$reader" -nologo -t:Read -p:PinsFile="$props" -getItem:PinId -getItem:PinVersion)" ||
    fail "could not read $props as XML"
  jq -r '[.Items.PinId[]?.Identity] as $ids | [.Items.PinVersion[]?.Identity] as $versions
    | range(0; $ids | length) | "\($ids[.])\t\($versions[.] // "")"' <<<"$json" || fail "MSBuild returned no pins for $props"
}

before="$(own_pins)"
count="$(sed '/^$/d' <<<"$before" | wc -l)"
((count > 0)) || fail "$props pins no BdeDev.* package, so there is nothing to make stale"

dotnet msbuild "$reader" -nologo -v:quiet -t:Stale -p:PinsFile="$props" >/dev/null ||
  fail "could not write $stale into the BdeDev.* pins of $props"

after="$(own_pins)"
[[ "$(cut -f1 <<<"$after")" == "$(cut -f1 <<<"$before")" ]] || fail "$props pinned other BdeDev.* packages after the edit than before"
others="$(awk -F'\t' -v stale="$stale" '$2 != stale' <<<"$after")"
[[ -z "$others" ]] || fail "these BdeDev.* pins are not at $stale: $others"
echo "canary-stale-pins: $count BdeDev.* pins in $props at $stale"
