#!/usr/bin/env bash
# The SDK on the path is the one mise.toml and mise.lock name.
#
#   scripts/check-toolchain.sh
#
# dotnet runs the newest SDK it can see, so a job that reached another install would
# build with it without a word. Exits 1 naming both versions.
set -euo pipefail
cd "$(dirname "$0")/.."

named="$(mise current dotnet)"
running="$(dotnet --version)"
if [[ "$running" != "$named" ]]; then
  echo "check-toolchain: dotnet is $running, mise names $named" >&2
  exit 1
fi
echo "check-toolchain: OK dotnet $running"
