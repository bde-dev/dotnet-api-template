#!/usr/bin/env bash
set -euo pipefail
shopt -s lastpipe

root="$(cd "$(dirname "$0")/../.." && pwd)"
script="$root/scripts/urgent-renovate.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
fail=0

mkdir -p "$work/bin"
cat > "$work/bin/gh" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
[[ "$1" == api ]]
shift
method=GET filter=. input="" path="" raw=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --paginate) shift ;;
    --help) [[ -e "$STATE/older-gh" ]] || echo "      --allow-escape-sequences"; exit 0 ;;
    --allow-escape-sequences) [[ ! -e "$STATE/older-gh" ]] || { echo "unknown flag: $1" >&2; exit 1; }; raw=yes; shift ;;
    --jq) filter="$2"; shift 2 ;;
    -X) method="$2"; shift 2 ;;
    --input) input="$2"; shift 2 ;;
    *) path="$1"; shift ;;
  esac
done
echo "$method $path" >> "$STATE/calls"
[[ ! -e "$STATE/down" ]] || { echo "gh: HTTP 502" >&2; exit 1; }
case "$method $path" in
  "GET repos/owner/service/actions/runs/7/attempts/2/jobs?per_page=100") jq -r "$filter" "$STATE/jobs.json" ;;
  "GET repos/owner/service/actions/jobs/"*"/logs")
    [[ -n "$raw" || -e "$STATE/older-gh" ]] || { echo "the response contains terminal escape sequences; pass --allow-escape-sequences to output it anyway" >&2; exit 1; }
    job="${path%/logs}"
    cat "$STATE/log-${job##*/}" ;;
  "GET repos/owner/service/issues?state=open&creator=owner&per_page=100") jq -r "$filter" "$STATE/issues.json" ;;
  "GET repos/owner/service/issues/5/comments?per_page=100") jq -r "$filter" "$STATE/comments.json" ;;
  "GET repos/owner/service/issues/5") cat "$STATE/issue.json" ;;
  "PATCH repos/owner/service/issues/5")
    jq -s '.[0] * .[1]' "$STATE/issue.json" "$input" > "$STATE/next"
    mv "$STATE/next" "$STATE/issue.json"
    cat "$STATE/issue.json" ;;
  "POST repos/owner/service/issues/5/comments")
    jq -s '.[0] + [.[1] + {user: {login: "github-actions[bot]"}}]' "$STATE/comments.json" "$input" > "$STATE/next"
    mv "$STATE/next" "$STATE/comments.json"
    echo '{}' ;;
  *) echo "gh stub: unexpected $method $path" >&2; exit 1 ;;
esac
SH
chmod +x "$work/bin/gh"

patches='<!-- unschedule-branch=renovate/patch-third-party -->'
minors='<!-- unschedule-branch=renovate/third-party-minors -->'
majors='<!-- approve-branch=renovate/postgres-19.x -->'

found() {
  printf "2026-12-29T17:00:00.0000000Z %s : %s %s: Package '%s' %s has a known %s severity vulnerability, https://github.com/advisories/%s [/home/runner/work/service/service/S.slnx]\n" "$@"
}
in_checkout=/home/runner/work/service/service/src/A/A.csproj
high() { found "$in_checkout" error NU1903 Some.Package 1.2.3 high GHSA-aaaa-bbbb-cccc; }

state() {
  STATE="$work/$1"
  export STATE
  mkdir -p "$STATE"
  : > "$STATE/calls"
  echo '{"jobs": [{"id": 1, "conclusion": "success"}, {"id": 2, "conclusion": "failure"}]}' > "$STATE/jobs.json"
  high > "$STATE/log-1"
  cat > "$STATE/log-2"
  echo '[{"number": 5, "title": "Dependency Dashboard"}, {"number": 6, "title": "Another issue"}, {"number": 7, "title": "Dependency Dashboard", "pull_request": {}}]' > "$STATE/issues.json"
  echo '[]' > "$STATE/comments.json"
  jq -n --arg body "## Awaiting Schedule"$'\n\n'" - [ ] ${patches}third-party"$'\n'" - [ ] ${minors}minors"$'\n\n'"## Pending Approval"$'\n\n'" - [ ] ${majors}postgres"$'\n' '{number: 5, body: $body}' > "$STATE/issue.json"
}

status=0
output=""
release() {
  status=0
  output="$(PATH="$work/bin:$PATH" GITHUB_REPOSITORY=owner/service URGENT_RENOVATE_WAIT=0 bash "${1:-$script}" 7 2 2>&1)" || status=$?
}

