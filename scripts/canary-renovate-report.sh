#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "canary-renovate-report: $1" >&2
  exit 1
}

[[ $# -eq 3 ]] || {
  echo "usage: scripts/canary-renovate-report.sh <renovate report.json> <installed pack version> <stamp folder>" >&2
  exit 2
}
report="$1"
pack="$2"
central=Directory.Packages.props
[[ -f "$3/$central" ]] || fail "no $3/$central to name the BdeDev.* pins Renovate must look up"
props="$(realpath "$3/$central")"
reader="$(dirname "$(realpath "$0")")/PinsRead.proj"
group=renovate/bdedev-opinions
lookup_attempts="${CANARY_ATTEMPTS:-6}"
lookup_wait="${CANARY_WAIT:-20}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

absent_from() {
  sed '/^$/d' <<<"$1" | sort -u > "$work/wanted"
  sed '/^$/d' <<<"$2" | sort -u > "$work/found"
  comm -23 "$work/wanted" "$work/found"
}

package_scope() {
  local owner_type
  owner_type="$(gh api "repos/${GITHUB_REPOSITORY:?canary-renovate-report: GITHUB_REPOSITORY names no repository}" --jq .owner.type)" ||
    fail "could not read the owner of $GITHUB_REPOSITORY"
  case "$owner_type" in
    User) echo "users/${GITHUB_REPOSITORY%%/*}" ;;
    Organization) echo "orgs/${GITHUB_REPOSITORY%%/*}" ;;
    *) fail "the owner of $GITHUB_REPOSITORY is a '$owner_type', neither a user nor an organization" ;;
  esac
}

versions_of() {
  local id="$1" versions attempt
  for ((attempt = 1; ; attempt++)); do
    if versions="$(gh api --paginate "$scope/packages/nuget/$id/versions" --jq '.[].name' 2> "$work/versions.err")"; then
      break
    fi
    cat "$work/versions.err" >&2
    if ! grep -q 'HTTP 404' "$work/versions.err"; then
      fail "could not read the versions of $id on the feed, so it is unknown which releases it has"
    fi
    ((attempt < lookup_attempts)) ||
      fail "the feed's package API still answered 404 for $id after $lookup_attempts attempt(s), though $pack was just published"
    echo "canary-renovate-report: the package API does not list $id yet; attempt $attempt of $lookup_attempts" >&2
    sleep "$lookup_wait"
  done
  [[ -n "$versions" ]] || fail "the feed's package API lists no version of $id, though $pack was just published"
  echo "$versions"
}

releases_in() {
  grep -xE '[^-]+' <<<"$1" | sort -V || true
}

[[ -f "$report" ]] || fail "Renovate wrote no report at $report"
pins="$(dotnet msbuild "$reader" -nologo -t:Read -p:PinsFile="$props" -getItem:PinId -getProperty:StaleVersion)" || fail "could not read $props as XML"
expected="$(jq -r '.Items.PinId[]?.Identity' <<<"$pins" | sort -u)" || fail "MSBuild returned no pins for $props"
[[ -n "$expected" ]] || fail "$props pins no BdeDev.* package"
count="$(wc -l <<<"$expected")"
stale="$(jq -er '.Properties.StaleVersion | select(. != "")' <<<"$pins")" || fail "$reader names no stale version"

own="$(jq -c '[.repositories[]?.packageFiles.nuget[]?.deps[]? | select(.depName | startswith("BdeDev."))]' "$report")" ||
  fail "$report is not a Renovate report"
pinned="$(jq -c --arg file "$central" '[.repositories[]?.packageFiles.nuget[]? | select(.packageFile == $file) | .deps[]? | select(.depName | startswith("BdeDev."))]' "$report")" ||
  fail "$report is not a Renovate report"

looked_up="$(jq -r '.[] | select(.skipReason == null and ((.warnings // []) | length) == 0 and .currentVersion != null) | .depName' <<<"$pinned")" ||
  fail "could not read the lookups in $report"
unresolved="$(absent_from "$expected" "$looked_up")"
reached=""
if [[ "$pack" == *-* ]]; then
  reached="$(jq -r '.[] | . as $dep | select(.skipReason == "invalid-value" and ((.warnings // []) | length) == 0 and .currentVersion == null and .registryUrl != null and (.registryUrl | IN(($dep.registryUrls // [])[]))) | .depName' <<<"$pinned")" ||
    fail "could not read the lookups in $report"
