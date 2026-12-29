#!/usr/bin/env bash
set -euo pipefail

usage="usage: scripts/check-stamped-image.sh <stamped project dir>"
dir="${1:?$usage}"
cd "$dir"

solutions=(*.slnx)
[[ ${#solutions[@]} -eq 1 && -f "${solutions[0]}" ]] || { echo "FAIL expected exactly one .slnx in $dir" >&2; exit 1; }
name="${solutions[0]%.slnx}"
dockerfile="src/$name.Api/Dockerfile"

fail=0
problem() { echo "FAIL $*" >&2; fail=1; }

[[ -f "$dockerfile" ]] || { echo "FAIL the stamp carries no $dockerfile" >&2; exit 1; }

if grep -niE '^[[:space:]]*COPY[[:space:]].*\.csproj' "$dockerfile"; then
  problem "the Dockerfile names a project file by hand above"
fi
if grep -nE '^[[:space:]]*#[[:space:]]*(if|else|elif|elseif|endif)\b' "$dockerfile"; then
  problem "a template conditional survived in the Dockerfile above"
fi
if grep -nE 'dotnet[[:space:]]+tool\b' "$dockerfile"; then
  problem "the Dockerfile runs a dotnet tool step above; the build stage copies the context whole and restores the API project"
fi
if grep -nE -- "--mount=[^[:space:]]*type=[\"']?cache\b" "$dockerfile"; then
  problem "the Dockerfile mounts a BuildKit cache above; packages restore into the image's own layers"
fi

whole_copy="$(grep -niE '^[[:space:]]*COPY[[:space:]]+\.[[:space:]]+\.[[:space:]]*$' "$dockerfile" | head -1 | cut -d: -f1 || true)"
api_restore="$(grep -nF "dotnet restore \"src/$name.Api/$name.Api.csproj\"" "$dockerfile" | head -1 | cut -d: -f1 || true)"
if [[ -z "$whole_copy" ]]; then
  problem "the Dockerfile never copies the build context whole (COPY . .)"
elif [[ -z "$api_restore" ]]; then
  problem "no step runs dotnet restore on src/$name.Api/$name.Api.csproj"
elif (( whole_copy > api_restore )); then
  problem "the API project restores on line $api_restore, before the context is copied whole on line $whole_copy"
fi

mounts="$(grep -c -- '--mount=type=secret' "$dockerfile" || true)"
[[ "$mounts" -eq 1 ]] || problem "expected one secret mount in the Dockerfile, found $mounts"
mounted="$(awk '/--mount=type=secret/ { inside = 1 } inside { print; if ($0 !~ /\\$/) exit }' "$dockerfile")"
grep -q 'dotnet restore' <<<"$mounted" || problem "the secret mount is not on the dotnet restore step"

stages=""
froms="$(grep -iE '^[[:space:]]*FROM[[:space:]]' "$dockerfile")" || [[ $? -eq 1 ]] || { echo "FAIL $dockerfile cannot be read" >&2; exit 1; }
[[ -n "$froms" ]] || problem "the Dockerfile has no FROM line"
while read -r _ image _ stage; do
  [[ -n "${image:-}" ]] || continue
  if [[ "$image" != mcr.microsoft.com/dotnet/* && " $stages " != *" $image "* ]]; then
    problem "FROM $image is neither a stock Microsoft .NET image nor an earlier stage"
  fi
  stages="$stages $stage"
done <<<"$froms"

[[ $fail -eq 0 ]] || exit 1
echo "check-stamped-image: OK $dockerfile"
