#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

fail() {
  echo "publish: $1" >&2
  exit 1
}

[[ $# -eq 3 ]] || {
  echo "usage: scripts/publish.sh <dir of .nupkg> v<version> <commit the gate resolved>" >&2
  exit 2
}
dir="$1"
tag="$2"
sha="$3"

if [[ "$tag" != *-* ]]; then
  superseding="$(scripts/auto-release.sh superseded "$sha" "$tag")" ||
    fail "could not tell whether a finished higher release supersedes $tag, so nothing is pushed"
  [[ -z "$superseding" ]] ||
    fail "$tag is superseded by $superseding on $(git rev-parse "$superseding^{commit}"), a finished release on a commit that descends from $sha, so nothing is pushed"
fi
scripts/feed.sh push "$dir"
