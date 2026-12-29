#!/usr/bin/env bash
set -euo pipefail

normalised='^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-rc\.[1-9][0-9]*)?$'

usage() {
  echo "usage: scripts/release-version.sh <any|stable|candidate> <version>" >&2
  exit 2
}

[[ $# -eq 2 ]] || usage
kind="$1"
version="$2"

if [[ "$version" =~ $normalised ]]; then
  case "$kind" in
    any) exit 0 ;;
    stable) [[ "$version" != *-* ]] && exit 0 ;;
    candidate) [[ "$version" == *-rc.* ]] && exit 0 ;;
    *) usage ;;
  esac
fi

case "$kind" in
  stable) echo "release-version: '$version' is not a release <major>.<minor>.<patch> in normalised form (no leading zero)" >&2 ;;
  candidate) echo "release-version: '$version' is not a release candidate <major>.<minor>.<patch>-rc.<n> in normalised form (no leading zero)" >&2 ;;
  *) echo "release-version: '$version' is neither <major>.<minor>.<patch> nor <major>.<minor>.<patch>-rc.<n> in normalised form (no leading zero)" >&2 ;;
esac
exit 1