renamed() {
  local dir="$work/renamed-$RANDOM"
  mkdir -p "$dir/scripts"
  cp "$script" "$dir/scripts/"
  jq "$1" "$root/renovate.json" > "$dir/renovate.json"
  release "$dir/scripts/urgent-renovate.sh"
}
dashboard_resets() {
  jq '.body |= gsub(" - \\[x\\] <!-- unschedule"; " - [ ] <!-- unschedule")' "$STATE/issue.json" > "$STATE/next"
  mv "$STATE/next" "$STATE/issue.json"
}

check() {
  local label="$1"
  shift
  if "$@"; then
    echo "OK $label"
  else
    echo "FAIL $label: exited $status: $output" >&2
    fail=1
  fi
}

exited() { [[ "$status" -eq "$1" ]] && grep -qF -- "$2" <<<"$output"; }
wrote() { [[ "$(grep -cE '^(PATCH|POST) ' "$STATE/calls" || true)" -eq "$1" ]]; }
ticked() { jq -e --arg box " - [x] $1" '.body | contains($box)' "$STATE/issue.json" >/dev/null; }
unticked() { ! ticked "$1"; }
comments() { [[ "$(jq length "$STATE/comments.json")" -eq "$1" ]]; }
commented() { jq -e --arg text "$1" 'any(.[]; .body | contains($text))' "$STATE/comments.json" >/dev/null; }

high | state high
release
check "a high advisory releases the pending updates" exited 0 "for GHSA-aaaa-bbbb-cccc"
check "the patches are ticked" ticked "$patches"
check "the minors are ticked" ticked "$minors"
check "a major still waits for its approval" unticked "$majors"
check "a comment names the package, its version and the advisory" commented "\`Some.Package\` 1.2.3: https://github.com/advisories/GHSA-aaaa-bbbb-cccc"
dashboard_resets
check "Renovate's own run clears the ticks" unticked "$patches"
release
check "the same advisory on the next red Build releases the updates again, since the first time may have achieved nothing" exited 0 "for GHSA-aaaa-bbbb-cccc"
check "the patches are ticked again" ticked "$patches"
check "the minors are ticked again" ticked "$minors"
check "and it is not commented on twice" comments 1

{ high; found "$in_checkout" error NU1904 Other.Package 4.5.6 critical GHSA-dddd-eeee-ffff; } > "$STATE/log-2"
release
check "a new critical advisory beside a known one is released" exited 0 "for GHSA-aaaa-bbbb-cccc GHSA-dddd-eeee-ffff"
check "and its comment is the second" comments 2
check "which names the new advisory" commented "GHSA-dddd-eeee-ffff"
check "and not the known one again" test "$(jq -r '.[1].body' "$STATE/comments.json" | grep -c GHSA-aaaa-bbbb-cccc || true)" -eq 0

high | state edited
jq --arg body "## PR Edited (Blocked)"$'\n\n'" - [ ] <!-- rebase-branch=renovate/patch-third-party -->third-party"$'\n\n'"## Awaiting Schedule"$'\n\n'" - [ ] ${minors}minors"$'\n' '.body = $body' "$STATE/issue.json" > "$STATE/next"
mv "$STATE/next" "$STATE/issue.json"
release
check "a pull request edited by hand is left alone, because a tick would discard the edits" exited 0 "left renovate/patch-third-party alone"
check "it is not ticked" unticked "$patches"
check "the other lane is released" ticked "$minors"
check "the comment says which one was left alone" commented "The pull request on \`renovate/patch-third-party\` was edited by hand"

high | state both-edited
jq --arg body "Header"$'\r\n\r\n'"## PR Edited (Blocked)"$'\r\n\r\n'" - [ ] <!-- rebase-branch=renovate/patch-third-party -->a"$'\r\n'" - [ ] <!-- rebase-branch=renovate/third-party-minors -->b"$'\r\n' '.body = $body' "$STATE/issue.json" > "$STATE/next"
mv "$STATE/next" "$STATE/issue.json"
release
check "with both edited by hand nothing is released" exited 0 "released nothing"
check "the dashboard is not written, only the comment" wrote 1
check "and the comment still tells a person" comments 1

