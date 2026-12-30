#!/usr/bin/env bash
set -euo pipefail

usage="usage: scripts/urgent-renovate.sh <id of a failed Build run on main> <its attempt>"
run="${1:?$usage}"
attempt="${2:?$usage}"
repo="${GITHUB_REPOSITORY:?urgent-renovate: GITHUB_REPOSITORY names no repository}"
root="$(cd "$(dirname "$0")/.." && pwd)"
wait="${URGENT_RENOVATE_WAIT:-10}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

fail() { echo "urgent-renovate: $*" >&2; exit 1; }

ask() {
  local out="$1" try
  shift
  for try in 1 2 3; do
    if timeout 120 gh api "$@" > "$out"; then
      return 0
    fi
    [[ "$try" == 3 ]] || sleep "$wait"
  done
  fail "GitHub did not answer after 3 attempts: gh api $*"
}

ask "$work/jobs" --paginate "repos/$repo/actions/runs/$run/attempts/$attempt/jobs?per_page=100" \
  --jq '.jobs[] | select(.conclusion == "failure") | .id'
[[ -s "$work/jobs" ]] || fail "run $run attempt $attempt has no failed job, so there is nothing to read"

raw=()
if grep -q -- --allow-escape-sequences <<<"$(gh api --help)"; then
  raw=(--allow-escape-sequences)
fi
: > "$work/advisories"
checkout="/home/runner/work/${repo#*/}/${repo#*/}/"
finding="${checkout//./\\.}[^ ]+ : (error|warning) NU190[34]: (Warning As Error: )?Package '[^']+' [^ ]+ has a known (high|critical) severity vulnerability, https://github\.com/advisories/GHSA-[0-9a-z-]+"
while IFS= read -r job; do
  ask "$work/log" "${raw[@]}" "repos/$repo/actions/jobs/$job/logs"
  [[ -s "$work/log" ]] || fail "the log of job $job is empty, so its advisories are unknown"
  { grep -oE "$finding" "$work/log" || true; } |
    sed -E "s/^.* Package '([^']+)' ([^ ]+) has a known .*\/(GHSA-[0-9a-z-]+)$/\3 \1 \2/" >> "$work/advisories"
done < "$work/jobs"
sort -u "$work/advisories" > "$work/urgent"
if [[ ! -s "$work/urgent" ]]; then
  echo "urgent-renovate: run $run is red on no high or critical advisory, so Renovate keeps to its weekly window"
  exit 0
fi

ask "$work/dashboards" --paginate "repos/$repo/issues?state=open&creator=${repo%%/*}&per_page=100" \
  --jq '.[] | select(.pull_request == null and .title == "Dependency Dashboard") | .number'
[[ "$(wc -l < "$work/dashboards")" -eq 1 ]] ||
  fail "expected one open Dependency Dashboard issue written by Renovate, found $(wc -l < "$work/dashboards"), so nothing can release these from the weekly window: $(paste -sd';' "$work/urgent")"
dashboard="$(cat "$work/dashboards")"

ask "$work/handled" --paginate "repos/$repo/issues/$dashboard/comments?per_page=100" \
  --jq '.[] | select(.user.login == "github-actions[bot]") | .body | scan("<!-- urgent-renovate (GHSA-[0-9a-z-]+) -->")[0]'
while read -r advisory package version; do
  grep -qxF "$advisory" "$work/handled" || echo "$advisory $package $version"
done < "$work/urgent" > "$work/fresh"

unreadable="$(jq -r '[.packageRules[] | select(.groupName != null and (.matchUpdateTypes == ["patch"] or .matchUpdateTypes == ["minor"]))
  | select(.groupSlug != null or (.groupName | test("^[A-Za-z0-9]+([ -]+[A-Za-z0-9]+)*$") | not)) | .groupName] | join(", ")' "$root/renovate.json")" ||
  fail "renovate.json cannot be read"
[[ -z "$unreadable" ]] ||
  fail "the branch Renovate gives the group '$unreadable' cannot be worked out: name a group in plain letters, digits, spaces and hyphens, with no groupSlug"

branches="$(jq -er '
  def slug: ascii_downcase | gsub("[^a-z0-9]+"; "-");
  (if .separateMinorPatch then "patch-" else "" end) as $patch
  | [.packageRules[] | select(.groupName != null)
      | if .matchUpdateTypes == ["patch"] then "renovate/" + $patch + (.groupName | slug)
        elif .matchUpdateTypes == ["minor"] then "renovate/" + (.groupName | slug)
        else empty end]
  | if length == 2 then .[] else error("not one patch and one minor group") end' "$root/renovate.json")" ||
  fail "renovate.json does not name one group of patches and one of minors"

ask "$work/issue" "repos/$repo/issues/$dashboard"
: > "$work/released"
: > "$work/edited"
while IFS= read -r branch; do
  if jq -e --arg mark "-branch=$branch -->" '"\n" + (.body // "") | gsub("\r"; "") | split("\n## ")[] | select(startswith("PR Edited (Blocked)")) | contains($mark)' "$work/issue" | grep -qx true; then
    echo "urgent-renovate: left $branch alone, because its pull request was edited by hand and a tick would discard the edits"
    echo "$branch" >> "$work/edited"
    continue
  fi
  echo "$branch" >> "$work/released"
done <<<"$branches"

while IFS= read -r branch; do
  jq --arg open " - [ ] <!-- unschedule-branch=$branch -->" --arg ticked " - [x] <!-- unschedule-branch=$branch -->" '
    .body = ((.body // "")
      | if contains($ticked) then .
        elif contains($open) then (split($open) | join($ticked))
        else . + "\n\n" + $ticked + "Released from the weekly window by a high or critical advisory\n" end)' \
    "$work/issue" > "$work/ticked"
  mv "$work/ticked" "$work/issue"
done < "$work/released"

jq '{body}' "$work/issue" > "$work/patch"
if [[ -s "$work/released" ]]; then
  ask "$work/answer" -X PATCH "repos/$repo/issues/$dashboard" --input "$work/patch"
fi
while IFS= read -r branch; do
  jq -e --arg ticked " - [x] <!-- unschedule-branch=$branch -->" '.body | contains($ticked)' "$work/answer" >/dev/null ||
    fail "the dashboard issue #$dashboard did not keep the tick for $branch"
done < "$work/released"
echo "urgent-renovate: released $(paste -sd' ' "$work/released" | grep . || echo nothing) for $(cut -d' ' -f1 "$work/urgent" | sort -u | paste -sd' ')"
if [[ ! -s "$work/fresh" ]]; then
  echo "urgent-renovate: each of these advisories already has its comment on issue #$dashboard"
  exit 0
fi

{
  echo "[Build](https://github.com/$repo/actions/runs/$run) on \`main\` is red on an advisory that does not wait for Monday:"
  echo
  while read -r advisory package version; do
    echo "- \`$package\` $version: https://github.com/advisories/$advisory <!-- urgent-renovate $advisory -->"
  done < "$work/fresh"
  echo
  while IFS= read -r branch; do
    echo "Renovate's next nightly run brings \`$branch\` up to date outside the weekly window."
  done < "$work/released"
  while IFS= read -r branch; do
    echo "The pull request on \`$branch\` was edited by hand, so it is left as it is: bring the patched version into it yourself."
  done < "$work/edited"
  echo
  echo "When none of these moves the package above to a patched version, pin that version by hand in \`Directory.Packages.props\` and reference it from the opinion package that brings it in."
} > "$work/comment"
jq -Rs '{body: .}' "$work/comment" > "$work/post"
ask "$work/answer" -X POST "repos/$repo/issues/$dashboard/comments" --input "$work/post"
