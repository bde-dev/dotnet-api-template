#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "tag-still: $1" >&2
  exit 1
}

[[ $# -eq 2 ]] || {
  echo "usage: scripts/tag-still.sh v<version> <commit sha>" >&2
  exit 2
}
tag="$1"
sha="$2"

remote="$(git ls-remote origin "refs/tags/$tag" "refs/tags/$tag^{}")" || fail "could not read $tag from origin"
pointed="$(awk -v peeled="refs/tags/$tag^{}" '$2 == peeled { print $1 }' <<<"$remote")"
[[ -n "$pointed" ]] || pointed="$(awk -v ref="refs/tags/$tag" '$2 == ref { print $1 }' <<<"$remote")"
[[ -n "$pointed" ]] || fail "$tag is no longer on origin; nothing is pushed"
[[ "$pointed" == "$sha" ]] || fail "$tag now points at $pointed on origin, not $sha, the commit this run checked and packed; nothing is pushed"
echo "tag-still: $tag still points at $sha"
