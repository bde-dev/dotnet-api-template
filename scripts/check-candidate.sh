#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

fail() {
  echo "check-candidate: $1" >&2
  exit 1
}

[[ $# -eq 2 ]] || {
  echo "usage: scripts/check-candidate.sh <candidate-version> <dir of the release's .nupkg files>" >&2
  exit 2
}
candidate="$1"
release_dir="$2"
scripts/release-version.sh candidate "$candidate"
stable="${candidate%-rc.*}"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

shopt -s nullglob
releases=("$release_dir"/*.nupkg)
shopt -u nullglob
((${#releases[@]} > 0)) || fail "no .nupkg in $release_dir to hold against $candidate"

problems=0
for release in "${releases[@]}"; do
  described="$(scripts/feed.sh describe "$release")" || fail "could not read $release"
  read -r id version <<<"$described"
  [[ "$version" == "$stable" ]] || fail "$release is $id at '$version', not $stable, the release of $candidate"
  candidate_package="$work/$id.$candidate.nupkg"
  scripts/feed.sh fetch "$id" "$candidate" "$candidate_package" ||
    fail "could not fetch $id $candidate, so $id $version cannot be held against its candidate"
  if ! scripts/feed.sh compare "$candidate_package" "$release" "$candidate" "$version"; then
    problems=$((problems + 1))
  fi
done

((problems == 0)) || fail "$problems package(s) in $release_dir differ from their candidate $candidate"
echo "check-candidate: ${#releases[@]} package(s) hold the same files and metadata as $candidate, but for the version"