fi
missing="$(absent_from "$unresolved" "$reached")"
[[ -z "$missing" ]] || fail "Renovate made no clean lookup in $central for these pins it holds: $(paste -sd' ' - <<<"$missing")"

prereleases="$(jq -r '.[] | .depName as $name | (.updates // [])[] | select(.newVersion | contains("-")) | "\($name) -> \(.newVersion)"' <<<"$own")" ||
  fail "could not read the updates in $report"
[[ -z "$prereleases" ]] || fail "Renovate proposed a prerelease to a stamp pinned at a release: $prereleases"

if [[ "$pack" == *-* ]]; then
  scope="$(package_scope)" || exit 1
  behind=""
  unreleased=""
  newest_already=""
  released_unresolved=""
  while IFS= read -r id; do
    [[ -n "$id" ]] || continue
    versions="$(versions_of "$id")" || exit 1
    newest="$(releases_in "$versions" | tail -n 1)"
    current="$(jq -r --arg id "$id" 'first(.[] | select(.depName == $id) | .currentVersion)' <<<"$pinned")" ||
      fail "could not read the version Renovate resolves $id to in $report"
    if [[ -z "$newest" ]]; then
      unreleased+="$id"$'\n'
    elif grep -qxF -- "$id" <<<"$unresolved"; then
      released_unresolved+="$id"$'\n'
    elif [[ "$newest" == "$current" ]]; then
      newest_already+="$id"$'\n'
    else
      behind+="$id"$'\n'
    fi
  done <<<"$expected"
  [[ -z "$released_unresolved" ]] ||
    fail "Renovate made no clean lookup in $central for these pins it holds, which have a release on the feed: $(sed '/^$/d' <<<"$released_unresolved" | paste -sd' ' -)"
  grouped="$(jq -r --arg group "$group" '.[] | select(any((.updates // [])[]; .branchName == $group)) | .depName' <<<"$pinned")" ||
    fail "could not read the updates in $report"
  short="$(absent_from "$behind" "$grouped")"
  [[ -z "$short" ]] || fail "Renovate proposed no update on $group in $central for these pins, which have a newer release on the feed: $(paste -sd' ' - <<<"$short")"
  echo "canary-renovate-report: all $count BdeDev.* pins of $central looked up, $(sed '/^$/d' <<<"$behind" | wc -l) with a release moved on $group, $(sed '/^$/d' <<<"$unreleased" | wc -l) first released by this candidate, $(sed '/^$/d' <<<"$newest_already" | wc -l) already at the newest release, and none offered a prerelease"
else
  moved="$(jq -r --arg pack "$pack" --arg group "$group" '.[] | select(any((.updates // [])[]; .newVersion == $pack and .branchName == $group)) | .depName' <<<"$pinned")" ||
    fail "could not read the updates in $report"
  first="$(jq -r --arg pack "$pack" --arg stale "$stale" '.[] | select(.currentValue == $stale and .currentVersion == $pack and ((.updates // []) | length) == 0) | .depName' <<<"$pinned")" ||
    fail "could not read the versions Renovate resolves in $report"
  short="$(absent_from "$expected" "$moved"$'\n'"$first")"
  [[ -z "$short" ]] || fail "Renovate did not propose $pack on $group in $central for: $(paste -sd' ' - <<<"$short")"
  if [[ -n "$first" ]]; then
    scope="$(package_scope)" || exit 1
    released_before=""
    while IFS= read -r id; do
      versions="$(versions_of "$id")" || exit 1
      [[ "$(releases_in "$versions")" == "$pack" ]] || released_before+="$id"$'\n'
    done <<<"$first"
    [[ -z "$released_before" ]] ||
      fail "$pack is not the one release on the feed of these pins, which Renovate resolved straight to it: $(sed '/^$/d' <<<"$released_before" | paste -sd' ' -)"
  fi
  first_count="$(sed '/^$/d' <<<"$first" | wc -l)"
  echo "canary-renovate-report: all $count BdeDev.* pins of $central move to $pack on $group$( ((first_count == 0)) || echo ", $first_count of them first released at it")"
fi