high | state renamed-plainly
renamed '(.packageRules[] | select(.matchUpdateTypes == ["patch"]) | .groupName) = "Weekly Patches-2"'
check "a group renamed in plain words is followed" ticked "<!-- unschedule-branch=renovate/patch-weekly-patches-2 -->"
for name in "Bibliothèques" "libs & tools" "libs/tools" "libs." " libs"; do
  high | state "renamed-$RANDOM"
  NAME="$name" renamed '(.packageRules[] | select(.matchUpdateTypes == ["patch"]) | .groupName) = env.NAME'
  check "a group named '$name' fails, named, instead of ticking a branch Renovate may not use" exited 1 "the group '$name'"
  check "and writes nothing" wrote 0
done
high | state slugged
renamed '(.packageRules[] | select(.matchUpdateTypes == ["minor"]) | .groupSlug) = "libs"'
check "a group with a groupSlug fails, named" exited 1 "the group 'third-party minors'"

found "$in_checkout" warning NU1903 Some.Package 1.2.3 high GHSA-aaaa-bbbb-cccc | state restored
release
check "a high advisory that only the restore of a failed job names is released" exited 0 "for GHSA-aaaa-bbbb-cccc"

high | sed 's/NU1903: Package/NU1903: Warning As Error: Package/' | state promoted
release
check "a high advisory the restore itself turned into an error is released" exited 0 "for GHSA-aaaa-bbbb-cccc"
check "and its comment names the package and version alone" commented "\`Some.Package\` 1.2.3: https"

{ found "$in_checkout" warning NU1901 Some.Package 1.2.3 low GHSA-aaaa-bbbb-cccc
  found "$in_checkout" error NU1902 Some.Package 1.2.3 moderate GHSA-dddd-eeee-ffff
  echo "FAIL templates/WebApi/WebApiTemplate.slnx: Some.Package 1.2.3: moderate, https://github.com/advisories/GHSA-dddd-eeee-ffff"; } | state lower
release
check "a low or moderate advisory leaves Renovate to its weekly window" exited 0 "keeps to its weekly window"
check "and writes nothing" wrote 0

found /tmp/bdedev-house-1/Fixture.Api/Fixture.Api.csproj error NU1903 Newtonsoft.Json 12.0.1 high GHSA-5crp-9r3c-p9vr | state fixture
release
check "an advisory a test plants outside the checkout is not one of ours" exited 0 "keeps to its weekly window"

echo "error CS0103: nothing to do with a package" | state unrelated
release
check "a Build red for another reason starts nothing" exited 0 "keeps to its weekly window"
check "and asks for no issue" wrote 0

high | state older
touch "$STATE/older-gh"
release
check "a gh that knows no flag for escape sequences reads the log too" exited 0 "for GHSA-aaaa-bbbb-cccc"

high | state unlisted
echo '{"number": 5, "body": "## Open"}' > "$STATE/issue.json"
release
check "an update the dashboard does not list yet is ticked all the same" ticked "$patches"

high | state strangers
echo '[{"user": {"login": "a-stranger"}, "body": "<!-- urgent-renovate GHSA-aaaa-bbbb-cccc -->"}]' > "$STATE/comments.json"
release
check "a stranger's comment cannot mark an advisory as handled" exited 0 "for GHSA-aaaa-bbbb-cccc"

high | state undashed
echo '[]' > "$STATE/issues.json"
release
check "no dashboard fails, naming the advisory" exited 1 "GHSA-aaaa-bbbb-cccc Some.Package 1.2.3"

high | state down
touch "$STATE/down"
release
check "GitHub not answering fails" exited 1 "did not answer after 3 attempts"

state empty </dev/null
release
check "an empty log fails" exited 1 "its advisories are unknown"

workflow="$root/.github/workflows/urgent-renovate.yml"
holds() { grep -qF -- "$1" "$workflow"; }
check "the workflow waits on the name build.yml carries" holds "    workflows: [$(sed -n 's/^name: //p' "$root/.github/workflows/build.yml")]"
check "only a completed Build on main starts the workflow" holds "    branches: [main]"
check "only a push or the schedule counts, never a pull request" holds "contains(fromJSON('[\"push\", \"schedule\"]'), github.event.workflow_run.event)"
check "a fork's run never counts" holds "github.event.workflow_run.head_repository.full_name == github.repository"
check "the workflow reads no secret" test "$(grep -c 'secrets\.' "$workflow" || true)" -eq 0
check "its one write permission is issues" test "$(grep -E '^ +[a-z-]+: write' "$workflow" | xargs)" = "issues: write"
check "Renovate opens no pull request of its own for an advisory of any severity" \
  test "$(jq '.vulnerabilityAlerts.enabled == false and (.osvVulnerabilityAlerts // false) == false' "$root/renovate.json")" = true

exit "$fail"
