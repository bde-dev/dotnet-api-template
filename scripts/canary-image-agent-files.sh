#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "canary-image-agent-files: $1" >&2
  exit 1
}

[[ $# -eq 1 ]] || {
  echo "usage: scripts/canary-image-agent-files.sh <image>" >&2
  exit 2
}
image="$1"

docker image inspect "$image" >/dev/null || fail "could not inspect the image $image, so its files are unknown"

status=0
found="$(docker run --rm --user 0 --entrypoint find "$image" / \
  \( -path /proc -o -path /sys -o -path /dev \) -prune -o \
  \( -name AGENTS.md -o -name CLAUDE.md -o -name SKILL.md \) -print)" || status=$?
((status == 0)) || fail "could not read every folder of $image as root (find in docker run exited $status), so an agent file could be hidden"
[[ -z "$found" ]] || fail "the runtime image $image carries agent files: $found"
echo "canary-image-agent-files: $image carries no agent file"
