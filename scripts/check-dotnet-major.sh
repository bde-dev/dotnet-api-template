#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

major="$(sed -n 's/^dotnet = "\([0-9][0-9]*\)"$/\1/p' mise.toml)"
[[ -n "$major" ]] || { echo "check-dotnet-major: mise.toml names no dotnet major as dotnet = \"<major>\"" >&2; exit 1; }

fail=0
mismatch() {
  echo "MISMATCH $1" >&2
  fail=1
}

search() {
  local status=0 hits
  hits="$(git grep -o -E "$@")" || status=$?
  if ((status > 1)); then
    echo "check-dotnet-major: git grep $* failed, so nothing it would find can be checked" >&2
    exit 1
  fi
  printf '%s' "$hits"
}

hits="$(search '\bnet[0-9]+\.[0-9]+\b' -- . ':!mise.lock')"
while IFS= read -r hit; do
  [[ -n "$hit" ]] || continue
  [[ "${hit#*:}" == "net$major.0" ]] || mismatch "${hit%%:*} targets ${hit#*:}, expected net$major.0"
done <<<"$hits"

hits="$(search 'mcr\.microsoft\.com/dotnet/[a-z-]+[:@][^ ]+')"
while IFS= read -r hit; do
  [[ -n "$hit" ]] || continue
  image="${hit#*:}"
  tagged="${image%%@*}"
  if [[ "$tagged" != *:* ]]; then
    mismatch "${hit%%:*} uses $image, which names no tag, so its .NET major is not known"
    continue
  fi
  [[ "${tagged##*:}" == "$major".* ]] || mismatch "${hit%%:*} uses $image, expected a $major.x tag"
done <<<"$hits"

hits="$(search 'dotnet-version: *[^ ]+' -- '*.yml' '*.yaml')"
while IFS= read -r hit; do
  [[ -n "$hit" ]] || continue
  sdk="$(sed -E 's/.*dotnet-version: *//' <<<"${hit#*:}")"
  [[ "$sdk" == "$major".* ]] || mismatch "${hit%%:*} sets dotnet-version $sdk, expected $major.x"
done <<<"$hits"

held="$(jq --arg pattern "/^$major\\./" \
  '[.packageRules[]? | select(.matchCurrentVersion == $pattern and (.matchUpdateTypes // [] | index("major")) and .enabled == false)] | length' \
  renovate.json)"
((held > 0)) || mismatch "renovate.json has no rule holding majors for versions on $major.x"

if ((fail)); then
  echo "check-dotnet-major: FAILED (mise.toml names dotnet $major)" >&2
  exit 1
fi
echo "check-dotnet-major: OK $major"
