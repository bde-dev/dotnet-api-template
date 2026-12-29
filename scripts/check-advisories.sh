#!/usr/bin/env bash
set -euo pipefail

usage="usage: scripts/check-advisories.sh <restored solution dir>..."
[[ $# -gt 0 ]] || { echo "$usage" >&2; exit 2; }

advisories=https://api.nuget.org/v3/index.json
fail=0
problem() { echo "FAIL $*" >&2; fail=1; }

for dir in "$@"; do
  solutions=("${dir%/}"/*.slnx)
  if [[ ${#solutions[@]} -ne 1 || ! -f "${solutions[0]}" ]]; then
    problem "expected exactly one .slnx in $dir"
    continue
  fi
  solution="${solutions[0]}"

  status=0
  listing="$(timeout 300 dotnet list "$solution" package --vulnerable --include-transitive --no-restore \
    --format json --output-version 1 --source "$advisories")" || status=$?
  if [[ $status -ne 0 ]]; then
    problem "$solution: the vulnerable-package listing exited $status, so its advisories are unknown: $listing"
    continue
  fi

  projects="$(grep -cE '<Project[[:space:]]' "$solution" || true)"
  if ! jq -es --arg source "$advisories" --argjson projects "$projects" '
      length == 1 and (.[0]
        | .version == 1
        and .sources == [$source]
        and ((.problems // []) | length == 0)
        and (.projects | type == "array" and length == $projects and length > 0)
        and all(.projects[]; (.path | type == "string")
          and all(.frameworks[]?; (.framework | type == "string")
            and all((.topLevelPackages // [])[], (.transitivePackages // [])[];
              (.id | type == "string") and (.resolvedVersion | type == "string")
              and (.vulnerabilities | type == "array" and length > 0)
              and all(.vulnerabilities[]; (.severity | type == "string") and (.advisoryurl | type == "string"))))))
    ' <<<"$listing" >/dev/null 2>&1; then
    problem "$solution: the vulnerable-package listing cannot be read, so its advisories are unknown: $listing"
    continue
  fi

  found="$(jq -r '
    [.projects[].frameworks[]? | (.topLevelPackages // [])[], (.transitivePackages // [])[]
      | . as $package | .vulnerabilities[]
      | "\($package.id) \($package.resolvedVersion): \(.severity | ascii_downcase), \(.advisoryurl)"]
    | unique[]' <<<"$listing")"
  if [[ -n "$found" ]]; then
    while IFS= read -r line; do problem "$solution: $line"; done <<<"$found"
  else
    echo "check-advisories: OK $solution, $projects projects"
  fi
done

exit "$fail"
