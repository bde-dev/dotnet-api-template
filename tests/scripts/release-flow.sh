#!/usr/bin/env bash
set -euo pipefail

source_root="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0
repo_slug=acme/widgets
real_dotnet="$(command -v dotnet)" || { echo "release-flow: no dotnet on PATH; the nuspec checks read XML through MSBuild" >&2; exit 1; }

pass() { echo "ok   $1"; }
flunk() {
  echo "FAIL $1" >&2
  failures=$((failures + 1))
}
same() {
  if [[ "$2" == "$3" ]]; then
    pass "$1"
  else
    flunk "$1: wanted '$3', got '$2'"
  fi
}

mkdir -p "$work/bin" "$work/fixtures" "$work/fake-feed"
cat > "$work/bin/gh" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
[[ "$1" == api ]] || { echo "gh stub: only 'gh api' is stubbed" >&2; exit 1; }
shift
jq_filter=""
path=""
paginate=0
while (($#)); do
  case "$1" in
    --paginate) paginate=1; shift ;;
    --jq) jq_filter="$2"; shift 2 ;;
    *) path="$1"; shift ;;
  esac
done
key="$(tr '/?&=' '____' <<<"$path")"
file="$GH_FIXTURES/$key"
echo "$path" >> "$GH_LOG"
if [[ -f "$file.fail-once" ]]; then
  cat "$file.fail-once" >&2
  rm -f "$file.fail-once"
  exit 1
fi
if [[ -f "$file.fail" ]]; then
  cat "$file.fail" >&2
  exit 1
fi
[[ -f "$file" ]] || { echo "gh stub: no fixture for $path" >&2; exit 1; }
pages=("$file")
if ((paginate)) && [[ -f "$file.page2" ]]; then
  pages+=("$file.page2")
fi
for page in "${pages[@]}"; do
  if [[ -n "$jq_filter" ]]; then jq -r "$jq_filter" "$page"; else cat "$page"; fi
done
SH
cat > "$work/bin/dotnet" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
printf '%s\n' "$*" >> "$DOTNET_LOG"
if [[ "${1:-} ${2:-}" == "nuget push" ]]; then
  package="$3"
  spec="$(unzip -p "$package" '*.nuspec')"
  id="$(sed -nE 's|.*<id>([^<]*)</id>.*|\1|p' <<<"$spec" | head -1)"
  version="$(sed -nE 's|.*<version>([^<]*)</version>.*|\1|p' <<<"$spec" | head -1)"
  target="$FAKE_FEED/${id,,}/${version,,}/${id,,}.${version,,}.nupkg"
  if [[ -f "$target" ]]; then
    echo "Response status code does not indicate success: 409 (Conflict)."
    exit 1
  fi
  mkdir -p "$(dirname "$target")"
  cp "$package" "$target"
  echo "Your package was pushed."
  exit 0
fi
if [[ "${1:-} ${2:-}" == "new bde-webapi" ]]; then
  exit 0
fi
if [[ "${1:-} ${2:-}" == "new install" ]]; then
  cp nuget.config "$INSTALL_RECORD"
  [[ -n "${GITHUB_TOKEN:-}" ]] || { echo "401 (Unauthorized): the feed was asked with no token" >&2; exit 103; }
  [[ -z "${INSTALL_FAILS:-}" ]] || { echo "the feed refused the install" >&2; exit 103; }
  wanted="${3#*::}"
  [[ "$wanted" != "$3" ]] || wanted=9.9.9
  echo "Success: bdedev.templates@$wanted installed the following templates:"
  exit 0
fi
exec "$REAL_DOTNET" "$@"
SH
cat > "$work/bin/docker" <<'SH'
#!/usr/bin/env bash
case "$1" in
  image) [[ "${DOCKER_INSPECT:-ok}" == ok ]] || { echo "Error: No such image" >&2; exit 1; } ;;
  run)
    printf '%s\n' "$*" > "$DOCKER_RECORD"
    printf '%s' "${DOCKER_RUN_OUTPUT:-}"
    exit "${DOCKER_RUN_STATUS:-0}"
    ;;
esac
SH
chmod +x "$work/bin/gh" "$work/bin/dotnet" "$work/bin/docker"
export PATH="$work/bin:$PATH"
export REAL_DOTNET="$real_dotnet"
export GH_FIXTURES="$work/fixtures"
export FAKE_FEED="$work/fake-feed"
export INSTALL_RECORD="$work/install-config.xml"
export GITHUB_REPOSITORY="$repo_slug"
export GITHUB_REPOSITORY_OWNER="${repo_slug%%/*}"
export GITHUB_RUN_ID=999
export DOCKER_RECORD="$work/docker-run.txt"
export GH_LOG="$work/gh-calls.log"
: > "$GH_LOG"
export DOTNET_LOG="$work/dotnet-calls.log"
: > "$DOTNET_LOG"
export LOOKUP_ATTEMPTS=1 LOOKUP_WAIT=0 FEED_ATTEMPTS=1 FEED_WAIT=0 EVIDENCE_ATTEMPTS=1 EVIDENCE_WAIT=0
export FEED_DOWNLOAD="file://$FAKE_FEED" CANDIDATE_FEED="file://$FAKE_FEED"
export GITHUB_TOKEN=test_token

fixture_path() {
  echo "$GH_FIXTURES/$(tr '/?&=' '____' <<<"$1")"
}

fixture() {
  cat > "$(fixture_path "$1")"
}

clear_fixtures() {
  rm -f "${GH_FIXTURES:?}"/*
}

run_fixture() {
  local id="$1" path="$2" conclusion="$3" sha="${4:-0000}" head_repo="${5:-1}" referenced="${6:-}" status="${7:-completed}"
  jq -n --argjson id "$id" --arg path "$path" --arg conclusion "$conclusion" --arg sha "$sha" --argjson head "$head_repo" \
    --arg referenced "$referenced" --arg status "$status" --arg repo "$repo_slug" '
    {id: $id, path: $path, event: "push", head_branch: "main", head_sha: $sha, status: $status,
     conclusion: (if $conclusion == "null" then null else $conclusion end),
     repository: {id: 1}, head_repository: {id: $head},
     referenced_workflows: [($referenced | split(",")[] | select(. != "") | {path: "\($repo)/\(.)@\($sha)"})]}' |
    fixture "repos/$repo_slug/actions/runs/$id"
}

artifact_list() {
  local name="$1" entry entries="" created
  shift
  created="$(date -u -d "${ARTIFACT_AGE:-1 hour} ago" +%Y-%m-%dT%H:%M:%SZ)"
  for entry in "$@"; do
    entries+="${entries:+,}{\"name\": \"$name\", \"id\": ${entry#*:}, \"expired\": false, \"created_at\": \"$created\", \"workflow_run\": {\"id\": ${entry%%:*}}}"
  done
  echo "{\"artifacts\": [$entries]}"
}

artifact_fixture() {
  local name="$1"
  shift
  artifact_list "$name" "$@" | fixture "repos/$repo_slug/actions/artifacts?name=$name&per_page=100"
  rm -f "$(fixture_path "repos/$repo_slug/actions/artifacts?name=$name&per_page=100").page2"
}

artifact_page2() {
  local name="$1"
  shift
  artifact_list "$name" "$@" > "$(fixture_path "repos/$repo_slug/actions/artifacts?name=$name&per_page=100").page2"
}

artifact_zip() {
  local id="$1" file="$2" content="$3" dir="$work/zip-$1-$RANDOM"
  mkdir -p "$dir"
  printf '%s\n' "$content" > "$dir/$file"
  (cd "$dir" && zip -q "$dir.zip" "$file")
  cp "$dir.zip" "$(fixture_path "repos/$repo_slug/actions/artifacts/$id/zip")"
}

new_repo() {
  local dir="$work/$1"
  rm -rf "$dir" "$dir.origin"
  git init --quiet --bare --initial-branch=main "$dir.origin"
  git init --quiet --initial-branch=main "$dir"
  git -C "$dir" config user.email dev@example.com
  git -C "$dir" config user.name dev
  git -C "$dir" remote add origin "$dir.origin"
  mkdir -p "$dir/scripts" "$dir/packages/BdeDev.Opinion"
  cp "$source_root"/scripts/*.sh "$source_root/scripts/NuspecRead.proj" "$dir/scripts/"
  printf '<Project Sdk="Microsoft.NET.Sdk" />\n' > "$dir/packages/BdeDev.Opinion/BdeDev.Opinion.csproj"
  printf '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <PackageId>BdeDev.Templates</PackageId>\n  </PropertyGroup>\n</Project>\n' > "$dir/BdeDev.Templates.csproj"
  echo 1 > "$dir/packages/BdeDev.Opinion/opinion.txt"
  mkdir -p "$dir/templates/WebApi/.template.config"
  jq -n '{symbols: {
    database: {type: "parameter", datatype: "choice", defaultValue: "none", choices: [{choice: "none"}, {choice: "postgres"}]},
    postgres: {type: "computed", value: "(database == \"postgres\" || messaging == \"wolverine\")"},
    messaging: {type: "parameter", datatype: "choice", defaultValue: "none", choices: [{choice: "none"}, {choice: "wolverine"}]},
    wolverine: {type: "computed", value: "(messaging == \"wolverine\")"}
  }}' > "$dir/templates/WebApi/.template.config/template.json"
  echo artifacts/ > "$dir/.gitignore"
  git -C "$dir" add -A
  git -C "$dir" commit --quiet -m start
  git -C "$dir" push --quiet origin main
  echo "$dir"
}

commit_in() {
  local dir="$1" file="$2"
  mkdir -p "$(dirname "$dir/$file")"
  echo "$RANDOM$RANDOM" >> "$dir/$file"
  git -C "$dir" add -A
  git -C "$dir" commit --quiet -m "change $file"
  git -C "$dir" push --quiet origin main
  git -C "$dir" rev-parse HEAD
}

tag_in() {
  git -C "$1" tag "$2" "${3:-HEAD}"
  git -C "$1" push --quiet origin "refs/tags/$2"
}

feed_versions() {
  local id="$1" versions="" v
  shift
  for v in "$@"; do versions+="${versions:+,}{\"name\": \"$v\"}"; done
  fixture "users/${repo_slug%%/*}/packages/nuget/$id/versions" <<<"[$versions]"
}

feed() {
  fixture "repos/$repo_slug" <<<'{"owner": {"type": "User"}}'
  feed_versions BdeDev.Templates "$@"
  feed_versions BdeDev.Opinion "$@"
}

announced() {
  local tags="" tag
  for tag in "$@"; do tags+="${tags:+,}{\"tag_name\": \"$tag\"}"; done
  fixture "repos/$repo_slug/releases?per_page=100" <<<"[$tags]"
}

no_tag_deletion_advised() {
  if [[ "$2" == *"--delete"* || "$2" == *"remove the tag"* || "$2" == *"delete the tag"* ]]; then
    flunk "$1: the message advises deleting a tag: $2"
  else
    pass "$1"
  fi
}

pull_for() {
  local sha="$1" number="$2" branch="$3" email="$4"
  fixture "repos/$repo_slug/commits/$sha/pulls" <<<"[{\"number\": $number, \"merged_at\": \"2026-01-01T00:00:00Z\", \"base\": {\"ref\": \"main\"}}]"
  fixture "repos/$repo_slug/pulls/$number" <<<"{\"head\": {\"ref\": \"$branch\", \"repo\": {\"full_name\": \"$repo_slug\"}}}"
  fixture "repos/$repo_slug/pulls/$number/commits" <<<"[{\"commit\": {\"author\": {\"email\": \"$email\"}}}]"
}

remote_tags() {
  git -C "$1" ls-remote --tags "$1.origin" | awk '{print $2}' | sed 's|refs/tags/||' | sort | paste -sd' ' -
}

remote_main() {
  git -C "$1" ls-remote "$1.origin" refs/heads/main | awk '{print $1}'
}

expect() {
  local name="$1" want_status="$2" want_text="$3"
  shift 3
  local out status=0
  out="$("$@" 2>&1)" || status=$?
  if [[ "$status" == "$want_status" && "$out" == *"$want_text"* ]]; then
    pass "$name"
  else
    flunk "$name: wanted exit $want_status with '$want_text', got exit $status: $out"
  fi
}

expect_line() {
  local name="$1" want_status="$2" want_line="$3"
  shift 3
  local out status=0
  out="$("$@" 2>&1)" || status=$?
  if [[ "$status" == "$want_status" ]] && grep -qxF -- "$want_line" <<<"$out"; then
    pass "$name"
  else
    flunk "$name: wanted exit $want_status with the exact line '$want_line', got exit $status: $out"
  fi
}

calls_to() {
  grep -c -- "$1" "$GH_LOG" || true
}

no_proof_written() {
  if [[ -e "$work/proof-out/proof.json" ]]; then
    flunk "$1: proof.json was written"
  else
    pass "$1"
  fi
}

count_lines() {
  sed '/^$/d' <<<"$1" | wc -l
}
text_check() {
  local name="$1"
  shift
  if "$@"; then
    pass "text check: $name"
  else
    flunk "text check: $name"
  fi
}
has_all() {
  local haystack="$1" needle
  shift
  for needle in "$@"; do
    [[ "$haystack" == *"$needle"* ]] || return 1
  done
}
job_block() {
  awk -v job="  $2:" '$0 == job { inside = 1; print; next } inside && /^  [A-Za-z0-9_-]+:$/ { exit } inside { print }' "$source_root/.github/workflows/$1"
}

echo "--- auto-release cut"
clear_fixtures
repo="$(new_repo cut)"
tag_in "$repo" v0.1.0
feed 0.1.0
announced v0.1.0
renovate_sha="$(commit_in "$repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$renovate_sha" 7 renovate/thing bot@renovateapp.com
main_before="$(remote_main "$repo")"
out_file="$work/cut.out"
: > "$out_file"
expect "a Renovate-only range cuts the next patch's rc.1" 0 "cut v0.1.1-rc.1 on $renovate_sha" \
  env GITHUB_OUTPUT="$out_file" "$repo/scripts/auto-release.sh" cut
same "the cut writes its tag and the commit it judged to GITHUB_OUTPUT" "$(paste -sd' ' "$out_file")" "tag=v0.1.1-rc.1 sha=$renovate_sha"
same "the candidate tag on origin points at the commit it judged" "$(git -C "$repo.origin" rev-parse 'v0.1.1-rc.1^{commit}')" "$renovate_sha"
same "origin's main is unchanged by the cut" "$(remote_main "$repo")" "$main_before"

feed_versions BdeDev.Templates 0.1.0 0.1.1-rc.1
feed_versions BdeDev.Opinion 0.1.0
expect "a candidate on the judged commit with some packages on the feed and no release fails red, naming its state" 1 "v0.1.1-rc.1 on $renovate_sha has 1 of its 2 packages on the feed but was never promoted to v0.1.1" \
  "$repo/scripts/auto-release.sh" cut
feed 0.1.0 0.1.1-rc.1
: > "$out_file"
status=0
message="$(env GITHUB_OUTPUT="$out_file" "$repo/scripts/auto-release.sh" cut 2>&1)" || status=$?
same "a re-run on a commit whose published candidate was never promoted exits 1 instead of carrying on" "$status" 1
same "that re-run hands nothing on to GITHUB_OUTPUT" "$(cat "$out_file")" ""
if [[ "$message" == *"has 2 of its 2 packages on the feed but was never promoted to v0.1.1"* && "$message" == *"re-run the failed jobs of the run that started v0.1.1-rc.1"* && "$message" == *"otherwise cut the next release by hand"* ]]; then
  pass "the failure names the candidate's state and the hand step"
else
  flunk "the failure names the candidate's state and the hand step: $message"
fi
no_tag_deletion_advised "the failure does not advise deleting a tag" "$message"

feed 0.1.0
expect "a candidate on the judged commit that published nothing is passed over for the next number" 0 "cut v0.1.1-rc.2 on $renovate_sha" \
  "$repo/scripts/auto-release.sh" cut

hand_sha="$(commit_in "$repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$hand_sha" 8 feature/by-hand dev@example.com
expect "a hand change cuts nothing" 0 "is not Renovate's work alone since v0.1.0" "$repo/scripts/auto-release.sh" cut
same "origin's tags are unchanged by the declined cut" "$(remote_tags "$repo")" "v0.1.0 v0.1.1-rc.1 v0.1.1-rc.2"

pull_for "$hand_sha" 8 renovate/thing dev@example.com
expect "a renovate/ branch with a commit Renovate did not author cuts nothing" 0 "is not Renovate's work alone" "$repo/scripts/auto-release.sh" cut

echo "gh: Resource not accessible by integration (HTTP 403)" > "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Opinion/versions").fail"
expect "cut exits 1 naming packages: read when the stubbed versions listing for BdeDev.Opinion answers 403" 1 "the workflow token could not read the versions of BdeDev.Opinion on the feed (users/acme/packages/nuget/BdeDev.Opinion/versions); the job needs packages: read" \
  "$repo/scripts/auto-release.sh" cut
rm -f "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Opinion/versions").fail"

tooling_repo="$(new_repo tooling)"
tag_in "$tooling_repo" v0.1.0
feed 0.1.0
announced v0.1.0
commit_in "$tooling_repo" tests/only.txt >/dev/null
expect "a change to tooling alone cuts nothing" 0 "nothing a consumer receives changed since v0.1.0" "$tooling_repo/scripts/auto-release.sh" cut

stable_repo="$(new_repo stable-states)"
tag_in "$stable_repo" v0.1.0
stable_sha="$(commit_in "$stable_repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$stable_sha" 11 renovate/thing bot@renovateapp.com
tag_in "$stable_repo" v0.1.1-rc.1
tag_in "$stable_repo" v0.1.1
feed_versions BdeDev.Templates 0.1.0 0.1.1-rc.1 0.1.1
feed_versions BdeDev.Opinion 0.1.0 0.1.1-rc.1
announced v0.1.0 v0.1.1-rc.1
expect "cut exits 1 when the stable tag on the judged commit has 1 of its 2 packages on the feed" 1 "v0.1.1 on $stable_sha has only 1 of its 2 packages on the feed" \
  "$stable_repo/scripts/auto-release.sh" cut
feed 0.1.0 0.1.1-rc.1 0.1.1
expect "cut on the stable tag's own commit exits 1 when its packages are all on the feed but no GitHub Release is listed, rather than declining on an empty range" 1 "v0.1.1 on $stable_sha has all 2 of its packages on the feed but no GitHub Release" \
  "$stable_repo/scripts/auto-release.sh" cut
feed 0.1.0 0.1.1-rc.1
expect "a stable tag that published nothing fails red" 1 "v0.1.1 on $stable_sha published none of its 2 packages" \
  "$stable_repo/scripts/auto-release.sh" cut
after_unpublished="$(commit_in "$stable_repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$after_unpublished" 16 renovate/thing bot@renovateapp.com
tags_before="$(remote_tags "$stable_repo")"
expect "a later Renovate merge is not released on top of a stable tag that published nothing" 1 "v0.1.1 on $stable_sha published none of its 2 packages" \
  "$stable_repo/scripts/auto-release.sh" cut
same "and no tag is pushed" "$(remote_tags "$stable_repo")" "$tags_before"
git -C "$stable_repo" checkout --quiet "$stable_sha"
feed 0.1.0 0.1.1-rc.1 0.1.1
announced v0.1.0 v0.1.1-rc.1 v0.1.1
expect "a finished stable release on the judged commit leaves nothing to cut" 0 "nothing a consumer receives changed since v0.1.1" \
  "$stable_repo/scripts/auto-release.sh" cut

super_repo="$(new_repo superseded)"
tag_in "$super_repo" v0.1.0
earlier="$(commit_in "$super_repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$earlier" 12 renovate/thing bot@renovateapp.com
later="$(commit_in "$super_repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$later" 13 renovate/thing bot@renovateapp.com
tag_in "$super_repo" v0.1.1 "$later"
git -C "$super_repo" checkout --quiet "$earlier"
feed 0.1.0 0.1.1
announced v0.1.0 v0.1.1
expect "a re-run of an earlier commit whose changes a later commit's finished release carries declines as superseded" 0 "were released by v0.1.1 on $later, a later commit, which supersedes this run" \
  "$super_repo/scripts/auto-release.sh" cut
announced v0.1.0
status=0
message="$("$super_repo/scripts/auto-release.sh" cut 2>&1)" || status=$?
if ((status == 1)) && [[ "$message" == *"v0.1.1 on $later has all 2 of its packages on the feed but no GitHub Release, which its run writes only after its canary passes, so no candidate of 0.1.1 can be cut"* ]]; then
  pass "cut exits 1 naming v0.1.1 on its own later commit when v0.1.1 has no GitHub Release listed"
else
  flunk "cut exits 1 naming v0.1.1 on its own later commit when v0.1.1 has no GitHub Release listed: exit $status: $message"
fi
no_tag_deletion_advised "the v<next> failure does not advise deleting a tag" "$message"
if [[ "$message" == *"GitHub allows re-runs only within 30 days"* ]]; then
  pass "the hand step says GitHub allows re-runs only within 30 days"
else
  flunk "the hand step does not say GitHub allows re-runs only within 30 days: $message"
fi

minor_repo="$(new_repo minor-superseded)"
tag_in "$minor_repo" v0.10.7
judged_a="$(commit_in "$minor_repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$judged_a" 14 renovate/thing bot@renovateapp.com
descendant_b="$(commit_in "$minor_repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$descendant_b" 15 feature/by-hand dev@example.com
tag_in "$minor_repo" v0.11.0 "$descendant_b"
git -C "$minor_repo" checkout --quiet "$judged_a"
feed 0.10.7 0.11.0
announced v0.10.7 v0.11.0
: > "$work/cut.out"
expect "a re-run of A declines as superseded by a finished v0.11.0 on B, a descendant of A, instead of cutting v0.10.8-rc.1" 0 "were released by v0.11.0 on $descendant_b, a later commit, which supersedes this run" \
  env GITHUB_OUTPUT="$work/cut.out" "$minor_repo/scripts/auto-release.sh" cut
same "the superseded run tags nothing and writes nothing to GITHUB_OUTPUT" "$(remote_tags "$minor_repo") [$(cat "$work/cut.out")]" "v0.10.7 v0.11.0 []"
if ! git -C "$minor_repo" rev-parse --verify --quiet refs/tags/v0.10.8-rc.1 >/dev/null; then
  tag_in "$minor_repo" v0.10.8-rc.1 "$judged_a"
fi
feed 0.10.7 0.10.8-rc.1 0.11.0
expect "with a published, never promoted v0.10.8-rc.1 on A, the re-run still declines as superseded by v0.11.0 rather than exiting 1" 0 "were released by v0.11.0 on $descendant_b" \
  "$minor_repo/scripts/auto-release.sh" cut
announced v0.10.7
expect "an unfinished v0.11.0 on B does not supersede A, so the published v0.10.8-rc.1 on A fails the run" 1 "v0.10.8-rc.1 on $judged_a has 2 of its 2 packages on the feed but was never promoted" \
  "$minor_repo/scripts/auto-release.sh" cut

status=0
message="$(cd "$minor_repo" && scripts/auto-release.sh summary v0.10.8-rc.1 "" 2>&1)" || status=$?
if ((status == 1)) && [[ "$message" == *"v0.10.8-rc.1 on $judged_a has all 2 of its packages on the feed but no GitHub Release"* && "$message" == *"re-run the failed jobs of the run that started v0.10.8-rc.1"* && "$message" == *"GitHub allows re-runs only within 30 days"* ]]; then
  pass "summary exits 1 naming the candidate's state, the hand step and the 30-day limit"
else
  flunk "summary exits 1 naming the candidate's state, the hand step and the 30-day limit: exit $status: $message"
fi
expect "summary of a run that failed before its cut exits 1 and says nothing was published" 1 "failed before it cut a candidate, so it published nothing" \
  bash -c "cd '$minor_repo' && scripts/auto-release.sh summary '' ''"
echo "gh: Bad Gateway (HTTP 502)" > "$(fixture_path "repos/$repo_slug/releases?per_page=100").fail"
status=0
message="$(cd "$minor_repo" && scripts/auto-release.sh summary v0.10.8-rc.1 "" 2>&1)" || status=$?
if ((status == 1)) && [[ "$message" == *"re-run the failed jobs of the run that started v0.10.8-rc.1"* && "$message" == *"the state of v0.10.8-rc.1 could not be read; the hand step above still applies"* ]]; then
  pass "summary still prints the hand step, then says the state lookup failed, when the releases API fails"
else
  flunk "summary still prints the hand step, then says the state lookup failed, when the releases API fails: exit $status: $message"
fi
rm -f "$(fixture_path "repos/$repo_slug/releases?per_page=100").fail"

announced v0.10.7 v0.11.0
run_fixture 999 .github/workflows/auto-release.yml null "$judged_a" 1 ".github/workflows/release.yml,.github/workflows/consumer.yml" in_progress
artifact_fixture canary-0.10.8-rc.1 999:9981
artifact_zip 9981 canary.json "$(jq -cn --arg commit "$judged_a" '{version: "0.10.8-rc.1", tag: "v0.10.8-rc.1", commit: $commit, run: "999"}')"
: > "$work/promote.out"
expect "re-running a failed promote on A declines as superseded by the finished v0.11.0 on B" 0 "were released by v0.11.0 on $descendant_b, a later commit, which supersedes this run" \
  env GITHUB_OUTPUT="$work/promote.out" bash -c "cd '$minor_repo' && scripts/auto-release.sh promote v0.10.8-rc.1 '$judged_a'"
same "the superseded promote tags nothing on origin and writes no tag output" "$(remote_tags "$minor_repo") [$(cat "$work/promote.out")]" "v0.10.7 v0.10.8-rc.1 v0.11.0 []"
git -C "$minor_repo" tag v0.10.8 "$judged_a"
git -C "$minor_repo" fetch --quiet origin
expect "a re-run stable publish of v0.10.8 on A fails at the gate as superseded by the finished v0.11.0 on B" 1 "v0.10.8 is superseded by v0.11.0 on $descendant_b" \
  bash -c "cd '$minor_repo' && scripts/release-gate.sh v0.10.8"
mkdir -p "$work/held-release"
git -C "$minor_repo" tag -d v0.11.0 >/dev/null
feed_snapshot="$(find "$FAKE_FEED" -type f | sort)"
expect "publish.sh with the gate's earlier v0.10.8 and A held fixed refuses once v0.11.0 is finished on B, fetching the tag fresh" 1 "v0.10.8 is superseded by v0.11.0 on $descendant_b" \
  bash -c "cd '$minor_repo' && scripts/publish.sh '$work/held-release' v0.10.8 '$judged_a'"
same "the refused publish pushed nothing to the fake feed" "$(find "$FAKE_FEED" -type f | sort)" "$feed_snapshot"
echo "gh: Not Found (HTTP 404)" > "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Opinion/versions").fail"
: > "$GH_LOG"
expect "publish.sh stops when a package of the newer v0.11.0 answers 404, after EVIDENCE_ATTEMPTS=2" 1 "the state of v0.11.0, a newer release on a commit that descends from this one, could not be read" \
  env EVIDENCE_ATTEMPTS=2 bash -c "cd '$minor_repo' && scripts/publish.sh '$work/held-release' v0.10.8 '$judged_a'"
same "the 404'd versions read was tried twice" "$(calls_to 'nuget/BdeDev.Opinion/versions')" 2
expect "auto-release.sh superseded exits 1, not an empty answer, when the newer release's package answers 404" 1 "could not be read" \
  bash -c "cd '$minor_repo' && scripts/auto-release.sh superseded '$judged_a' v0.10.8"
rm -f "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Opinion/versions").fail"
announced v0.10.7
artifact_fixture canary-0.10.8-rc.1
expect "with v0.11.0 unfinished, the gate goes on past supersession to the canary check" 1 "none with a green canary" \
  bash -c "cd '$minor_repo' && scripts/release-gate.sh v0.10.8"
git -C "$minor_repo" tag -d v0.10.8 >/dev/null

set_repo="$(new_repo own-set)"
tag_in "$set_repo" v0.1.0
mkdir -p "$set_repo/packages/BdeDev.Later"
printf '<Project Sdk="Microsoft.NET.Sdk" />\n' > "$set_repo/packages/BdeDev.Later/BdeDev.Later.csproj"
set_sha="$(commit_in "$set_repo" packages/BdeDev.Opinion/opinion.txt)"
pull_for "$set_sha" 16 renovate/thing bot@renovateapp.com
feed 0.1.0
echo "gh: Not Found (HTTP 404)" > "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Later/versions").fail"
announced v0.1.0
same "the judged commit packs 3 packages and v0.1.0's commit packs 2" \
  "$(cd "$set_repo" && scripts/feed.sh ids HEAD | wc -l) $(cd "$set_repo" && scripts/feed.sh ids v0.1.0 | wc -l)" "3 2"
: > "$GH_LOG"
expect "v0.1.0 counts as finished against its own commit's 2 packages, though HEAD packs a third whose versions API answers 404" 0 "cut v0.1.1-rc.1 on $set_sha" \
  "$set_repo/scripts/auto-release.sh" cut
same "judging v0.1.0 never asked the feed about BdeDev.Later, which only HEAD packs" "$(calls_to 'nuget/BdeDev.Later/versions')" 0
feed 0.1.0 0.1.1-rc.1
expect "a 404 from the versions API counts as the package not on the feed, so the candidate on the judged commit has 2 of its 3 packages" 1 "v0.1.1-rc.1 on $set_sha has 2 of its 3 packages on the feed but was never promoted" \
  "$set_repo/scripts/auto-release.sh" cut
rm -f "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Later/versions").fail"

first_repo="$(new_repo first)"
feed 9.9.9
announced
expect "with no release tag the first release is by hand" 0 "release the first one by hand" "$first_repo/scripts/auto-release.sh" cut

echo "--- auto-release promote"
clear_fixtures
feed 0.1.0
announced v0.1.0
canary_record() {
  jq -cn --arg version "$1" --arg tag "v$1" --arg commit "$2" --arg run "$3" '{version: $version, tag: $tag, commit: $commit, run: $run}'
}
repo="$(new_repo promote)"
tag_in "$repo" v0.1.0
judged="$(commit_in "$repo" packages/BdeDev.Opinion/opinion.txt)"
tag_in "$repo" v0.1.1-rc.1
run_fixture 999 .github/workflows/auto-release.yml null "$judged" 1 ".github/workflows/release.yml,.github/workflows/consumer.yml" in_progress
artifact_fixture canary-0.1.1-rc.1 999:9991
artifact_zip 9991 canary.json "$(canary_record 0.1.1-rc.1 "$judged" 999)"
main_before="$(remote_main "$repo")"
out_file="$work/promote.out"
: > "$out_file"
expect "promote tags v0.1.1 on the judged commit given run 999's canary record for v0.1.1-rc.1 on that commit" 0 "promoted v0.1.1-rc.1 to v0.1.1 on $judged" \
  env GITHUB_OUTPUT="$out_file" bash -c "cd '$repo' && git checkout --quiet '$judged' && scripts/auto-release.sh promote v0.1.1-rc.1 '$judged'"
same "the promotion writes the stable tag to GITHUB_OUTPUT" "$(cat "$out_file")" "tag=v0.1.1"
same "the stable tag on origin points at the candidate's commit" "$(git -C "$repo.origin" rev-parse 'v0.1.1^{commit}')" "$judged"
same "origin's main is unchanged by the promotion" "$(remote_main "$repo")" "$main_before"
status=0
message="$(cd "$repo" && scripts/auto-release.sh promote v0.1.1-rc.1 "$judged" 2>&1)" || status=$?
if ((status == 1)) && [[ "$message" == *"v0.1.1 is already tagged"* ]]; then
  pass "promoting a candidate whose stable tag exists fails red"
else
  flunk "promoting a candidate whose stable tag exists fails red: exit $status: $message"
fi
no_tag_deletion_advised "the promotion failure does not advise deleting a tag" "$message"

repo="$(new_repo promote-other)"
tag_in "$repo" v0.1.0
judged="$(commit_in "$repo" packages/BdeDev.Opinion/opinion.txt)"
tag_in "$repo" v0.1.1-rc.1
git -C "$repo" checkout --quiet "$judged"
run_fixture 901 .github/workflows/release.yml success "$judged" 1 ".github/workflows/consumer.yml"
artifact_fixture canary-0.1.1-rc.1 901:9011
artifact_zip 9011 canary.json "$(canary_record 0.1.1-rc.1 "$judged" 901)"
expect "promote exits 1 when the only canary record for the candidate is from run 901, not this run 999" 1 "is not from this run" \
  bash -c "cd '$repo' && scripts/auto-release.sh promote v0.1.1-rc.1 '$judged'"
same "no stable tag from another run's canary" "$(remote_tags "$repo")" "v0.1.0 v0.1.1-rc.1"
run_fixture 999 .github/workflows/auto-release.yml null "$judged" 1 ".github/workflows/release.yml,.github/workflows/consumer.yml" in_progress
artifact_fixture canary-0.1.1-rc.1 999:9992
artifact_zip 9992 canary.json "$(canary_record 0.1.1-rc.1 0000000000000000000000000000000000000000 999)"
expect "promote exits 1 when this run's canary record names another commit" 1 "is not for v0.1.1-rc.1 on $judged" \
  bash -c "cd '$repo' && scripts/auto-release.sh promote v0.1.1-rc.1 '$judged'"
artifact_fixture canary-0.1.1-rc.1
expect "promote exits 1 when no canary record from this run is listed" 1 "no green canary record of it from this run was found after 1 attempt(s)" \
  bash -c "cd '$repo' && scripts/auto-release.sh promote v0.1.1-rc.1 '$judged'"
artifact_fixture canary-0.1.1-rc.1 999:9993
artifact_zip 9993 canary.json "$(canary_record 0.1.1-rc.1 "$judged" 999)"
echo "gh: HTTP 403 Resource not accessible by integration" > "$(fixture_path "repos/$repo_slug/actions/artifacts/9993/zip").fail"
: > "$GH_LOG"
expect "promote exits 1 on a stubbed 403 for the canary download, with EVIDENCE_ATTEMPTS=3" 1 "the token may not download artifact 9993" \
  env EVIDENCE_ATTEMPTS=3 bash -c "cd '$repo' && scripts/auto-release.sh promote v0.1.1-rc.1 '$judged'"
same "the 403'd canary download was tried exactly once" "$(calls_to 'actions/artifacts/9993/zip')" 1
rm -f "$(fixture_path "repos/$repo_slug/actions/artifacts/9993/zip").fail"
artifact_zip 9993 canary.json "not json"
: > "$GH_LOG"
expect "promote exits 1 on a canary record that is not JSON, with EVIDENCE_ATTEMPTS=3" 1 "is not JSON" \
  env EVIDENCE_ATTEMPTS=3 bash -c "cd '$repo' && scripts/auto-release.sh promote v0.1.1-rc.1 '$judged'"
same "the malformed canary record was downloaded exactly once" "$(calls_to 'actions/artifacts/9993/zip')" 1
artifact_zip 9993 canary.json "$(canary_record 0.1.1-rc.1 "$judged" 999)"
echo "gh: HTTP 502 Bad Gateway" > "$(fixture_path "repos/$repo_slug/actions/artifacts/9993/zip").fail-once"
: > "$GH_LOG"
expect "promote tags v0.1.1 when the canary download fails once with a stubbed 502, within EVIDENCE_ATTEMPTS=2" 0 "promoted v0.1.1-rc.1 to v0.1.1 on $judged" \
  env EVIDENCE_ATTEMPTS=2 bash -c "cd '$repo' && scripts/auto-release.sh promote v0.1.1-rc.1 '$judged'"
same "the canary artifact was listed twice and downloaded twice" \
  "$(calls_to 'actions/artifacts?name=canary-0.1.1-rc.1') $(calls_to 'actions/artifacts/9993/zip')" "2 2"
same "after that promotion origin's v0.1.1 points at the judged commit" "$(git -C "$repo.origin" rev-parse 'v0.1.1^{commit}' 2>/dev/null)" "$judged"
if git -C "$repo" rev-parse --verify --quiet refs/tags/v0.1.1 >/dev/null; then
  git -C "$repo" tag -d v0.1.1 >/dev/null
fi
other="$(commit_in "$repo" packages/BdeDev.Opinion/opinion.txt)"
expect "a candidate that is not on the commit the run judged is refused" 1 "not on $other, the commit this run judged" \
  bash -c "cd '$repo' && scripts/auto-release.sh promote v0.1.1-rc.1 '$other'"

echo "--- evidence and proof"
clear_fixtures
repo="$(new_repo proof)"
tree="$(git -C "$repo" rev-parse 'HEAD^{tree}')"
proof_record() {
  jq -cn --arg tree "$1" --arg layer "$2" '{tree: $tree, layer: $layer}'
}
artifact_fixture "proof-$tree-full"
artifact_fixture "proof-$tree-default" 600:6001
artifact_zip 6001 proof.json "$(proof_record "$tree" default)"
run_fixture 600 .github/workflows/build.yml success
expect "a default proof from a successful Build run is found" 0 "is proven by proof-$tree-default from run 600" bash -c "cd '$repo' && scripts/proof.sh find default"
expect "a default proof does not stand for the full layer" 1 "has no full-layer proof" bash -c "cd '$repo' && scripts/proof.sh find full"
artifact_fixture "proof-$tree-full" 601:6011
artifact_zip 6011 proof.json "$(proof_record "$tree" full)"
run_fixture 601 .github/workflows/release.yml success 0000 1 .github/workflows/build.yml
expect "a full proof from a Release run that called Build is found for the full layer" 0 "from run 601" bash -c "cd '$repo' && scripts/proof.sh find full"
artifact_zip 6011 proof.json "$(proof_record 0000 full)"
expect "a proof whose record names another tree does not count" 1 "records another tree or layer" bash -c "cd '$repo' && scripts/proof.sh find full"
artifact_zip 6011 proof.json "$(proof_record "$tree" full)"
run_fixture 601 .github/workflows/release.yml failure 0000 1 .github/workflows/build.yml
expect "a proof from a run that did not succeed does not count" 1 "not a successful run" bash -c "cd '$repo' && scripts/proof.sh find full"
run_fixture 601 .github/workflows/build.yml success 0000 2
expect "a proof from a run whose head repository is not this repository does not count" 1 "not a successful run" bash -c "cd '$repo' && scripts/proof.sh find full"
expect "nor does it when the lookup may take the run it is asked from" 1 "not a successful run" \
  env GITHUB_RUN_ID=601 bash -c "cd '$repo' && scripts/proof.sh find full --or-this-run"
jq '.head_repository = null' "$(fixture_path "repos/$repo_slug/actions/runs/601")" > "$work/deleted-fork.json"
fixture "repos/$repo_slug/actions/runs/601" < "$work/deleted-fork.json"
expect "a proof from a fork deleted since, whose run names no head repository, does not count" 1 "not a successful run" bash -c "cd '$repo' && scripts/proof.sh find full"
run_fixture 601 .github/workflows/elsewhere.yml success
expect "a proof uploaded by another workflow does not count" 1 "not a successful run" bash -c "cd '$repo' && scripts/proof.sh find full"
artifact_fixture "proof-$tree-full"
artifact_page2 "proof-$tree-full" 602:6021
artifact_zip 6021 proof.json "$(proof_record "$tree" full)"
run_fixture 602 .github/workflows/build.yml success
expect "a proof on the second page of the artifact list is found" 0 "from run 602" bash -c "cd '$repo' && scripts/proof.sh find full"
echo "gh: HTTP 502 Bad Gateway" > "$(fixture_path "repos/$repo_slug/actions/artifacts/6021/zip").fail-once"
: > "$GH_LOG"
expect "proof find lists again when a proof's download failed once, within EVIDENCE_ATTEMPTS=2" 0 "from run 602" \
  env EVIDENCE_ATTEMPTS=2 bash -c "cd '$repo' && scripts/proof.sh find full"
same "the artifact list was read twice and the download tried twice" \
  "$(calls_to 'actions/artifacts?name=proof-'"$tree"'-full') $(calls_to 'actions/artifacts/6021/zip')" "2 2"
echo "gh: HTTP 401 Bad credentials" > "$(fixture_path "repos/$repo_slug/actions/artifacts/6021/zip").fail"
: > "$GH_LOG"
expect "proof find stops at once on a 401, with attempts to spare" 2 "the token may not download artifact 6021" \
  env EVIDENCE_ATTEMPTS=3 bash -c "cd '$repo' && scripts/proof.sh find full"
same "the refused proof download was tried exactly once" "$(calls_to 'actions/artifacts/6021/zip')" 1
rm -f "$(fixture_path "repos/$repo_slug/actions/artifacts/6021/zip").fail"
artifact_zip 6021 proof.json "not json"
expect "proof find stops at once on a proof record that is not JSON" 2 "is not JSON" \
  env EVIDENCE_ATTEMPTS=3 bash -c "cd '$repo' && scripts/proof.sh find full"
echo 'not json' | fixture "repos/$repo_slug/actions/artifacts?name=proof-$tree-full&per_page=100"
rm -f "$(fixture_path "repos/$repo_slug/actions/artifacts?name=proof-$tree-full&per_page=100").page2"
expect "an artifact list that is not JSON is an error, never a missing proof" 2 "not the shape the artifacts API returns" bash -c "cd '$repo' && scripts/proof.sh find full"
rm -f "$(fixture_path "repos/$repo_slug/actions/artifacts?name=proof-$tree-full&per_page=100")"
expect "an unreadable artifact list is an error, never a missing proof" 2 "could not list the artifacts" bash -c "cd '$repo' && scripts/proof.sh find full"

weekly_find() {
  expect "$1" "$2" "$3" bash -c "cd '$repo' && scripts/proof.sh find full --younger-than-days 1"
}
artifact_zip 6031 proof.json "$(proof_record "$tree" full)"
run_fixture 603 .github/workflows/build.yml success
ARTIFACT_AGE="23 hours" artifact_fixture "proof-$tree-full" 603:6031
weekly_find "the weekly run is skipped by a full proof an hour short of a day old" 0 "is proven by proof-$tree-full from run 603"
ARTIFACT_AGE="25 hours" artifact_fixture "proof-$tree-full" 603:6031
weekly_find "a full proof an hour past a day old does not skip the weekly run" 1 "has no full-layer proof younger than 1 day(s)"
expect "that older proof still stands wherever no age is asked for" 0 "from run 603" bash -c "cd '$repo' && scripts/proof.sh find full"
ARTIFACT_AGE="1 hour" artifact_page2 "proof-$tree-full" 604:6041
artifact_zip 6041 proof.json "$(proof_record "$tree" full)"
run_fixture 604 .github/workflows/build.yml success
weekly_find "a young full proof counts beside an older one of the same tree" 0 "from run 604"
run_fixture 604 .github/workflows/build.yml failure
weekly_find "a young full proof from a run that did not succeed does not skip the weekly run" 1 "not a successful run"
artifact_fixture "proof-$tree-full"
artifact_fixture "proof-$tree-default" 600:6001
run_fixture 600 .github/workflows/build.yml success
weekly_find "a young default proof does not skip the weekly run" 1 "has no full-layer proof younger than 1 day(s)"
echo "{\"artifacts\": [{\"name\": \"proof-$tree-full\", \"id\": 6031, \"expired\": false, \"workflow_run\": {\"id\": 603}}]}" |
  fixture "repos/$repo_slug/actions/artifacts?name=proof-$tree-full&per_page=100"
weekly_find "an artifact with no creation time is an error, never an old or a young proof" 2 "not the shape the artifacts API returns"
expect "an age that is not a whole number of days is refused" 2 "usage:" bash -c "cd '$repo' && scripts/proof.sh find full --younger-than-days six"

full_cases=()
build_cases=()
for database in none postgres; do
  for messaging in none wolverine; do
    [[ "$messaging" == wolverine && "$database" != postgres ]] && continue
    build_cases+=("BdeDev.Templates.Tests.WebApiExecutionTests.EverySupportedCombinationRestoresAndBuildsCleanFromThisPack(args: [\"--database=$database\", \"--messaging=$messaging\"])")
    full_cases+=("BdeDev.Templates.Tests.WebApiExecutionTests.EveryCombinationPassesItsOwnStampedCi(args: [\"--database=$database\", \"--messaging=$messaging\"])")
  done
done
other_cases=("BdeDev.Templates.Tests.TestCommandTests.EveryCommandRunsOnTheTestHostsDotnet" "BdeDev.Templates.Tests.WebApiExecutionTests.AJwtStampStartsOnTheVariablesItsOwnComposeFilePasses")
full_cases+=("BdeDev.Templates.Tests.WebApiExecutionTests.EachSeededBreakTurnsTheDefaultStampsCiRed" "BdeDev.Templates.Tests.WebApiExecutionTests.APascalCaseStampNameIsNeverRefused(name: \"MyApi\")")

report() {
  local dir="$1" layer="$2" drop="${3:-}" outcome="${4:-}" case_name
  mkdir -p "$dir"
  {
    printf 'Discovering tests from BdeDev.Templates.Tests.dll\n\nDiscovered %s tests in assembly\n' "$((${#build_cases[@]} + ${#other_cases[@]} + ${#full_cases[@]}))"
    printf '  %s\n' "${build_cases[@]}" "${other_cases[@]}" "${full_cases[@]}"
  } > "$dir/cases.txt"
  printf '  %s\n' "${full_cases[@]}" > "$dir/full-layer-cases.txt"
  {
    printf '<TestRun><Results>\n'
    for case_name in "${build_cases[@]}" "${other_cases[@]}"; do
      [[ -n "$drop" && "$case_name" == *"$drop"* ]] && continue
      printf '<UnitTestResult testName="%s" outcome="%s" />\n' "${case_name//\"/"&quot;"}" "${outcome:-Passed}"
    done
    full_outcome=NotExecuted
    [[ "$layer" != full ]] || full_outcome=Passed
    for case_name in "${full_cases[@]}"; do
      [[ -n "$drop" && "$case_name" == *"$drop"* ]] && continue
      printf '<UnitTestResult testName="%s" outcome="%s" />\n' "${case_name//\"/"&quot;"}" "$full_outcome"
    done
    printf '</Results></TestRun>\n'
  } > "$dir/template-tests.trx"
}

report "$work/full" full
expect "a full run of every case the tree defines records a full-layer proof named for the tree" 0 "proof-$tree-full" bash -c "cd '$repo' && scripts/proof.sh record '$work/full' full '$work/proof-out'"
same "the proof records the tree, the layer, the cases and the combinations" \
  "$(jq -c '[.tree, .layer, .cases, .passed, .skipped, .combinations]' "$work/proof-out/proof.json")" \
  "[\"$tree\",\"full\",10,10,0,3]"
report "$work/default" default
expect "a default run that skips only the full-layer cases records a default-layer proof" 0 "proof-$tree-default" bash -c "cd '$repo' && scripts/proof.sh record '$work/default' default '$work/proof-out'"
record_refused() {
  local name="$1" text="$2" dir="$3" layer="$4"
  rm -rf "$work/proof-out"
  expect "$name: record exits 1" 1 "$text" bash -c "cd '$repo' && scripts/proof.sh record '$dir' '$layer' '$work/proof-out'"
  no_proof_written "$name: no proof.json is written"
}
record_refused "a default run read as full" "skipped 5 of 10" "$work/default" full
report "$work/partial" full EachSeededBreak
record_refused "a report missing one case the tree's test project defines, every combination present" "1 of the 10 cases this tree's test project defines are not in the report" "$work/partial" full
report "$work/ran-full-only" default
sed -i '/EachSeededBreakTurnsTheDefaultStampsCiRed/s/outcome="NotExecuted"/outcome="Passed"/' "$work/ran-full-only/template-tests.trx"
record_refused "a default run that ran a case marked full-layer-only" "skips every case marked full-layer-only, and it ran these: BdeDev.Templates.Tests.WebApiExecutionTests.EachSeededBreakTurnsTheDefaultStampsCiRed" "$work/ran-full-only" default
report "$work/skipped-other" default
sed -i 's/\(AJwtStampStartsOnTheVariablesItsOwnComposeFilePasses[^>]*outcome="\)Passed/\1NotExecuted/' "$work/skipped-other/template-tests.trx"
record_refused "a default run that skipped a case not marked full-layer-only" "may skip only the cases marked full-layer-only" "$work/skipped-other" default
report "$work/other-prefix" full
printf '    Acme.Elsewhere.ACaseOutsideTheBdeDevNamespace\n' >> "$work/other-prefix/cases.txt"
record_refused "a listed case named outside BdeDev. that the report lacks" "1 of the 11 cases this tree's test project defines are not in the report: Acme.Elsewhere.ACaseOutsideTheBdeDevNamespace" "$work/other-prefix" full
report "$work/failed" full "" Failed
record_refused "a report with failed cases" "neither passed nor were skipped" "$work/failed" full
report "$work/empty" full
printf '<TestRun><Results></Results></TestRun>\n' > "$work/empty/template-tests.trx"
record_refused "a report with no case" "holds no test case" "$work/empty" default
matching_everywhere() {
  local dir="$1" from="$2" to="$3" file
  for file in "$dir/cases.txt" "$dir/full-layer-cases.txt"; do
    FROM="$from" TO="$to" perl -i -ne 's/\Q$ENV{FROM}\E/$ENV{TO}/g; print unless $ENV{TO} eq "" && $_ =~ /^\s*$/' "$file"
  done
  FROM="${from//\"/"&quot;"}" TO="${to//\"/"&quot;"}" perl -i -pe 's/\Q$ENV{FROM}\E/$ENV{TO}/g' "$dir/template-tests.trx"
}
without_case() {
  local dir="$1" gone="$2"
  GONE="$gone" perl -i -ne 'print unless index($_, $ENV{GONE}) >= 0' "$dir/cases.txt" "$dir/full-layer-cases.txt"
  GONE="${gone//\"/"&quot;"}" perl -i -ne 'print unless index($_, $ENV{GONE}) >= 0' "$dir/template-tests.trx"
}
wolverine_build="${build_cases[2]}"
report "$work/combination-gone" default
without_case "$work/combination-gone" "$wolverine_build"
record_refused "a combination missing from the report and from the test project's own list alike" "1 of the 3 combinations template.json produces did not pass EverySupportedCombinationRestoresAndBuildsCleanFromThisPack: $wolverine_build" "$work/combination-gone" default
report "$work/combinations-all-gone" default
without_case "$work/combinations-all-gone" "EverySupportedCombinationRestoresAndBuildsCleanFromThisPack"
record_refused "every combination missing from the report and the list" "3 of the 3 combinations template.json produces did not pass" "$work/combinations-all-gone" default
report "$work/combination-twice" default
printf '  %s\n' "$wolverine_build" >> "$work/combination-twice/cases.txt"
sed -i "s|</Results>|<UnitTestResult testName=\"${wolverine_build//\"/"\&quot;"}\" outcome=\"Passed\" /></Results>|" "$work/combination-twice/template-tests.trx"
record_refused "a combination that ran twice, listed twice" "names these cases more than once: $wolverine_build" "$work/combination-twice" default
report "$work/combination-swapped" default
matching_everywhere "$work/combination-swapped" 'FromThisPack(args: ["--database=postgres", "--messaging=wolverine"])' 'FromThisPack(args: ["--database=mysql", "--messaging=wolverine"])'
record_refused "a combination swapped for one template.json does not produce, in the report and the list" "1 of the 3 combinations template.json produces did not pass" "$work/combination-swapped" default
report "$work/combination-twin" default
matching_everywhere "$work/combination-twin" 'FromThisPack(args: ["--database=postgres", "--messaging=wolverine"])' 'FromThisPack(args: ["--database=none", "--messaging=wolverine"])'
record_refused "a combination swapped for the pruned one that stamps the same project" "1 of the 3 combinations template.json produces did not pass" "$work/combination-twin" default
report "$work/combination-extra" default
printf '  %s\n' "${wolverine_build/postgres/mysql}" >> "$work/combination-extra/cases.txt"
extra_build="${wolverine_build/postgres/mysql}"
sed -i "s|</Results>|<UnitTestResult testName=\"${extra_build//\"/"\&quot;"}\" outcome=\"Passed\" /></Results>|" "$work/combination-extra/template-tests.trx"
record_refused "a combination template.json does not produce, beside every one it does" "passed for combinations template.json does not produce: $extra_build" "$work/combination-extra" default
report "$work/stamped-ci-gone" full
without_case "$work/stamped-ci-gone" "${full_cases[1]}"
record_refused "a full run whose stamped-CI replay misses one combination in the report and the list" "1 of the 3 combinations template.json produces did not pass EveryCombinationPassesItsOwnStampedCi: ${full_cases[1]}" "$work/stamped-ci-gone" full
report "$work/no-symbols" default
mkdir -p "$repo/templates/Plain/.template.config"
echo '{"symbols": {}}' > "$repo/templates/Plain/.template.config/template.json"
record_refused "a template with no symbols whose one combination no test ran" "did not pass EverySupportedCombinationRestoresAndBuildsCleanFromThisPack: BdeDev.Templates.Tests.PlainExecutionTests.EverySupportedCombinationRestoresAndBuildsCleanFromThisPack(args: [])" "$work/no-symbols" default
rm -r "$repo/templates/Plain"
report "$work/two-templates" default
cp -r "$repo/templates/WebApi" "$repo/templates/Worker"
record_refused "a second template whose combinations no test ran" "3 of the 6 combinations template.json produces did not pass" "$work/two-templates" default
rm -r "$repo/templates/Worker"
mv "$repo/templates" "$work/templates-aside"
record_refused "a tree with no template at all" "templates/ holds no template" "$work/default" default
mv "$work/templates-aside" "$repo/templates"

echo "--- template tests shared out between workers"
shard_reports() {
  local dir="$1" layer="$2" workers="$3" worker case_name outcome share
  rm -rf "$dir" "$work/whole"
  report "$work/whole" "$layer"
  for ((worker = 1; worker <= workers; worker++)); do
    mkdir -p "$dir/template-tests-$worker"
    cp "$work/whole/cases.txt" "$work/whole/full-layer-cases.txt" "$dir/template-tests-$worker/"
    share="$(bash "$source_root/scripts/shards.sh" assign "$work/whole/cases.txt" "$worker" "$workers")"
    {
      printf '<TestRun><Results>\n'
      for case_name in "${build_cases[@]}" "${other_cases[@]}" "${full_cases[@]}"; do
        outcome=NotExecuted
        if grep -qxF -- "$case_name" <<<"$share" && { [[ "$layer" == full ]] || ! grep -qxF -- "  $case_name" "$work/whole/full-layer-cases.txt"; }; then
          outcome=Passed
        fi
        printf '<UnitTestResult testName="%s" outcome="%s" duration="00:00:01" startTime="2026-01-01T00:00:00">\n<Output>x</Output></UnitTestResult>\n' "${case_name//\"/"&quot;"}" "$outcome"
      done
      printf '</Results></TestRun>\n'
    } > "$dir/template-tests-$worker/template-tests.trx"
  done
}
merge_shards() { bash "$source_root/scripts/shards.sh" merge "$work/shards" "$1" "$work/merged"; }
merge_refused() {
  rm -rf "$work/merged"
  expect "$1: merge exits 1" 1 "$2" merge_shards "$3"
  text_check "$1: no report is written" test ! -e "$work/merged"
}
shard_reports "$work/shards" full 3
same "three workers' shares are the whole list, each case once" \
  "$(for worker in 1 2 3; do bash "$source_root/scripts/shards.sh" assign "$work/whole/cases.txt" "$worker" 3; done | sort)" \
  "$(printf '%s\n' "${build_cases[@]}" "${other_cases[@]}" "${full_cases[@]}" | sort)"
expect "three full-layer workers' reports are put together" 0 "10 cases from 3 worker(s)" merge_shards 3
expect "and that report earns a full-layer proof" 0 "proof-$tree-full" bash -c "cd '$repo' && scripts/proof.sh record '$work/merged' full '$work/proof-out'"
same "each case of the report keeps its duration" "$(grep -c 'duration="00:00:01"' "$work/merged/template-tests.trx")" 10
shard_reports "$work/shards" default 3
rm -rf "$work/merged"
expect "three default-layer workers' reports are put together" 0 "10 cases from 3 worker(s)" merge_shards 3
expect "and that report earns a default-layer proof" 0 "proof-$tree-default" bash -c "cd '$repo' && scripts/proof.sh record '$work/merged' default '$work/proof-out'"
record_refused "that default report read as full" "skipped 5 of 10" "$work/merged" full
shard_reports "$work/shards" full 3
rm -r "$work/shards/template-tests-2"
merge_refused "a worker that left no report" "3 worker(s) ran and" 3
shard_reports "$work/shards" full 3
merge_refused "a report from a worker beyond the count" "2 worker(s) ran and" 2
shard_reports "$work/shards" full 3
rm "$work/shards/template-tests-3/template-tests.trx"
merge_refused "a worker whose report has no results file" "worker 3 left no template-tests.trx" 3
shard_reports "$work/shards" full 3
cp "$work/shards/template-tests-1/template-tests.trx" "$work/shards/template-tests-2/template-tests.trx"
merge_refused "one worker's results handed in twice" "worker 2 ran cases that are another worker's" 3
shard_reports "$work/shards" full 3
printf '  Acme.OnlyWorkerThreeListsThis\n' >> "$work/shards/template-tests-3/cases.txt"
merge_refused "workers that list different cases" "worker 3 and worker 1 list different cases in cases.txt" 3
shard_reports "$work/shards" full 3
sed -i 's/outcome="Passed"/outcome="NotExecuted"/' "$work/shards/template-tests-2/template-tests.trx"
rm -rf "$work/merged"
expect "a worker that skipped its own share is still put together" 0 "10 cases from 3 worker(s)" merge_shards 3
record_refused "and its skipped cases earn no proof" "a full-layer run skipped" "$work/merged" full
shard_reports "$work/shards" full 3
sed -i '/outcome="Passed"/d' "$work/shards/template-tests-2/template-tests.trx"
rm -rf "$work/merged"
expect "a worker whose results leave its share out is still put together" 0 "cases from 3 worker(s)" merge_shards 3
record_refused "and the cases it left out earn no proof" "cases this tree's test project defines are not in the report" "$work/merged" full
shard_reports "$work/shards" full 3
sed -i 's/outcome="Passed"/outcome="Failed"/' "$work/shards/template-tests-2/template-tests.trx"
rm -rf "$work/merged"
expect "a red worker's report is still put together, so the failures can be read" 0 "10 cases from 3 worker(s)" merge_shards 3
record_refused "and its failures earn no proof" "neither passed nor were skipped" "$work/merged" full
expect "a worker outside the count has no share" 1 "there is no worker 4 of 3" bash "$source_root/scripts/shards.sh" assign "$work/whole/cases.txt" 4 3
printf 'Discovered 0 tests\n' > "$work/no-cases.txt"
expect "an empty list of cases is refused, not shared out as nothing" 1 "lists no test case" bash "$source_root/scripts/shards.sh" assign "$work/no-cases.txt" 1 3

echo "--- the pack each job of a Build takes"
taker="$work/taker"
mkdir -p "$taker/scripts" "$work/downloaded"
cp "$source_root/scripts/take-pack.sh" "$source_root/scripts/packed-digests.sh" "$source_root/scripts/version-props.sh" "$taker/scripts/"
echo templates > "$work/downloaded/BdeDev.Templates.0.1.1.nupkg"
echo opinion > "$work/downloaded/BdeDev.Opinion.0.1.1.nupkg"
build_digests="$(bash "$source_root/scripts/packed-digests.sh" write "$work/downloaded")"
take() { expect "$1" "$2" "$3" bash "$taker/scripts/take-pack.sh" "$work/downloaded" "$build_digests"; }
mkdir -p "$taker/artifacts"
echo stale > "$taker/artifacts/BdeDev.Opinion.0.0.9.nupkg"
mkdir -p "$taker/obj/packages/bdedev.opinion/0.1.1" "$taker/obj/packages/third.party/1.0.0"
take "a job takes the pack its Build made" 0 "holds this Build's pack, 0.1.1"
same "and drops the BdeDev.* packages restored from an earlier pack, and no other" "$(ls "$taker/obj/packages")" "third.party"
same "its artifacts folder then holds that pack and nothing older" "$(cd "$taker/artifacts" && find . -type f | sort | paste -sd' ' -)" \
  "./BdeDev.Opinion.0.1.1.nupkg ./BdeDev.Templates.0.1.1.nupkg ./version.props"
same "and its version is the template pack's" "$(grep -c '<BdeDevVersion>0.1.1</BdeDevVersion>' "$taker/artifacts/version.props")" 1
rm -rf "$taker/artifacts"
echo more >> "$work/downloaded/BdeDev.Opinion.0.1.1.nupkg"
take "a package that changed on the way is refused" 1 "BdeDev.Opinion.0.1.1.nupkg is not the file that was packed"
text_check "and nothing of it is taken" test ! -e "$taker/artifacts"
echo opinion > "$work/downloaded/BdeDev.Opinion.0.1.1.nupkg"
echo '<Project><Import Project="elsewhere.targets" /></Project>' > "$work/downloaded/version.props"
take "a version file handed over beside the packages is refused, never read" 1 "something other than a plain file named for a package: f version.props"
rm "$work/downloaded/version.props"
rm "$work/downloaded/BdeDev.Templates.0.1.1.nupkg"
build_digests="$(bash "$source_root/scripts/packed-digests.sh" write "$work/downloaded")"
take "a pack with no template pack has no version and is refused" 1 "holds no template pack"

echo "--- the conditions a template's files carry"
conditional="$work/conditional"
mkdir -p "$conditional/.template.config"
echo '{}' > "$conditional/.template.config/template.json"
condition_check() {
  printf 'kept\n%s\nkept\n#endif\n' "$4" > "$conditional/$5"
  expect "$1" "$2" "$3" bash "$source_root/scripts/check-template-conditions.sh" "$conditional"
  rm "$conditional/$5"
}
condition_check "a bare negation is refused, by file and line, with the form to write" 1 "Api.csproj:2: the template engine can misread '#if !postgres'; write '#if (!postgres)'" '  <!--#if !postgres -->' Api.csproj
condition_check "so is a negation joined to a symbol" 1 "write '#if (valkey && !postgres)'" '<!--#if valkey && !postgres -->' Api.csproj
condition_check "so is a bare join" 1 "write '#elseif (jwt || valkey)'" '<!--#elseif jwt || valkey -->' Api.csproj
condition_check "so are two parenthesised halves joined with nothing around them" 1 "write '#if ((jwt) && (!postgres))'" '<!--#if (jwt) && (!postgres) -->' Api.csproj
for condition in '!postgres' '(!postgres)' 'valkey && jwt' '(valkey || jwt)' 'cache == valkey'; do
  condition_check "a C# file may not say '$condition', bare or in parentheses" 1 "Api.cs:2: '#if $condition' is more than one symbol" "#if $condition" Api.cs
done
condition_check "nor may its #elif, and it is told what to use" 1 "use #if … #else, or a computed symbol in template.json" '#elif !jwt' Api.cs
condition_check "a bare negation in a JSON file is refused too" 1 "write '#if (!jwt)'" '  //#if !jwt' appsettings.json
condition_check "a symbol alone needs no parentheses" 0 "OK, 1 condition(s)" '#if postgres' Api.cs
condition_check "a negation in parentheses is read as written outside C#" 0 "OK, 1 condition(s)" '<!--#if (caching && !valkey) -->' Api.props
expect "a folder that is no template is refused, not passed for having no condition" 1 "holds no .template.config/template.json" \
  bash "$source_root/scripts/check-template-conditions.sh" "$work/bin"
expect "every template of this repository passes" 0 "in $(find "$source_root/templates" -mindepth 1 -maxdepth 1 -type d | wc -l) template(s)" \
  bash "$source_root/scripts/check-template-conditions.sh"

echo "--- the combinations a template.json produces"
combinations_of() {
  bash "$source_root/scripts/template-combinations.sh" "$1"
}
same "the Web API template produces 18 combinations: 3 of database and messaging, 2 of auth, 3 of cache" \
  "$(combinations_of "$source_root/templates/WebApi" | sort -u | wc -l)" 18
same "none of them asks for wolverine without naming the Postgres it implies" \
  "$(combinations_of "$source_root/templates/WebApi" | grep 'messaging=wolverine' | grep -vc 'database=postgres')" 0
same "the bot template has no choice symbol, so its one combination is the stamp with no arguments" \
  "$(combinations_of "$source_root/templates/DiscordBot")" "[]"
scratch_template() {
  local dir="$work/scratch-template"
  rm -rf "$dir"
  mkdir -p "$dir/.template.config"
  jq -n --argjson symbols "$1" '{symbols: $symbols}' > "$dir/.template.config/template.json"
  echo "$dir"
}
choice() {
  jq -cn --arg default "$1" '{type: "parameter", datatype: "choice", defaultValue: $default, choices: [$ARGS.positional[] | {choice: .}]}' --args "${@:2}"
}
colour="$(choice red red blue)"
same "a choice no computed symbol reads is never pruned" \
  "$(combinations_of "$(scratch_template "{\"colour\": $colour}")" | paste -sd' ' -)" '["--colour=blue"] ["--colour=red"]'
expect "two combinations that stamp the same project, neither naming more than the other, are an error" 1 "cannot be worked out" combinations_of "$(scratch_template "{\"size\": $(choice small small big huge), \"grown\": {\"type\": \"computed\", \"value\": \"(size != \\\"small\\\")\"}}")"
dir="$(scratch_template "{\"colour\": $colour, \"any\": {\"type\": \"computed\", \"value\": \"(colour == \\\"red\\\" || colour == \\\"blue\\\")\"}}")"
echo '#if (colour == "blue")' > "$dir/Program.cs"
same "a choice the template's own files read directly is not pruned by the computed symbols that also read it" "$(combinations_of "$dir" | wc -l)" 2
dir="$(scratch_template '{}')"
echo '{"symbols":' > "$dir/.template.config/template.json"
expect "a template.json that cannot be read is an error, not a template with no symbols" 1 "cannot be read" combinations_of "$dir"
expect "an operator the script cannot read is an error, never a guess" 1 "cannot be read" combinations_of "$(scratch_template "{\"colour\": $colour, \"any\": {\"type\": \"computed\", \"value\": \"(colour > 1)\"}}")"
expect "a computed symbol that reads an unknown name is an error" 1 "which no symbol before it defines" combinations_of "$(scratch_template "{\"colour\": $colour, \"any\": {\"type\": \"computed\", \"value\": \"(shade == \\\"red\\\")\"}}")"

echo "--- release gate"
clear_fixtures
feed 0.1.0
announced v0.1.0
repo="$(new_repo gate)"
tag_in "$repo" v0.1.0
commit_in "$repo" packages/BdeDev.Opinion/opinion.txt >/dev/null
head="$(git -C "$repo" rev-parse HEAD)"
tree="$(git -C "$repo" rev-parse 'HEAD^{tree}')"
tag_in "$repo" v0.1.1-rc.1
git -C "$repo" fetch --quiet origin
git -C "$repo" checkout --quiet v0.1.1-rc.1
artifact_fixture "proof-$tree-full"
expect_line "the gate writes exactly proven=false for a candidate whose tree has no full proof" 0 "proven=false" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1-rc.1"
expect_line "the gate writes exactly sha= with the commit it checked" 0 "sha=$head" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1-rc.1"
artifact_fixture "proof-$tree-full" 700:7001
artifact_zip 7001 proof.json "$(proof_record "$tree" full)"
run_fixture 700 .github/workflows/build.yml success
expect_line "the gate writes exactly proven=true for a tree with a full proof" 0 "proven=true" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1-rc.1"
tag_in "$repo" v0.1.1
artifact_fixture canary-0.1.1-rc.1
expect "a stable tag with no green canary on its candidate is refused" 1 "found 1 candidate(s) and none with a green canary" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1"
artifact_fixture canary-0.1.1-rc.1 701:7011
artifact_zip 7011 canary.json "$(canary_record 0.1.1-rc.1 "$head" 701)"
run_fixture 701 .github/workflows/release.yml failure "$head" 1 .github/workflows/consumer.yml
expect "a canary from a run that failed does not count" 1 "none with a green canary" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1"
run_fixture 701 .github/workflows/release.yml success "$head" 1 .github/workflows/consumer.yml
artifact_zip 7011 canary.json "$(canary_record 0.1.1-rc.1 0000000000000000000000000000000000000000 701)"
expect "a green canary recorded for another commit does not let the release through" 1 "none with a green canary" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1"
artifact_zip 7011 canary.json "$(canary_record 0.1.1-rc.1 "$head" 701)"
expect_line "the gate writes exactly candidate=v0.1.1-rc.1 for a stable tag whose candidate's own Release run's canary record matches" 0 "candidate=v0.1.1-rc.1" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1"
expect_line "with both tags on one commit the gate writes exactly version=0.1.1 for the stable tag" 0 "version=0.1.1" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1"
expect_line "with both tags on one commit the gate writes exactly version=0.1.1-rc.1 for the candidate tag" 0 "version=0.1.1-rc.1" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1-rc.1"
artifact_zip 7011 canary.json "$(canary_record 0.1.1-rc.1 "$head" 701)"
echo "gh: HTTP 502 Bad Gateway" > "$(fixture_path "repos/$repo_slug/actions/artifacts/7011/zip").fail-once"
: > "$GH_LOG"
expect_line "the gate writes exactly candidate=v0.1.1-rc.1 after a canary download that failed once, within EVIDENCE_ATTEMPTS=2" 0 "candidate=v0.1.1-rc.1" \
  env EVIDENCE_ATTEMPTS=2 bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1"
same "the canary artifact list was read twice and its download tried twice" \
  "$(calls_to 'actions/artifacts?name=canary-0.1.1-rc.1') $(calls_to 'actions/artifacts/7011/zip')" "2 2"
echo "gh: HTTP 403 Resource not accessible by integration" > "$(fixture_path "repos/$repo_slug/actions/artifacts/7011/zip").fail"
: > "$GH_LOG"
expect "the gate stops at once when a canary download is refused with 403, with attempts to spare" 2 "the token may not download artifact 7011" \
  env EVIDENCE_ATTEMPTS=3 bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1"
same "the refused canary download was tried exactly once" "$(calls_to 'actions/artifacts/7011/zip')" 1
rm -f "$(fixture_path "repos/$repo_slug/actions/artifacts/7011/zip").fail"
git -C "$repo" tag v01.1.1
expect "a version that is not in normalised form is refused" 1 "is not a release tag" bash -c "cd '$repo' && scripts/release-gate.sh v01.1.1"
git -C "$repo" tag v0.1.1-beta.1
expect "a prerelease that is not a release candidate is refused" 1 "is not a release tag" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.1-beta.1"
expect "a tag that is not on the commit checked out is refused" 1 "is not on the commit checked out" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.0"
git -C "$repo" switch --quiet -c side "$head"
echo side >> "$repo/side.txt"
git -C "$repo" add -A
git -C "$repo" commit --quiet -m side
git -C "$repo" tag v0.1.2-rc.1
expect "a tag on a commit that is not on main is refused" 1 "which is not a commit of main" bash -c "cd '$repo' && scripts/release-gate.sh v0.1.2-rc.1"
expect "tag-still.sh passes while the tag on origin points at the checked commit" 0 "still points at $head" bash -c "cd '$repo' && scripts/tag-still.sh v0.1.1 '$head'"
git -C "$repo" push --quiet origin side
git -C "$repo.origin" tag -f v0.1.1 "$(git -C "$repo" rev-parse side)" >/dev/null
expect "tag-still.sh fails when the tag on origin points elsewhere" 1 "now points at" bash -c "cd '$repo' && scripts/tag-still.sh v0.1.1 '$head'"

echo "--- packages, the feed and the candidate"
clear_fixtures
repo="$(new_repo feed)"
commit="$(git -C "$repo" rev-parse HEAD)"
make_package() {
  local dir="$1" id="$2" version="$3" variant="${4:-}" pkg_commit="${5:-$commit}"
  local build="$work/nupkg-build/$id-$version-$RANDOM" namespace=http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd description="An opinion." third=1.0.0 dll="binary of $id" attributes=""
  [[ "$version" == *-* ]] || namespace=http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd
  case "$variant" in
    description) description="Another opinion." ;;
    spaces) description="An  opinion." ;;
    minclient) attributes=' minClientVersion="5.0"' ;;
    third) third=2.0.0 ;;
    dll) dll="other binary of $id" ;;
  esac
  local pin_gap=" " pin_eq="="
  [[ "$variant" != twospace ]] || pin_gap="  "
  [[ "$variant" != spacedeq ]] || pin_eq=" = "
  mkdir -p "$build/lib/net11.0" "$build/_rels" "$build/content/templates/WebApi" "$build/package/services/metadata/core-properties" "$dir"
  printf '\xEF\xBB\xBF<?xml version="1.0" encoding="utf-8"?>\n<package xmlns="%s">\n  <metadata%s>\n    <id>%s</id>\n    <version>%s</version>\n    <description>%s</description>\n    <repository type="git" url="https://example.com/x" commit="%s" />\n    <dependencies>\n      <group targetFramework="net11.0">\n        <dependency id="BdeDev.Build" version="%s" exclude="Build,Analyzers" />\n        <dependency id="Third.Party" version="%s" include="All" />\n      </group>\n    </dependencies>\n  </metadata>\n</package>\n' \
    "$namespace" "$attributes" "$id" "$version" "$description" "$pkg_commit" "$version" "$third" > "$build/$id.nuspec"
  printf '%s' "$dll" > "$build/lib/net11.0/$id.dll"
  printf '<Project>\n  <ItemGroup>\n    <PackageVersion%sInclude%s"BdeDev.Build"%sVersion%s"%s" />\n    <Note>shipped with %s</Note>\n  </ItemGroup>\n</Project>\n' "$pin_gap" "$pin_eq" "$pin_gap" "$pin_eq" "$version" "${note:-the template}" > "$build/content/templates/WebApi/Directory.Packages.props"
  printf '<coreProperties>\n  <identifier>%s</identifier>\n  <version>%s</version>\n</coreProperties>\n' "$id" "$version" > "$build/package/services/metadata/core-properties/0123abcd.psmdcp"
  echo rels > "$build/_rels/.rels"
  [[ "$variant" != extra ]] || echo extra > "$build/lib/net11.0/Extra.dll"
  [[ "$variant" != payload ]] || printf 'built as %s\n' "$version" > "$build/lib/net11.0/notes.txt"
  (cd "$build" && zip -qrD "$dir/$id.$version.nupkg" .)
}
to_feed() {
  local package="$1" id="$2" version="$3"
  mkdir -p "$FAKE_FEED/${id,,}/${version,,}"
  cp "$package" "$FAKE_FEED/${id,,}/${version,,}/${id,,}.${version,,}.nupkg"
}
fresh() {
  rm -rf "$work/candidate" "$work/release" "$FAKE_FEED"
  mkdir -p "$FAKE_FEED"
  for id in BdeDev.Opinion BdeDev.Templates; do
    make_package "$work/candidate" "$id" 0.1.1-rc.1
    to_feed "$work/candidate/$id.0.1.1-rc.1.nupkg" "$id" 0.1.1-rc.1
  done
}
candidate_check() {
  expect "$1" "$2" "$3" bash -c "cd '$repo' && scripts/check-candidate.sh 0.1.1-rc.1 '$work/release'"
}
fresh
for id in BdeDev.Opinion BdeDev.Templates; do make_package "$work/release" "$id" 0.1.1; done
candidate_check "check-candidate passes a release that differs from its candidate only in its own version fields" 0 "2 package(s) hold the same files and metadata as 0.1.1-rc.1"
fresh
make_package "$work/release" BdeDev.Opinion 0.1.1 dll
make_package "$work/release" BdeDev.Templates 0.1.1
candidate_check "check-candidate refuses a release whose BdeDev.Opinion.dll bytes differ from the candidate's" 1 "lib/net11.0/BdeDev.Opinion.dll differs"
rm -rf "$work/candidate" "$work/release" "$FAKE_FEED"
mkdir -p "$FAKE_FEED"
for id in BdeDev.Opinion BdeDev.Templates; do
  make_package "$work/candidate" "$id" 0.1.1-rc.1 twospace
  to_feed "$work/candidate/$id.0.1.1-rc.1.nupkg" "$id" 0.1.1-rc.1
  make_package "$work/release" "$id" 0.1.1 twospace
done
candidate_check "check-candidate passes template pins written <PackageVersion  Include=…  Version=…> that differ only in the version" 0 "2 package(s) hold the same files and metadata as 0.1.1-rc.1"
rm -rf "$work/candidate" "$work/release" "$FAKE_FEED"
mkdir -p "$FAKE_FEED"
for id in BdeDev.Opinion BdeDev.Templates; do
  make_package "$work/candidate" "$id" 0.1.1-rc.1 spacedeq
  to_feed "$work/candidate/$id.0.1.1-rc.1.nupkg" "$id" 0.1.1-rc.1
  make_package "$work/release" "$id" 0.1.1 spacedeq
done
candidate_check "check-candidate passes template pins written Include = \"…\" Version = \"…\" that differ only in the version" 0 "2 package(s) hold the same files and metadata as 0.1.1-rc.1"
rm -rf "$work/candidate" "$work/release" "$FAKE_FEED"
mkdir -p "$FAKE_FEED"
for id in BdeDev.Opinion BdeDev.Templates; do
  make_package "$work/candidate" "$id" 0.1.1-rc.1 twospace
  to_feed "$work/candidate/$id.0.1.1-rc.1.nupkg" "$id" 0.1.1-rc.1
done
for id in BdeDev.Opinion BdeDev.Templates; do note=0.1.1-rc.1 make_package "$work/release" "$id" 0.1.1 twospace; done
candidate_check "the same pins file still differs when other content in it changes" 1 "content/templates/WebApi/Directory.Packages.props differs"
fresh
make_package "$work/release" BdeDev.Opinion 0.1.1 description
make_package "$work/release" BdeDev.Templates 0.1.1
candidate_check "a release whose nuspec metadata differs from its candidate's is refused" 1 "differs from"
rm -rf "$work/candidate" "$work/release" "$FAKE_FEED"
mkdir -p "$FAKE_FEED"
make_package "$work/candidate" BdeDev.Opinion 0.1.1-rc.1 payload
to_feed "$work/candidate/BdeDev.Opinion.0.1.1-rc.1.nupkg" BdeDev.Opinion 0.1.1-rc.1
make_package "$work/candidate" BdeDev.Templates 0.1.1-rc.1
to_feed "$work/candidate/BdeDev.Templates.0.1.1-rc.1.nupkg" BdeDev.Templates 0.1.1-rc.1
make_package "$work/release" BdeDev.Opinion 0.1.1 payload
make_package "$work/release" BdeDev.Templates 0.1.1
candidate_check "an ordinary payload that differs only by the version string is still refused" 1 "lib/net11.0/notes.txt differs"
fresh
make_package "$work/release" BdeDev.Opinion 0.1.1 minclient
make_package "$work/release" BdeDev.Templates 0.1.1
candidate_check "an attribute of <metadata> that differs is refused" 1 "minClientVersion"
fresh
make_package "$work/release" BdeDev.Opinion 0.1.1 spaces
make_package "$work/release" BdeDev.Templates 0.1.1
candidate_check "whitespace inside a value is compared, not collapsed" 1 "An  opinion."
fresh
make_package "$work/release" BdeDev.Opinion 0.1.1 third
make_package "$work/release" BdeDev.Templates 0.1.1
candidate_check "a release with another third-party version is refused" 1 "Third.Party"
fresh
make_package "$work/release" BdeDev.Opinion 0.1.1 extra
make_package "$work/release" BdeDev.Templates 0.1.1
candidate_check "a release holding a file its candidate does not is refused" 1 "hold different files"
rm -rf "$work/candidate" "$work/release" "$FAKE_FEED"
mkdir -p "$FAKE_FEED"
for id in BdeDev.Opinion BdeDev.Templates; do
  make_package "$work/candidate" "$id" 0.1.1-rc.1 "" 1111111111111111111111111111111111111111
  to_feed "$work/candidate/$id.0.1.1-rc.1.nupkg" "$id" 0.1.1-rc.1
  make_package "$work/release" "$id" 0.1.1 "" 1111111111111111111111111111111111111111
done
candidate_check "a release and candidate that both name a commit other than the one checked out are refused" 1 "not $commit, the commit checked out"

set_check() {
  expect "$1" "$2" "$3" bash -c "cd '$repo' && scripts/feed.sh check-set '$work/release' 0.1.1"
}
rm -rf "$work/release"
for id in BdeDev.Opinion BdeDev.Templates; do make_package "$work/release" "$id" 0.1.1; done
set_check "a release holding exactly the packages the tree packs, each at the version, passes" 0 "holds exactly the 2 packages this tree packs, each at 0.1.1"
make_package "$work/release" BdeDev.Stray 0.1.1
set_check "check-set fails on a package the tree does not pack" 1 "holds BdeDev.Stray, which this tree does not pack"
rm -rf "$work/release"
make_package "$work/release" BdeDev.Opinion 0.1.1
set_check "check-set fails on a missing package the tree packs" 1 "is missing BdeDev.Templates"
make_package "$work/release" BdeDev.Templates 0.1.2
set_check "check-set fails on a package at another version" 1 "BdeDev.Templates at '0.1.2', not 0.1.1"
expect "check-set refuses a version that is not in normalised form" 1 "normalised form" bash -c "cd '$repo' && scripts/feed.sh check-set '$work/release' 0.01.1"

rm -rf "$work/release" "$FAKE_FEED"
mkdir -p "$FAKE_FEED"
for id in BdeDev.Opinion BdeDev.Templates; do make_package "$work/release" "$id" 0.1.1; done
expect "the stubbed push copies every package into the fake feed" 0 "pushed BdeDev.Templates 0.1.1" bash -c "cd '$repo' && scripts/feed.sh push '$work/release'"
expect "verify finds every package in the fake feed identical to the one pushed" 0 "all 2 packages" bash -c "cd '$repo' && scripts/feed.sh verify '$work/release'"
expect "push accepts a 409 duplicate identical to the fake feed copy" 0 "was already on the feed, the same as this one" bash -c "cd '$repo' && scripts/feed.sh push '$work/release'"
rm -rf "$work/release"
make_package "$work/release" BdeDev.Opinion 0.1.1 dll
make_package "$work/release" BdeDev.Templates 0.1.1
expect "push refuses a 409 duplicate that differs from the fake feed copy" 1 "already on the feed with other contents" bash -c "cd '$repo' && scripts/feed.sh push '$work/release'"
rm -rf "$work/release" "$FAKE_FEED/bdedev.templates"
for id in BdeDev.Opinion BdeDev.Templates; do make_package "$work/release" "$id" 0.1.1; done
rm -rf "$FAKE_FEED/bdedev.opinion"
cp "$work/release/BdeDev.Opinion.0.1.1.nupkg" "$work/opinion.nupkg"
mkdir -p "$FAKE_FEED/bdedev.opinion/0.1.1"
cp "$work/opinion.nupkg" "$FAKE_FEED/bdedev.opinion/0.1.1/bdedev.opinion.0.1.1.nupkg"
expect "verify fails when a package is missing from the fake feed" 1 "BdeDev.Templates 0.1.1 is not on the feed after publish" bash -c "cd '$repo' && scripts/feed.sh verify '$work/release'"

echo "--- archives that say one thing and unpack as another"
odd_entry() {
  local package="$1" kind="$2" dir
  dir="$(mktemp -d -p "$work")"
  mkdir -p "$dir/lib/net11.0" "$dir/Lib/net11.0"
  case "$kind" in
    twice)
      echo other > "$dir/lib/net11.0/BdeDev.Opinion.dlL"
      (cd "$dir" && zip -qD "$package" lib/net11.0/BdeDev.Opinion.dlL)
      perl -0777 -i -pe 's/BdeDev\.Opinion\.dlL/BdeDev.Opinion.dll/g' "$package"
      ;;
    case) echo other > "$dir/Lib/net11.0/BdeDev.Opinion.dll" && (cd "$dir" && zip -qD "$package" Lib/net11.0/BdeDev.Opinion.dll) ;;
    encoded) echo other > "$dir/lib/net11.0/BdeDev%2EOpinion.dll" && (cd "$dir" && zip -qD "$package" lib/net11.0/BdeDev%2EOpinion.dll) ;;
    link) ln -s BdeDev.Opinion.dll "$dir/lib/net11.0/Linked.dll" && (cd "$dir" && zip -qyD "$package" lib/net11.0/Linked.dll) ;;
    folder) (cd "$dir" && zip -q "$package" lib/) ;;
    control) echo other > "$dir/lib/net11.0/BdeDev.Opinion"$'\x01'".dll" && (cd "$dir" && zip -qD "$package" "lib/net11.0/BdeDev.Opinion"$'\x01'".dll") ;;
    climbing) echo other > "$dir/lib/outside" && (cd "$dir/lib/net11.0" && zip -qD "$package" ../outside) ;;
  esac
}
for kind in twice case encoded link folder control climbing; do
  case "$kind" in
    twice) what="a path held twice" says="holds the same path more than once: lib/net11.0/bdedev.opinion.dll" ;;
    case) what="two paths that differ only in case" says="holds the same path more than once" ;;
    encoded) what="two paths that differ only in percent encoding" says="holds the same path more than once" ;;
    link) what="a link" says="holds an entry that is not a plain file" ;;
    folder) what="a folder entry" says="holds an entry that is not a plain file" ;;
    control) what="two paths that unpack to one file" says="entries and unpacks to" ;;
    climbing) what="a path that climbs out of the package" says="holds a path that is not in its plain form" ;;
  esac
  fresh
  for id in BdeDev.Opinion BdeDev.Templates; do make_package "$work/release" "$id" 0.1.1; done
  odd_entry "$work/release/BdeDev.Opinion.0.1.1.nupkg" "$kind"
  candidate_check "check-candidate refuses a release package with $what" 1 "$says"
  set_check "check-set refuses a package with $what" 1 "$says"
  to_feed "$work/release/BdeDev.Opinion.0.1.1.nupkg" BdeDev.Opinion 0.1.1
  to_feed "$work/release/BdeDev.Templates.0.1.1.nupkg" BdeDev.Templates 0.1.1
  rm "$work/release/BdeDev.Opinion.0.1.1.nupkg"
  make_package "$work/release" BdeDev.Opinion 0.1.1
  expect "verify refuses a feed copy with $what" 1 "$says" bash -c "cd '$repo' && scripts/feed.sh verify '$work/release'"
done

echo "--- what pack hands to publish"
digest_check() {
  expect "$1" "$2" "$3" bash "$source_root/scripts/packed-digests.sh" check "$work/handed" "$handed"
}
rm -rf "$work/handed"
make_package "$work/handed" BdeDev.Opinion 0.1.1
make_package "$work/handed" BdeDev.Templates 0.1.1
handed="$(bash "$source_root/scripts/packed-digests.sh" write "$work/handed")"
same "the digests are one line, so they fit a job output" "$(wc -l <<<"$handed")" 1
digest_check "a download identical to what was packed passes" 0 "holds exactly the 2 files that were packed, byte for byte"
cp -r "$work/handed" "$work/handed-as-packed"
printf 'x' >> "$work/handed/BdeDev.Opinion.0.1.1.nupkg"
digest_check "a package one byte longer than the one packed is refused" 1 "BdeDev.Opinion.0.1.1.nupkg is not the file that was packed"
rm "$work/handed/BdeDev.Opinion.0.1.1.nupkg"
digest_check "a package that was packed and is missing is refused" 1 "BdeDev.Opinion.0.1.1.nupkg was packed and is missing"
cp "$work/handed-as-packed"/*.nupkg "$work/handed/"
echo stray > "$work/handed/BdeDev.Stray.0.1.1.nupkg"
digest_check "a file that was never packed is refused" 1 "BdeDev.Stray.0.1.1.nupkg was never packed"
rm "$work/handed/BdeDev.Stray.0.1.1.nupkg"
echo "BdeDev.Opinion.0.1.1.nupkg" > "$work/handed/-"
expect "digests are not written for a folder that holds a file named -, which sha256sum reads as its own input" 1 "something other than a plain file named for a package: f -" \
  bash "$source_root/scripts/packed-digests.sh" write "$work/handed"
clean="$handed"
handed='{"-":"0000000000000000000000000000000000000000000000000000000000000000"}'
digest_check "nor is a download that holds one, whatever the digests handed over say" 1 "something other than a plain file named for a package: f -"
rm -- "$work/handed/-"
ln -s BdeDev.Opinion.0.1.1.nupkg "$work/handed/BdeDev.Linked.0.1.1.nupkg"
handed="$clean"
digest_check "a link named like a package is refused" 1 "something other than a plain file named for a package: l BdeDev.Linked.0.1.1.nupkg"
rm "$work/handed/BdeDev.Linked.0.1.1.nupkg"
mkdir "$work/handed/BdeDev.Folder.0.1.1.nupkg"
digest_check "a folder named like a package is refused" 1 "something other than a plain file named for a package: d BdeDev.Folder.0.1.1.nupkg"
rmdir "$work/handed/BdeDev.Folder.0.1.1.nupkg"
echo stray > "$work/handed/notes.txt"
digest_check "a file that is not named for a package is refused" 1 "something other than a plain file named for a package: f notes.txt"
rm "$work/handed/notes.txt"
printf stray > "$work/handed/two"$'\n'"lines.nupkg"
digest_check "a name that spans two lines is refused" 1 "something other than a plain file named for a package"
rm "$work/handed/two"$'\n'"lines.nupkg"
digest_check "with those gone the same folder passes again" 0 "holds exactly the 2 files that were packed, byte for byte"
handed=""
digest_check "an empty job output is refused, so a missing digest never reads as a match" 1 "no digests were handed over"
handed="{}"
digest_check "a job output that names no file is refused" 1 "no digests were handed over"
mkdir -p "$work/handed-nothing"
expect "an empty folder has no digests to hand over" 1 "is empty" bash "$source_root/scripts/packed-digests.sh" write "$work/handed-nothing"

echo "--- the workflows, read as text"
workflow="$source_root/.github/workflows"
text_check "release.yml's canary job's if: names !cancelled() and a successful publish" \
  has_all "$(job_block release.yml canary)" '!cancelled()' "needs.publish.result == 'success'"
text_check "release.yml's github-release job's if: names !cancelled(), a successful publish and a successful canary" \
  has_all "$(job_block release.yml github-release)" '!cancelled()' "needs.publish.result == 'success'" "needs.canary.result == 'success'"
refs="$(grep -E '^\s+ref:' "$workflow/release.yml" | sed 's/^ *//' | sort | uniq -c | sed 's/^ *//')"
same "text check: release.yml's ref: lines are the qualified tag once and the gate's sha four times" "$refs" \
  "1 ref: \${{ inputs.tag && format('refs/tags/{0}', inputs.tag) || github.ref }}
4 ref: \${{ needs.gate.outputs.sha }}"
text_check "release.yml's publish job names scripts/tag-still.sh" has_all "$(job_block release.yml publish)" "scripts/tag-still.sh"
text_check "promote.yml is absent" test ! -e "$workflow/promote.yml"
text_check "auto-release.yml's promote job runs auto-release.sh promote" has_all "$(job_block auto-release.yml promote)" "auto-release.sh promote"
text_check "auto-release.yml has a group: auto-release line" grep -qx "  group: auto-release" "$workflow/auto-release.yml"
for job in candidate release; do
  text_check "auto-release.yml's $job job has the line uses: ./.github/workflows/release.yml" \
    grep -qx "    uses: ./.github/workflows/release.yml" <<<"$(job_block auto-release.yml "$job")"
done
same "text check: auto-release.yml names release.yml in exactly two uses: lines" "$(grep -c 'uses: ./.github/workflows/release.yml' "$workflow/auto-release.yml")" 2
same "text check: neither the README nor auto-release.sh contains --delete, remove the tag or delete the tag" \
  "$(cat "$source_root/README.md" "$source_root/scripts/auto-release.sh" | grep -cE -- '--delete|remove the tag|delete the tag')" 0
text_check "auto-release.yml's summary job has if: failure(), needs all four jobs and runs auto-release.sh summary" \
  has_all "$(job_block auto-release.yml summary)" "if: \${{ failure() }}" "needs: [tag, candidate, promote, release]" "scripts/auto-release.sh summary \"\$CANDIDATE\" \"\$STABLE\""
same "text check: consumer.yml has no line naming PackageVersion Include" "$(grep -c 'PackageVersion Include' "$workflow/consumer.yml")" 0
text_check "release.yml's gate job lists packages: read" grep -qx "      packages: read" <<<"$(job_block release.yml gate)"
text_check "auto-release.yml's promote job lists packages: read" grep -qx "      packages: read" <<<"$(job_block auto-release.yml promote)"

pack_job="$(job_block release.yml pack)"
publish_job="$(job_block release.yml publish)"
builds='toolchain|mise|pack\.sh|setup-dotnet|dotnet +(restore|build|pack|publish|test|run|tool)'
same "text check: publish is release.yml's only job with a packages: write permission" \
  "$(awk '/^  [A-Za-z0-9_-]+:$/ { job = $1 } /^ +packages: write$/ { print job }' "$workflow/release.yml" | paste -sd' ' -)" "publish:"
same "text check: publish names no step that restores, builds or packs, nor the toolchain" "$(grep -nE "$builds" <<<"$publish_job" || true)" ""
text_check "pack packs from the checkout" has_all "$pack_job" "scripts/pack.sh out/release" "./.github/actions/toolchain"
same "text check: pack may read the repository and nothing else" \
  "$(awk '/^    permissions:$/ { inside = 1; next } inside && !/^      / { exit } inside { sub(/^ +/, ""); print }' <<<"$pack_job" | paste -sd' ' -)" "contents: read"
same "text check: pack names no token and no secret" "$(grep -niE 'token|secrets\.' <<<"$(grep -v ' name: ' <<<"$pack_job")" || true)" ""
checkouts_that_keep_credentials() {
  awk '
    function close_step() { if (step ~ /actions\/checkout@/ && step !~ /persist-credentials: false/) print file ": " job; step = "" }
    FNR == 1 { close_step(); job = ""; file = FILENAME }
    /^  [A-Za-z0-9_-]+:$/ { close_step(); job = $1 }
    /^      - / { close_step() }
    { step = step "\n" $0 }
    END { close_step() }
  ' "$@"
}
kept="$(cd "$workflow" && checkouts_that_keep_credentials release.yml build.yml consumer.yml benchmarks.yml | paste -sd' ' -)"
same "text check: only gate and publish, which build nothing, leave git credentials on disk" "$kept" "release.yml: gate: release.yml: publish:"
order="$(grep -oE 'actions/download-artifact|scripts/[a-z-]+\.sh( (check-set|check|verify|push))?' <<<"$publish_job" | paste -sd' ' -)"
same "text check: publish downloads, checks the bytes, the set, the candidate and the tag, then pushes and reads back, in that order" "$order" \
  "actions/download-artifact scripts/packed-digests.sh check scripts/feed.sh check-set scripts/check-candidate.sh scripts/tag-still.sh scripts/publish.sh scripts/feed.sh verify"
text_check "publish holds the download to the digests pack put in its job output" \
  has_all "$publish_job" "PACKED_DIGESTS: \${{ needs.pack.outputs.digests }}" "check out/release \"\$PACKED_DIGESTS\"" "needs.pack.result == 'success'"
artifact_name="name: release-packages-\${{ needs.gate.outputs.version }}"
text_check "the packages' artifact is named for its version on both sides, since one Auto release run releases two" \
  test "$(grep -cF "$artifact_name" "$workflow/release.yml")" = 2
same "text check: scripts/NuspecRead.proj, which publish runs, names no SDK, import, target file or package" \
  "$(grep -niE 'Sdk=|<Sdk|<Import|PackageReference|UsingTask|<Exec' "$source_root/scripts/NuspecRead.proj" || true)" ""
for script in packed-digests template-combinations shards take-pack urgent-renovate; do
  text_check "a change to scripts/$script.sh alone starts no automatic release, in the script and in the workflow" \
    test "$(cat "$source_root/scripts/auto-release.sh" "$workflow/auto-release.yml" | grep -cE "^ +(- \")?scripts/$script\.sh\"?$")" = 2
done

echo "--- the checks of a stamp's image, its pins and the .NET major"
image_stamp="$work/image-stamp"
mkdir -p "$image_stamp/src/Probe.Api"
echo '<Solution />' > "$image_stamp/Probe.slnx"
probe_dockerfile="$image_stamp/src/Probe.Api/Dockerfile"
sed 's/WebApiTemplate/Probe/g' "$source_root/templates/WebApi/src/WebApiTemplate.Api/Dockerfile" > "$work/Dockerfile.good"
image_check() { expect "$1" "$2" "$3" bash "$source_root/scripts/check-stamped-image.sh" "$image_stamp"; }
cp "$work/Dockerfile.good" "$probe_dockerfile"
image_check "the template's own Dockerfile passes the image check" 0 "check-stamped-image: OK"
{ cat "$work/Dockerfile.good"; echo 'from docker.io/library/alpine:3 as extra'; } > "$probe_dockerfile"
image_check "a foreign base image named by a lower-case from is refused" 1 "FROM docker.io/library/alpine:3 is neither a stock Microsoft .NET image nor an earlier stage"
{ cat "$work/Dockerfile.good"; echo 'copy src/Probe.Api/Probe.Api.csproj .'; } > "$probe_dockerfile"
image_check "a project file copied by a lower-case copy is refused" 1 "names a project file by hand"

cp "$work/Dockerfile.good" "$probe_dockerfile"
mkdir -p "$image_stamp/src/Probe.Worker"
cp "$work/Dockerfile.good" "$image_stamp/src/Probe.Worker/Dockerfile"
image_check "a stamp with two Dockerfiles is refused, since nothing says which one is the app's" 1 "exactly one project under src/ with a Dockerfile"
rm -r "$image_stamp/src/Probe.Worker"
rm "$probe_dockerfile"
image_check "and so is a stamp with none" 1 "exactly one project under src/ with a Dockerfile"
expect "the agent check refuses a stamp given only some of its symbols" 2 "give every symbol of the stamp" bash "$source_root/scripts/check-agent-files.sh" "$image_stamp" --auth=jwt

major_repo="$work/major"
mkdir -p "$major_repo/scripts"
cp "$source_root/scripts/check-dotnet-major.sh" "$major_repo/scripts/"
printf '[tools]\ndotnet = "11"\n' > "$major_repo/mise.toml"
echo '{"packageRules": [{"matchCurrentVersion": "/^11\\./", "matchUpdateTypes": ["major"], "enabled": false}]}' > "$major_repo/renovate.json"
git init --quiet --initial-branch=main "$major_repo"
image_digest="sha256:$(printf 'a%.0s' {1..64})"
major_check() {
  echo "FROM mcr.microsoft.com/dotnet/$4" > "$major_repo/Dockerfile"
  git -C "$major_repo" add -A
  expect "$1" "$2" "$3" bash "$major_repo/scripts/check-dotnet-major.sh"
}
major_check "an image tag on the .NET major passes" 0 "check-dotnet-major: OK 11" "sdk:11.0"
major_check "and so does that tag pinned to a digest" 0 "check-dotnet-major: OK 11" "sdk:11.0@$image_digest"
major_check "a tag of another major pinned to a digest is refused" 1 "expected a 11.x tag" "sdk:10.0@$image_digest"
major_check "an image named by its digest alone is refused, since nothing says which major it is" 1 "names no tag" "sdk@$image_digest"

pin_stamp="$work/pin-stamp"
mkdir -p "$pin_stamp/scripts" "$pin_stamp/.config"
cp "$source_root/templates/WebApi/scripts/check-pins.sh" "$pin_stamp/scripts/"
printf '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n' > "$pin_stamp/Probe.csproj"
stamp_pins() {
  printf '<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n  <ItemGroup%s>\n    <PackageVersion Include="%s" Version="1.0.0" />\n  </ItemGroup>\n</Project>\n' "$1" "$2" > "$pin_stamp/Directory.Packages.props"
}
stamp_pins "" BdeDev.Opinion
expect "a stamp that pins only BdeDev.* passes its own pin check" 0 "check-pins: OK, 1 projects" bash "$pin_stamp/scripts/check-pins.sh"
for configuration in Debug Release; do
  stamp_pins " Condition=\"'\$(Configuration)' == '$configuration'\"" Acme.Library
  expect "a third-party pin that only a $configuration build reads is refused" 1 "pins Acme.Library 1.0.0" bash "$pin_stamp/scripts/check-pins.sh"
done

echo "--- the actions this repository runs"
unpinned_actions() {
  local files found
  files="$(find "$1" -name '*.yml' -o -name '*.yaml' | sort)"
  [[ -n "$files" ]] || { echo "no workflow or action under $1"; return 0; }
  while IFS= read -r file; do
    found="$(grep -nE "(^|[^A-Za-z0-9_-])[\"']?uses[\"']?[[:space:]]*:" "$file" || [[ $? -eq 1 ]])"
    found="$(grep -vE '^[0-9]+:[[:space:]]+(- )?uses: (\./[^[:space:]]+|[A-Za-z0-9_.-]+(/[A-Za-z0-9_.-]+)+@[0-9a-f]{40} # v[0-9]+\.[0-9]+\.[0-9]+)$' <<<"$found" || [[ $? -eq 1 ]])"
    [[ -z "$found" ]] || awk -v file="${file#"$1"/}" '{ print file ":" $0 }' <<<"$found"
  done <<<"$files"
}
same "every third-party action under .github names a full commit and the version it is" "$(unpinned_actions "$source_root/.github")" ""
same "each of those actions is at one commit and one version wherever it is used" \
  "$(cat "$workflow"/*.yml "$source_root"/.github/actions/*/action.yml | grep -oE 'uses: [^.][^@]*@.*' | sort -u | sed -E 's/@.*//' | uniq -d)" ""
sha=0123456789abcdef0123456789abcdef01234567
action_line() {
  rm -rf "$work/actions"
  mkdir -p "$work/actions/workflows"
  printf 'jobs:\n  one:\n    steps:\n%s\n' "$2" > "$work/actions/workflows/one.yml"
  if [[ "$3" == refused ]]; then
    text_check "$1 is refused" test -n "$(unpinned_actions "$work/actions")"
  else
    same "$1 is accepted" "$(unpinned_actions "$work/actions")" ""
  fi
}
action_line "an action at a commit with its version" "      - uses: acme/widget@$sha # v1.2.3" accepted
action_line "an action in a subfolder of its repository at a commit with its version" "        uses: acme/widget/deep@$sha # v1.2.3" accepted
action_line "an action of this repository" "      - uses: ./.github/actions/toolchain" accepted
action_line "an action at a moving major tag" "      - uses: acme/widget@v4" refused
action_line "an action at an exact tag" "      - uses: acme/widget@v4.4.0" refused
action_line "an action at a branch" "        uses: acme/widget@main" refused
action_line "an action at a shortened commit" "      - uses: acme/widget@${sha:0:12} # v1.2.3" refused
action_line "an action at a commit that names no version, which Renovate could not update" "      - uses: acme/widget@$sha" refused
action_line "an action at a commit that names only a major" "      - uses: acme/widget@$sha # v4" refused
action_line "an action written in flow style" "      - { uses: acme/widget@v4 }" refused
action_line "an action at a tag whose comment holds an accepted line" "      - uses: acme/widget@v1 # example: uses: ./local" refused
action_line "an action at a tag whose comment holds an accepted pin" "      - uses: acme/widget@v1 # was: uses: acme/widget@$sha # v1.2.3" refused
action_line "an action of this repository with an unpinned one in its comment" "      - uses: ./local # uses: acme/widget@v1" refused
action_line "an action under a quoted key" "      - \"uses\": acme/widget@v4" refused
same "text check: no Renovate rule groups, holds or disables an update by naming one of these actions" \
  "$(jq -r '.packageRules[] | (.matchPackageNames // [])[] | select(startswith("actions/") or startswith("jdx/"))' "$source_root/renovate.json")" ""
same "text check: a version whose commit changed under it is never taken: Renovate's digest updates are off for actions, and only there" \
  "$(jq -c '[.packageRules[] | select((.matchUpdateTypes // []) | index("digest"))]' "$source_root/renovate.json")" \
  '[{"matchManagers":["github-actions"],"matchUpdateTypes":["digest"],"enabled":false}]'

echo "--- the version a tag gives a pack, and two checkouts at one version"
shared_packages="$work/shared-packages"
real_checkout() {
  local dir="$work/$1" project
  mkdir -p "$dir/scripts" "$dir/samples/App" "$dir/packages/BdeDev.Build" "$dir/packages/BdeDev.Opinion"
  cp "$source_root"/scripts/{pack,version,version-props}.sh "$dir/scripts/"
  cp "$source_root"/{BdeDevVersion.props,Directory.Build.props,nuget.config,LICENSE,.gitignore} "$dir/"
  cp "$source_root"/samples/Todo/{Directory.Build.targets,nuget.config} "$dir/samples/App/"
  printf '<Project />\n' > "$dir/samples/App/Directory.Build.props"
  for project in packages/BdeDev.Build/BdeDev.Build packages/BdeDev.Opinion/BdeDev.Opinion BdeDev.Templates; do
    printf '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n    <EnableDefaultItems>false</EnableDefaultItems>\n  </PropertyGroup>\n  <ItemGroup>\n    <None Include="opinion.txt" Pack="true" PackagePath="/" />\n  </ItemGroup>\n</Project>\n' > "$dir/$project.csproj"
    echo "$1" > "$(dirname "$dir/$project")/opinion.txt"
  done
  printf '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include="BdeDev.Opinion" Version="$(BdeDevVersion)" />\n  </ItemGroup>\n</Project>\n' > "$dir/samples/App/App.csproj"
  git init --quiet --initial-branch=main "$dir"
  git -C "$dir" config user.email dev@example.com
  git -C "$dir" config user.name dev
  git -C "$dir" add -A
  git -C "$dir" commit --quiet -m start
}
in_checkout() {
  local dir="$work/$1"
  shift
  (cd "$dir" && env NUGET_PACKAGES="$shared_packages" MSBUILDDISABLENODEREUSE=1 "$@")
}
restored_opinion() {
  local folder
  in_checkout "$1" dotnet restore samples/App/App.csproj -nologo > "$work/restore.log" 2>&1 || { cat "$work/restore.log"; return; }
  folder="$(jq -r '.packageFolders | keys[0]' "$work/$1/samples/App/obj/project.assets.json")"
  cat "${folder%/}"/bdedev.opinion/9.9.9/opinion.txt
}
real_checkout first
expect "a project built before anything is packed stops and names the script that packs" 1 "Run scripts/pack.sh" \
  in_checkout first dotnet build samples/App/App.csproj -nologo
expect "a package packed on its own before that stops the same way" 1 "Run scripts/pack.sh" \
  in_checkout first dotnet pack packages/BdeDev.Opinion/BdeDev.Opinion.csproj -nologo
git -C "$work/first" tag v9.9.9-rc.1
expect "a pack on a commit tagged v9.9.9-rc.1 is that version" 0 "pack: 9.9.9-rc.1" in_checkout first scripts/pack.sh
git -C "$work/first" tag v9.9.9
expect "with v9.9.9 on the same commit, a pack that names no tag is 9.9.9" 0 "BdeDev.Opinion.9.9.9.nupkg" in_checkout first scripts/pack.sh
expect "and one that names v9.9.9-rc.1 is still 9.9.9-rc.1" 0 "pack: 9.9.9-rc.1" in_checkout first scripts/pack.sh out/candidate v9.9.9-rc.1
same "every package of it, and nothing else, is at that version" "$(cd "$work/first/out/candidate" && printf '%s\n' * | paste -sd' ' -)" \
  "BdeDev.Build.9.9.9-rc.1.nupkg BdeDev.Opinion.9.9.9-rc.1.nupkg BdeDev.Templates.9.9.9-rc.1.nupkg"
real_checkout second
git -C "$work/second" tag v9.9.9
expect "one checkout packs 9.9.9" 0 "pack: 9.9.9" in_checkout first scripts/pack.sh
expect "a second one packs other contents at the same version" 0 "pack: 9.9.9" in_checkout second scripts/pack.sh
same "the second checkout restores the package it packed" "$(restored_opinion second)" second
same "and the first one its own, though both name the same NuGet packages folder" "$(restored_opinion first)" first
echo repacked > "$work/first/packages/BdeDev.Opinion/opinion.txt"
expect "a changed package is packed again at the same version" 0 "pack: 9.9.9" in_checkout first scripts/pack.sh
same "and is what the next restore takes" "$(restored_opinion first)" repacked

echo "--- what a stranger is given"
fence='```'
readme_block() {
  awk -v fence="$fence" -v wanted="$1" '
    /^## / { section = $0 }
    section == "## Install and stamp" && !inside && $0 == fence "bash" { inside = 1; block++; next }
    inside && $0 == fence { inside = 0; next }
    inside && block == wanted { print }
  ' "$source_root/README.md"
}
token_block="$(readme_block 1)"
install_block="$(readme_block 2)"
as_a_reader() {
  rm -rf "$work/stranger" "$work/stranger-tmp"
  mkdir -p "$work/stranger" "$work/stranger-tmp"
  rm -f "$INSTALL_RECORD"
  : > "$DOTNET_LOG"
  env -u GITHUB_TOKEN HOME="$work/stranger" TMPDIR="$work/stranger-tmp" "$@" <<<"${reader_token-stranger_token}"
}
reader_script="cd '$work/stranger'"$'\n'"$token_block"$'\n'"$install_block"
stamped() {
  grep -c '^new bde-webapi' "$DOTNET_LOG" || true
}
for settings in "" "set -e" "set -u" "set -o pipefail"; do
  how="with ${settings:-no shell settings}"
  expect "the README's install commands, $how, stop at a failed install" 103 "the feed refused the install" as_a_reader INSTALL_FAILS=1 bash -c "$settings"$'\n'"$reader_script"
  same "$how, a failed install stamps nothing and leaves no configuration behind" "$(stamped) [$(find "$work/stranger-tmp" -mindepth 1)]" "0 []"
done
reader_token="" expect "the README's install commands stop when no token was typed" 1 "GITHUB_TOKEN" as_a_reader bash -c "$reader_script"
same "with no token nothing is installed or stamped" "$(grep -c '^new' "$DOTNET_LOG" || true)" 0
expect "the README's install commands run as written" 0 "installed the following templates" as_a_reader bash -c "$reader_script"
same "a finished install is followed by one stamp and leaves no configuration behind" "$(stamped) [$(find "$work/stranger-tmp" -mindepth 1)]" "1 []"
same "the README's install passes the token to no command" "$(grep -c stranger_token "$DOTNET_LOG" || true)" 0
same "the README installs from a config that clears every other source and names the owner's feed alone" \
  "$(grep -c '<clear />' "$INSTALL_RECORD") $(grep -oE '<add key="[^"]*" value="[^"]*"' "$INSTALL_RECORD" | grep -c '://') $(grep -oE 'https://[^"]*' "$INSTALL_RECORD")" \
  "3 1 https://nuget.pkg.github.com/bde-dev/index.json"
same "the README's config names the variable that holds the token, never the token" \
  "$(grep -c '%GITHUB_TOKEN%' "$INSTALL_RECORD") $(grep -c stranger_token "$INSTALL_RECORD" || true)" "1 0"
same "the README's install leaves nothing behind in the home folder" "$(find "$work/stranger" -type f)" ""
same "text check: the README asks for no token but one limited to read:packages, and never writes one to NuGet's own config" \
  "$(grep -nE 'gh auth|nuget add source|clear-text' "$source_root/README.md" "$source_root"/templates/*/nuget.stamp.config || true)" ""
text_check "benchmarks.yml fails a run that executed no benchmark or in which one failed, whatever BenchmarkDotNet exits with" \
  has_all "$(cat "$workflow/benchmarks.yml")" "set -o pipefail" "grep -qE 'executed benchmarks: [1-9]'" "if grep -E 'Benchmarks with issues|^// ERROR'"
text_check "benchmarks.yml installs through canary-install.sh" grep -qF "bash repo/scripts/canary-install.sh" "$workflow/benchmarks.yml"
same "text check: every rule the ZAP scan ignores carries its reason, so the lines of tests/zap/rules.tsv without one number" \
  "$(grep -cvE $'^[0-9]+\tIGNORE\t\\([^ )].{19,}\\)$' "$source_root/tests/zap/rules.tsv")" 0
same "text check: the ZAP scan opens no folder to everyone but one inside its own private work folder" \
  "$(grep -nE 'chmod|install -m|umask' "$source_root/tests/zap/scan.sh" | grep -vE '^[0-9]+:chmod 777 "\$work/report"$' || true)" ""
zap_document='{"paths":{"/todos":{"get":{"responses":{"200":{}}},"post":{"responses":{"201":{},"400":{}}}},"/todos/{id}":{"parameters":[],"get":{"responses":{"200":{},"404":{}}}},"/todos/{id}/complete":{"put":{"responses":{"204":{},"404":{}}}}}}'
zap_log="HTTP GET /todos responded 200 in 1 ms
HTTP POST /todos responded 201 in 1 ms
HTTP GET /todos/7f responded 200 in 1 ms
HTTP PUT /todos/7f/complete responded 204 in 1 ms"
zap_coverage() {
  printf '%s' "$1" > "$work/zap-openapi.json"
  printf '%s\n' "$2" > "$work/zap-service.log"
  bash "$source_root/tests/zap/coverage.sh" "$work/zap-openapi.json" "$work/zap-service.log"
}
expect "the ZAP scan's coverage passes when every operation of the document answered with success" 0 "all 4 operations" zap_coverage "$zap_document" "$zap_log"
expect "an operation added to the document that the scan never reached fails it" 1 "DELETE /todos/{id} (204)" \
  zap_coverage "$(jq -c '.paths["/todos/{id}"].delete = {responses: {"204": {}}}' <<<"$zap_document")" "$zap_log"
expect "so does one that only ever answered 404" 1 "attacked: GET /todos/{id} (200)" zap_coverage "$zap_document" "$(sed 's|/todos/7f responded 200|/todos/7f responded 404|' <<<"$zap_log")"
expect "a longer path does not stand in for a shorter one" 1 "attacked: GET /todos/{id} (200)" zap_coverage "$zap_document" "$(sed 's|GET /todos/7f responded|GET /todos/7f/complete responded|' <<<"$zap_log")"
zap_searchable="$(jq -c '.paths["/todos/search"].get = {responses: {"200": {}}}' <<<"$zap_document")"
expect "a request a literal path answered covers that path beside the templated one" 0 "all 5 operations" \
  zap_coverage "$zap_searchable" "$zap_log"$'\nHTTP GET /todos/search responded 200 in 1 ms'
expect "and never the templated one, whose own requests got no success" 1 "attacked: GET /todos/{id} (200)" \
  zap_coverage "$zap_searchable" "$(sed 's|/todos/7f responded|/todos/search responded|' <<<"$zap_log")"
expect "not in another case either, since routing ignores case" 1 "attacked: GET /todos/{id} (200)" \
  zap_coverage "$zap_searchable" "$(sed 's|/todos/7f responded|/todos/Search responded|' <<<"$zap_log")"$'\nHTTP GET /todos/search responded 200 in 1 ms'
expect "nor percent-encoded, since routing decodes it" 1 "attacked: GET /todos/{id} (200)" \
  zap_coverage "$zap_searchable" "$(sed 's|/todos/7f responded|/todos/%73earch responded|' <<<"$zap_log")"$'\nHTTP GET /todos/search responded 200 in 1 ms'
expect "a literal path claims only the methods it has" 0 "all 6 operations" \
  zap_coverage "$(jq -c '.paths["/todos/{id}"].delete = {responses: {"204": {}}}' <<<"$zap_searchable")" "$zap_log"$'\nHTTP GET /todos/search responded 200 in 1 ms\nHTTP DELETE /todos/search responded 204 in 1 ms'
expect "of two templated paths the one literal further left claims the request" 1 "attacked: PUT /todos/{id}/complete (204)" \
  zap_coverage "$(jq -c '.paths["/todos/search/{term}"].put = {responses: {"204": {}}}' <<<"$zap_document")" "$(sed 's|/todos/7f/complete|/todos/search/complete|' <<<"$zap_log")"
expect "and a segment that is partly literal comes before one that is all parameter" 1 "attacked: GET /todos/{id} (200)" \
  zap_coverage "$(jq -c '.paths["/todos/{id}.csv"].get = {responses: {"200": {}}}' <<<"$zap_document")" "$(sed 's|/todos/7f responded|/todos/7f.csv responded|' <<<"$zap_log")"
expect "an operation that documents no success answer is refused" 1 "GET /todos documents no 2xx answer" zap_coverage '{"paths":{"/todos":{"get":{"responses":{"404":{}}}}}}' "$zap_log"
expect "a document without an operation is refused" 1 "names no operation" zap_coverage '{"paths":{}}' "$zap_log"
text_check "the ZAP scan holds its coverage to the document the stamp's build wrote" grep -qF '"$here/coverage.sh" "$work/openapi/Scanned.Api.json"' "$source_root/tests/zap/scan.sh"
text_check "the ZAP scan runs silent, so its rules are those of the pinned image" grep -qF -- '-z "-silent ' "$source_root/tests/zap/scan.sh"
same "text check: benchmarks.yml adds no NuGet source and installs no template itself" "$(grep -nE 'nuget add source|dotnet new install' "$workflow/benchmarks.yml" || true)" ""
sources_of_own_packages() {
  tr -d '\n' < "$1" | grep -oE '<packageSource key="[^"]*">([^<]|<package )*</packageSource>' | sed -E 's/<packageSource key="([^"]*)">/\1:/; s/<package pattern="([^"]*)" *\/>/\1/; s/<.*//; s/ //g' | paste -sd' ' -
}
for config in nuget.config samples/Todo/nuget.config; do
  same "text check: $config takes BdeDev.* from artifacts/ alone and the rest from nuget.org" \
    "$(sources_of_own_packages "$source_root/$config") $(grep -oE 'key="local" value="[^"]*"' "$source_root/$config" | sed 's|value="../../|value="|')" \
    'local:BdeDev.* nuget.org:* key="local" value="artifacts"'
done
for project in templates/WebApi samples/Todo; do
  compose="$source_root/$project/compose.yaml"
  published="$(awk '/^    ports:$/ { inside = 1; next } inside && /^      - / { print $2; next } { inside = 0 }' "$compose")"
  text_check "$project publishes ports" test "$(count_lines "$published")" -ge 5
  same "text check: $project publishes every port on 127.0.0.1 only" "$(grep -v '^"127\.0\.0\.1:' <<<"$published" || true)" ""
  text_check "$project's API waits for a Postgres that answers over TCP, which its first-start setup does not" \
    has_all "$(tr -s ' \n' ' ' < "$compose")" "postgres: condition: service_healthy" 'test: ["CMD", "pg_isready", "--host=127.0.0.1"'
  same "text check: $project sends telemetry to localhost on the host and to the collector inside Compose" \
    "$(cat "$source_root/$project"/src/*.Api/appsettings.Development.json "$compose" | grep -oE 'OTEL_EXPORTER_OTLP_ENDPOINT[":= ]+http://[a-z]+:4317' | grep -oE '[a-z]+:4317' | paste -sd' ' -)" \
    "localhost:4317 collector:4317"
  same "text check: $project's Dockerfile publishes with no second restore" \
    "$(cat "$source_root/$project"/src/*.Api/Dockerfile | grep 'dotnet publish' | grep -vc -- '--no-restore')" 0
done
bot="$source_root/templates/DiscordBot"
same "text check: the bot template publishes one port, the collector's, on 127.0.0.1" \
  "$(awk '/^    ports:$/ { inside = 1; next } inside && /^      - / { print $2; next } { inside = 0 }' "$bot/compose.yaml" | paste -sd' ' -)" '"127.0.0.1:4317:4317"'
same "text check: the bot template sends telemetry to localhost on the host and to the collector inside Compose" \
  "$(cat "$bot"/src/*/appsettings.Development.json "$bot/compose.yaml" | grep -oE 'OTEL_EXPORTER_OTLP_ENDPOINT[":= ]+http://[a-z]+:4317' | grep -oE '[a-z]+:4317' | paste -sd' ' -)" \
  "localhost:4317 collector:4317"
same "text check: the bot template asks its owner for one token and one server id" \
  "$(grep -oE '[$][{][A-Z_]+[}]' "$bot/compose.yaml" | sort -u | paste -sd' ' -)" '${DISCORD_GUILD_ID} ${DISCORD_TOKEN}'
same "text check: the bot template's Dockerfile publishes with no second restore" \
  "$(cat "$bot"/src/*/Dockerfile | grep 'dotnet publish' | grep -vc -- '--no-restore')" 0
generated="$(tr -s ' \n' ' ' < "$source_root/GENERATED-PROJECTS.md")"
text_check "generated files may be used under any terms, with no notice to keep" \
  has_all "$generated" "under any terms you choose" "You do not need to keep the MIT copyright notice or permission notice in the generated project"
text_check "the template pack carries the permission for generated projects" \
  has_all "$(cat "$source_root/BdeDev.Templates.csproj")" '<None Include="GENERATED-PROJECTS.md" Pack="true" PackagePath="/" />'
text_check "no template stamps a notice of this repository's licence" \
  test -z "$(find "$source_root/templates" -iname '*NOTICE*')"
text_check "no template stamps a LICENSE, which would read as the licence of the consumer's own code" \
  test -z "$(find "$source_root/templates" -iname 'LICENSE*' -o -iname 'COPYING*')"

echo "--- the canary"
rm -f "$INSTALL_RECORD"
expect "the canary installs the exact version through the stubbed dotnet new install" 0 "installed pack: 0.1.1-rc.1" bash "$source_root/scripts/canary-install.sh" 0.1.1-rc.1
if [[ -f "$INSTALL_RECORD" ]] && grep -q '<clear />' "$INSTALL_RECORD" && [[ "$(grep -c '<add key=.*value="https' "$INSTALL_RECORD")" == 1 ]]; then
  pass "the config in the stubbed install's folder clears sources and adds only the feed"
else
  flunk "the config in the stubbed install's folder does not clear sources and add only the feed"
fi
expect "a feed address that holds XML's own characters is installed from" 0 "installed pack: 0.1.1-rc.1" \
  env CANARY_FEED='https://feed.example/index.json?a=1&b="2"<3>' bash "$source_root/scripts/canary-install.sh" 0.1.1-rc.1
same "and is written into the config escaped, so the config stays XML and names that address" "$(grep -o 'key="feed" value="[^ ]*"' "$INSTALL_RECORD")" \
  'key="feed" value="https://feed.example/index.json?a=1&amp;b=&quot;2&quot;&lt;3&gt;"'
expect "the canary refuses a version that is not in normalised form" 1 "normalised form" bash "$source_root/scripts/canary-install.sh" 0.1.01
for token in ghs_1_a.b-c 'a&b<c"d'; do
  rm -f "$INSTALL_RECORD"
  : > "$DOTNET_LOG"
  expect "a token holding $token passes the script" 0 "installed pack: 0.1.1-rc.1" env GITHUB_TOKEN="$token" bash "$source_root/scripts/canary-install.sh" 0.1.1-rc.1
  same "the isolated config names the variable that holds it, never the token, and no command is given it" \
    "$(grep -o 'ClearTextPassword" value="[^"]*"' "$INSTALL_RECORD" 2>/dev/null) $(cat "$INSTALL_RECORD" "$DOTNET_LOG" | grep -cF -- "$token" || true)" 'ClearTextPassword" value="%GITHUB_TOKEN%" 0'
done
same "text check: no workflow writes a token into a NuGet configuration" "$(grep -nE 'nuget add source|clear-text|ClearTextPassword' "$workflow"/*.yml "$source_root"/scripts/*.sh | grep -vF 'value="%GITHUB_TOKEN%"' || true)" ""
expect "an empty token is still refused" 1 "GITHUB_TOKEN is needed" env GITHUB_TOKEN= bash "$source_root/scripts/canary-install.sh" 0.1.1-rc.1

mkdir -p "$work/stamp"
printf '<Project>\n  <ItemGroup>\n    <PackageVersion  Include="BdeDev.Api" Version="0.1.1" />\n    <PackageVersion Include="BdeDev.Build" Version="0.1.1" />\n    <PackageVersion Include="Other" Version="1.0.0" />\n  </ItemGroup>\n</Project>\n' > "$work/stamp/Directory.Packages.props"
expect "both BdeDev.* pins are made stale, the one written with two spaces included" 0 "2 BdeDev.* pins" bash "$source_root/scripts/canary-stale-pins.sh" "$work/stamp/Directory.Packages.props"
same "after the edit both BdeDev.* pins read 0.0.1 and the other pin is untouched" \
  "$(grep -oE 'Include="[^"]*" Version="[^"]*"' "$work/stamp/Directory.Packages.props" | paste -sd' ' -)" \
  'Include="BdeDev.Api" Version="0.0.1" Include="BdeDev.Build" Version="0.0.1" Include="Other" Version="1.0.0"'
printf '<Project>\n  <ItemGroup>\n    <PackageVersion Include="Other" Version="1.0.0" />\n  </ItemGroup>\n</Project>\n' > "$work/no-pins.props"
expect "canary-stale-pins exits 1 on a props file with no BdeDev.* pin" 1 "pins no BdeDev.* package" bash "$source_root/scripts/canary-stale-pins.sh" "$work/no-pins.props"
printf '<Project>\n  <ItemGroup>\n    <PackageVersion  Include="BdeDev.Api"   Version="0.1.1" />\n    <PackageVersion Include="BdeDev.Build" Version="0.1.1" />\n  </ItemGroup>\n</Project>\n' > "$work/at.props"
expect "canary-pins-at passes when both pins, one written with extra spaces, are at the version" 0 "all 2 BdeDev.* pins" bash "$source_root/scripts/canary-pins-at.sh" "$work/at.props" 0.1.1
expect "canary-pins-at exits 1 when the extra-spaced pin is at another version" 1 "BdeDev.Api" bash "$source_root/scripts/canary-pins-at.sh" "$work/at.props" 0.1.2

renovate_report() {
  jq -n --argjson files "$1" '{repositories: {local: {packageFiles: {nuget: $files}}}}' > "$work/report.json"
}
central() {
  jq -cn --argjson deps "$1" '[{packageFile: "Directory.Packages.props", deps: $deps}]'
}
dep() {
  jq -cn --arg name "$1" --arg new "$2" --arg skip "${3:-}" --arg current "${4:-0.0.9}" '{depName: $name, currentValue: "0.0.1", currentVersion: $current, skipReason: (if $skip == "" then null else $skip end), warnings: [], updates: (if $new == "" then [] else [{newVersion: $new, branchName: "renovate/bdedev-opinions"}] end)}'
}
reached_dep() {
  jq -cn --arg name "$1" '"https://nuget.pkg.github.com/acme/index.json" as $feed | {datasource: "nuget", depType: "nuget", depName: $name, currentValue: "0.0.1", registryUrls: [$feed], packageName: $name, updates: [], versioning: "nuget", warnings: [], sourceUrl: "https://github.com/acme/widgets", registryUrl: $feed, skipReason: "invalid-value"}'
}
unreached_dep() {
  jq -cn --arg name "$1" '{datasource: "nuget", depType: "nuget", depName: $name, currentValue: "0.0.1", registryUrls: ["https://nuget.pkg.github.com/acme/index.json"], packageName: $name, updates: [], versioning: "nuget", warnings: [{topic: $name, message: "Failed to look up nuget package \($name): no-result"}]}'
}
report_check() {
  expect "$1" "$2" "$3" bash "$source_root/scripts/canary-renovate-report.sh" "$work/report.json" "$4" "$work/stamp"
}
clear_fixtures
fixture "repos/$repo_slug" <<<'{"owner": {"type": "User"}}'
feed_versions BdeDev.Api 0.0.9 0.1.0 0.1.1-rc.1
feed_versions BdeDev.Build 0.0.9 0.1.0 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.1),$(dep BdeDev.Build 0.1.1),$(dep Other 2.0.0-beta.1)]")"
report_check "the report check passes when both pins move to 0.1.1, ignoring a prerelease offered to a non-BdeDev package" 0 "all 2 BdeDev.* pins of Directory.Packages.props move to 0.1.1" 0.1.1
renovate_report "$(central "[$(dep BdeDev.Api 0a1a1),$(dep BdeDev.Build 0a1a1)]")"
report_check "the report check exits 1 when the offered version is 0a1a1, not 0.1.1" 1 "did not propose 0.1.1" 0.1.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(dep BdeDev.Build "" internal-package)]")"
report_check "the report check exits 1 when the central entry skipped BdeDev.Build" 1 "made no clean lookup in Directory.Packages.props for these pins it holds: BdeDev.Build" 0.1.1-rc.1
renovate_report "[]"
report_check "the report check exits 1 on a report with no package file" 1 "made no clean lookup in Directory.Packages.props" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0)]")"
report_check "the report check exits 1 when the central entry lists only BdeDev.Api of the stamp's two pins" 1 "for these pins it holds: BdeDev.Build" 0.1.1-rc.1
renovate_report "$(jq -cn --argjson central "$(central "[$(dep BdeDev.Api 0.1.0),$(dep BdeDev.Build "" internal-package)]")" --argjson other "[{\"packageFile\": \"src/Probe.Api/Probe.Api.csproj\", \"deps\": [$(dep BdeDev.Build 0.1.0)]}]" '$central + $other')"
report_check "the report check exits 1 when the central entry skipped BdeDev.Build though a project file's entry resolved it" 1 "for these pins it holds: BdeDev.Build" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(dep BdeDev.Build "")]")"
report_check "the report check exits 1 when BdeDev.Build, released on the feed, has no grouped update" 1 "proposed no update on renovate/bdedev-opinions in Directory.Packages.props for these pins, which have a newer release on the feed: BdeDev.Build" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.1-rc.1),$(dep BdeDev.Build 0.1.0)]")"
report_check "the report check exits 1 when BdeDev.Api is offered 0.1.1-rc.1" 1 "proposed a prerelease" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(dep BdeDev.Build 0.1.0)]")"
report_check "the report check passes a candidate when both released pins move on the grouped branch" 0 "all 2 BdeDev.* pins of Directory.Packages.props looked up, 2 with a release moved" 0.1.1-rc.1
feed_versions BdeDev.Build 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(dep BdeDev.Build "")]")"
report_check "the report check passes a candidate that first releases BdeDev.Build, whose only feed version is 0.1.1-rc.1, with no update for it" 0 "1 with a release moved on renovate/bdedev-opinions, 1 first released by this candidate" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(reached_dep BdeDev.Build)]")"
report_check "the report check passes a candidate that first releases BdeDev.Build when Renovate reached the feed and found no release to resolve the pin to" 0 "1 with a release moved on renovate/bdedev-opinions, 1 first released by this candidate" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(unreached_dep BdeDev.Build)]")"
report_check "a first release whose lookup failed is still refused" 1 "made no clean lookup in Directory.Packages.props for these pins it holds: BdeDev.Build" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(reached_dep BdeDev.Build | jq -c '.warnings = [{topic: "BdeDev.Build", message: "Failed to look up nuget package BdeDev.Build"}]')]")"
report_check "so is one that reached the feed and carries a warning" 1 "for these pins it holds: BdeDev.Build" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(reached_dep BdeDev.Build | jq -c 'del(.registryUrl)')]")"
report_check "so is one whose report names no feed that answered for it" 1 "for these pins it holds: BdeDev.Build" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(reached_dep BdeDev.Build)]")"
report_check "a release never passes on a pin Renovate resolved to nothing" 1 "for these pins it holds: BdeDev.Build" 0.1.1
feed_versions BdeDev.Build
report_check "a package the feed's API lists with no version is refused" 1 "lists no version of BdeDev.Build" 0.1.1-rc.1
feed_versions BdeDev.Build 0.1.0 0.1.1-rc.1
report_check "a package with a release on the feed still needs a clean lookup" 1 "for these pins it holds, which have a release on the feed: BdeDev.Build" 0.1.1-rc.1
feed_versions BdeDev.Build 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api ""),$(dep BdeDev.Build "")]")"
report_check "with one new package, the established BdeDev.Api still needs its grouped update" 1 "which have a newer release on the feed: BdeDev.Api" 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.1),$(dep BdeDev.Build 0.1.0)]")"
report_check "the release canary still needs every pin, the new one included, at exactly 0.1.1" 1 "did not propose 0.1.1 on renovate/bdedev-opinions in Directory.Packages.props for: BdeDev.Build" 0.1.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.1),$(dep BdeDev.Build "" "" 0.1.1)]")"
feed_versions BdeDev.Build 0.1.1-rc.1 0.1.1
report_check "the release canary passes a package whose only release is this one, since Renovate resolves its stale pin straight to it" 0 "all 2 BdeDev.* pins of Directory.Packages.props move to 0.1.1 on renovate/bdedev-opinions, 1 of them first released at it" 0.1.1
feed_versions BdeDev.Build 0.1.0 0.1.1-rc.1 0.1.1
report_check "not one the feed holds an earlier release of, which Renovate should have moved from" 1 "is not the one release on the feed of these pins, which Renovate resolved straight to it: BdeDev.Build" 0.1.1
feed_versions BdeDev.Build 0.1.1-rc.1
report_check "nor one whose release the feed does not list" 1 "is not the one release on the feed of these pins, which Renovate resolved straight to it: BdeDev.Build" 0.1.1
echo "gh: Not Found (HTTP 404)" > "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Build/versions").fail"
expect "nor one the feed answers 404 for, asked as often as a candidate's" 1 "still answered 404 for BdeDev.Build after 2 attempt(s)" \
  env CANARY_ATTEMPTS=2 CANARY_WAIT=0 bash "$source_root/scripts/canary-renovate-report.sh" "$work/report.json" 0.1.1 "$work/stamp"
rm -f "$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Build/versions").fail"
renovate_report "$(central "[$(dep BdeDev.Api 0.1.1),$(dep BdeDev.Build 0.1.0 "" 0.1.1)]")"
report_check "but not one that Renovate would move anywhere else" 1 "did not propose 0.1.1 on renovate/bdedev-opinions in Directory.Packages.props for: BdeDev.Build" 0.1.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.1),$(dep BdeDev.Build "" "" 0.1.1 | jq -c '.currentValue = "0.1.1"')]")"
report_check "nor a pin nobody made stale, which resolves to 0.1.1 whatever was released before it" 1 "did not propose 0.1.1 on renovate/bdedev-opinions in Directory.Packages.props for: BdeDev.Build" 0.1.1
feed_versions BdeDev.Api 0.1.0 0.1.1-rc.1
feed_versions BdeDev.Build 0.1.0 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api "" "" 0.1.0),$(dep BdeDev.Build "" "" 0.1.0)]")"
report_check "the report check passes a candidate when the feed's one release is what Renovate already resolves both pins to" 0 "0 with a release moved on renovate/bdedev-opinions, 0 first released by this candidate, 2 already at the newest release" 0.1.1-rc.1
report_check "the release that follows it still needs both pins to move" 1 "did not propose 0.1.1" 0.1.1
feed_versions BdeDev.Api 0.1.0 0.1.10 0.1.9 0.1.11-rc.1
renovate_report "$(central "[$(dep BdeDev.Api "" "" 0.1.9),$(dep BdeDev.Build "" "" 0.1.0)]")"
report_check "a pin resolved to 0.1.9 when the feed holds 0.1.10 still needs its grouped update" 1 "which have a newer release on the feed: BdeDev.Api" 0.1.11-rc.1
feed_versions BdeDev.Api 0.0.9 0.1.0 0.1.1-rc.1
feed_versions BdeDev.Build 0.0.9 0.1.0 0.1.1-rc.1
renovate_report "$(central "[$(dep BdeDev.Api 0.1.0),$(dep BdeDev.Build 0.1.0)]")"
build_versions="$(fixture_path "users/${repo_slug%%/*}/packages/nuget/BdeDev.Build/versions")"
echo "gh: Not Found (HTTP 404)" > "$build_versions.fail-once"
: > "$GH_LOG"
expect "the report check passes when BdeDev.Build's versions answer 404 once, within CANARY_ATTEMPTS=2" 0 "2 with a release moved" \
  env CANARY_ATTEMPTS=2 CANARY_WAIT=0 bash "$source_root/scripts/canary-renovate-report.sh" "$work/report.json" 0.1.1-rc.1 "$work/stamp"
same "BdeDev.Build's versions were asked for twice" "$(calls_to 'nuget/BdeDev.Build/versions')" 2
echo "gh: Not Found (HTTP 404)" > "$build_versions.fail"
expect "the report check exits 1 when BdeDev.Build's versions still answer 404 after CANARY_ATTEMPTS=2" 1 "still answered 404 for BdeDev.Build after 2 attempt(s)" \
  env CANARY_ATTEMPTS=2 CANARY_WAIT=0 bash "$source_root/scripts/canary-renovate-report.sh" "$work/report.json" 0.1.1-rc.1 "$work/stamp"
echo "gh: Resource not accessible by integration (HTTP 403)" > "$build_versions.fail"
: > "$GH_LOG"
expect "the report check exits 1 at once when BdeDev.Build's versions answer 403" 1 "could not read the versions of BdeDev.Build" \
  env CANARY_ATTEMPTS=3 CANARY_WAIT=0 bash "$source_root/scripts/canary-renovate-report.sh" "$work/report.json" 0.1.1-rc.1 "$work/stamp"
same "the 403'd versions request was made exactly once" "$(calls_to 'nuget/BdeDev.Build/versions')" 1
rm -f "$build_versions.fail"

expect "an image whose stubbed find prints nothing and exits 0 passes" 0 "carries no agent file" bash "$source_root/scripts/canary-image-agent-files.sh" probe:ci
same "the docker run arguments include --user 0" "$(grep -o -- '--user 0' "$DOCKER_RECORD")" "--user 0"
expect "a find that exits 1 fails the check, since an unread folder could hide an agent file" 1 "could not read every folder" env DOCKER_RUN_STATUS=1 bash "$source_root/scripts/canary-image-agent-files.sh" probe:ci
expect "an image that cannot be inspected fails the check" 1 "could not inspect the image" env DOCKER_INSPECT=fail bash "$source_root/scripts/canary-image-agent-files.sh" probe:ci
expect "a docker run that exits 125 fails the check" 1 "docker run exited 125" env DOCKER_RUN_STATUS=125 bash "$source_root/scripts/canary-image-agent-files.sh" probe:ci
expect "an image whose find prints an agent file fails the check" 1 "carries agent files" env DOCKER_RUN_OUTPUT=/app/AGENTS.md bash "$source_root/scripts/canary-image-agent-files.sh" probe:ci

echo "--- The canary reads each default stamp's three signals out of its own collector"
telemetry="$work/telemetry"
mkdir -p "$telemetry/bin" "$telemetry/stamp"
cat > "$telemetry/bin/docker" <<'SH'
#!/usr/bin/env bash
printf '%s token=%s guild=%s project=%s\n' "$*" "${DISCORD_TOKEN:-}" "${DISCORD_GUILD_ID:-}" "${COMPOSE_PROJECT_NAME:-}" >> "$TELEMETRY_CALLS"
case "$1 ${2:-}" in
  "compose config") printf '%s' "$COMPOSE_CONFIG" ;;
  "compose up") exit "${COMPOSE_UP_STATUS:-0}" ;;
  "compose ps") echo app-container ;;
  "compose logs") [[ "$*" != *collector* ]] || cat "$COLLECTOR_LOG" ;;
  "compose stop" | "compose down") ;;
  "inspect "*) echo 192.0.2.1 ;;
  *) echo "docker stub: '$*' is not stubbed" >&2; exit 1 ;;
esac
SH
cat > "$telemetry/bin/curl" <<'SH'
#!/usr/bin/env bash
exit "${CURL_STATUS:-0}"
SH
chmod +x "$telemetry/bin/docker" "$telemetry/bin/curl"
export TELEMETRY_CALLS="$telemetry/calls.log" COLLECTOR_LOG="$telemetry/collector.log"
export COMPOSE_CONFIG='{"services":{"collector":{"image":"otel"},"api":{"build":{"context":"."}}}}'
collected() {
  printf '2026-01-01T00:00:00.000Z\tinfo\t%s #0\nResource SchemaURL: \nResource attributes:\n     -> telemetry.sdk.language: Str(dotnet)\n     -> service.name: Str(%s)\nScope #0\nAttributes:\n     -> service.name: Str(%s)\n' "$1" "$2" "${3:-$2}"
}
telemetry_check() {
  local name="$1" status="$2" text="$3"
  shift 3
  : > "$TELEMETRY_CALLS"
  expect "$name" "$status" "$text" env PATH="$telemetry/bin:$PATH" TELEMETRY_ATTEMPTS=2 TELEMETRY_WAIT=0 DISCORD_TOKEN=a-callers-token "$@" \
    bash "$source_root/scripts/canary-telemetry.sh" "$telemetry/stamp" Probe.Api
}
{ collected ResourceSpans Probe.Api; collected ResourceMetrics Probe.Api; collected ResourceLog Probe.Api; } > "$COLLECTOR_LOG"
telemetry_check "a stamp whose three signals reached the collector passes" 0 "received logs metrics traces from api under service.name Probe.Api"
same "the app is stopped before the collector is read, so what it buffers is sent first, and the stack is taken down last" \
  "$(grep -oE '^compose (up|stop|logs|down)' "$TELEMETRY_CALLS" | sed 's/^compose //' | paste -sd' ' -)" "up stop logs down"
same "every call gets the malformed token the bot never sends to Discord, whatever token the caller holds" \
  "$(grep -c 'token=not-a-token guild=[0-9]' "$TELEMETRY_CALLS")" "$(count_lines "$(cat "$TELEMETRY_CALLS")")"
projects_of_the_run() { sed -n 's/.* project=//p' "$TELEMETRY_CALLS" | sort -u; }
first_run="$(projects_of_the_run)"
same "one run works in one Compose project" "$(count_lines "$first_run")" 1
same "and removes the images Compose built for it with the rest" "$(grep -c '^compose down .*--rmi local' "$TELEMETRY_CALLS" || true)" 1
telemetry_check "a second run passes, with a caller's own project named in its environment" 0 "received logs metrics traces" COMPOSE_PROJECT_NAME=someone-elses
second_run="$(projects_of_the_run)"
text_check "each run's project is its own, never the caller's or another run's, so the cleanup reaches nothing it did not make" \
  test "$(printf '%s\n' someone-elses canary-telemetry "$first_run" "$second_run" | sort -u | wc -l)" -eq 4
telemetry_check "an app that never answers fails the check" 1 "api never answered /health/live" CURL_STATUS=7
same "and its stack is still taken down" "$(grep -c '^compose down' "$TELEMETRY_CALLS")" 1
telemetry_check "a compose file that does not start fails the check" 1 "docker compose up failed" COMPOSE_UP_STATUS=17
telemetry_check "a compose file that builds no service fails the check" 1 "expected one service that compose.yaml builds, found: none" \
  COMPOSE_CONFIG='{"services":{"collector":{"image":"otel"}}}'
{ collected ResourceMetrics Probe.Api; collected ResourceLog Probe.Api; } > "$COLLECTOR_LOG"
telemetry_check "a stamp whose traces never arrive fails the check" 1 "only: logs metrics; wanted logs metrics traces"
{ collected ResourceSpans Probe.Api; collected ResourceLog Probe.Api; } > "$COLLECTOR_LOG"
telemetry_check "a stamp whose metrics never arrive fails the check" 1 "only: logs traces; wanted logs metrics traces"
{ collected ResourceSpans Probe.Api; collected ResourceMetrics Probe.Api; } > "$COLLECTOR_LOG"
telemetry_check "a stamp whose logs never arrive fails the check" 1 "only: metrics traces; wanted logs metrics traces"
{ collected ResourceSpans unknown_service Probe.Api; collected ResourceMetrics Probe.Api; collected ResourceLog Probe.Api; } > "$COLLECTOR_LOG"
telemetry_check "a signal under another service.name does not count, even when a record's own attribute holds the right one" 1 "only: logs metrics; wanted logs metrics traces"
stamp_job="$(job_block consumer.yml stamp)"
for template in "$source_root"/templates/*/.template.config/template.json; do
  short_name="$(jq -r '.shortName' "$template")"
  same "text check: the canary stamps $short_name with its defaults" \
    "$(grep -A1 -xF "          - template: $short_name" <<<"$stamp_job" | grep -cxF "            stamp: default" || true)" 1
done
same "text check: the canary reads the signals of every default stamp, after its image is built" \
  "$(grep -oE 'docker build --secret|if: matrix.stamp == .default.$|canary-telemetry.sh probe .*' <<<"$stamp_job" | paste -sd'|' -)" \
  "docker build --secret|if: matrix.stamp == 'default'|canary-telemetry.sh probe \${{ matrix.app }}"
same "text check: the canary's stamp job fetches every script it runs" \
  "$(comm -23 <(grep -oE 'repo/scripts/[A-Za-z0-9.-]+' <<<"$stamp_job" | sed 's|^repo/||' | sort -u) <(sed -nE 's|^ +(scripts/[A-Za-z0-9.-]+)$|\1|p' <<<"$stamp_job" | sort -u))" ""

echo "--- Build packs once, checks in parallel and proves once, and its lanes match Renovate's"
build_jobs="$(awk '/^jobs:$/ { inside = 1; next } inside && /^  [A-Za-z0-9_-]+:$/ { sub(/:$/, "", $1); print $1 }' "$workflow/build.yml" | paste -sd' ' -)"
same "text check: build.yml's jobs are the pack, the checks beside each other and the proof" "$build_jobs" \
  "pack advisories applications release-flow observability discord analysers template-tests proof"
advisories_job="$(job_block build.yml advisories)"
text_check "the advisory check runs on the schedule alone and waits for no job, so a proven tree is checked too" \
  has_all "$advisories_job" "    if: github.event_name == 'schedule'" "scripts/check-advisories.sh templates/WebApi templates/DiscordBot samples/Todo"
same "text check: none of its steps can be skipped or fail unseen" "$(grep -E '^        if:|continue-on-error' <<<"$advisories_job" || true)" ""
same "text check: the workers check their stamps for advisories on the schedule alone, so no release waits on one" \
  "$(job_block build.yml template-tests | grep -B1 'run: .*scripts/check-advisories.sh' | head -1)" "        if: \${{ !cancelled() && steps.template-tests.outcome != 'skipped' && github.event_name == 'schedule' }}"
same "text check: no other step of build.yml checks a graph for advisories" "$(grep -cE '^ +run: [./]*scripts/check-advisories.sh ' "$workflow/build.yml")" 2
same "text check: and no job waits for it, since the proof job refuses a skipped one" "$(grep -cE '^    needs:.*advisories' "$workflow/build.yml")$(grep -c '^    needs:' <<<"$advisories_job" || true)" "00"
same "text check: only the pack job packs for the checks beside it, and the advisory check for itself" \
  "$(grep -c 'scripts/pack.sh' "$workflow/build.yml") $(grep -c 'scripts/pack.sh' <<<"$(job_block build.yml pack)") $(grep -c 'scripts/pack.sh' <<<"$advisories_job")" "2 1 1"
same "text check: the pack job looks for the proof before it packs" \
  "$(grep -oE 'scripts/proof.sh find|scripts/pack.sh' <<<"$(job_block build.yml pack)" | paste -sd' ' -)" "scripts/proof.sh find scripts/pack.sh"
same "text check: every step of the pack job after the lookup runs only when the tree is unproven" \
  "$(job_block build.yml pack | awk '/^      - / { if (step != "") print step; step = $0; next } { step = step " " $0 } END { print step }' | tail -n +4 | grep -vF "if: steps.find.outputs.proven == 'false'" || true)" ""
checks="applications release-flow observability discord analysers template-tests"
for check in $checks; do
  block="$(job_block build.yml "$check")"
  text_check "$check waits for the pack alone, runs only on an unproven tree and holds its packages to the pack's digests" \
    has_all "$block" "    needs: pack" "    if: needs.pack.outputs.proven == 'false'" "uses: ./.github/actions/this-pack" "digests: \${{ needs.pack.outputs.digests }}"
done
same "text check: a job that uses packages takes them only through take-pack.sh, which checks their digests first" \
  "$(grep -oE 'actions/toolchain|actions/download-artifact|scripts/take-pack.sh' "$source_root/.github/actions/this-pack/action.yml" | paste -sd' ' -) $(grep -oE 'packed-digests.sh check|cp ' "$source_root/scripts/take-pack.sh" | paste -sd' ' -)" \
  "actions/toolchain actions/download-artifact scripts/take-pack.sh packed-digests.sh check cp "
suites=""
for check in applications release-flow observability discord analysers; do
  suites+="$(job_block build.yml "$check" | awk '/^      - / { if (step != "") print step; step = $0; next } { step = step " " $0 } END { print step }' | grep -E 'run: .*(scripts/check-|tests/scripts/|dotnet (build|format|test))')"$'\n'
done
suites="$(sed '/^$/d' <<<"$suites")"
text_check "build.yml's check jobs have at least ten steps that check, build or test" test "$(count_lines "$suites")" -ge 10
same "text check: each of them reports whatever failed before it in its job, so its if: names !cancelled()" "$(grep -vF "if: \${{ !cancelled() && " <<<"$suites" || true)" ""
same "text check: build.yml runs each suite in one job" \
  "$(grep -oE 'check-dotnet-major.sh|check-pins.sh|check-template-conditions.sh|check-stamped-ci-restores.sh|release-flow.sh|working-directory: [A-Za-z./]+' <<<"$(for check in $checks; do job_block build.yml "$check"; done)" | sed 's/^working-directory: //' | paste -sd' ' -)" \
  "check-dotnet-major.sh check-pins.sh check-template-conditions.sh check-stamped-ci-restores.sh templates/WebApi templates/DiscordBot samples/Todo release-flow.sh tests/BdeDev.Observability.Tests tests/BdeDev.Discord.Tests tests/BdeDev.Build.Analyzers.Tests tests/BdeDev.Ownership.Tests tests/BdeDev.Api.Tests tests/BdeDev.Templates.Tests tests/BdeDev.Templates.Tests"
same "text check: the job that tests the sample builds its image from the same pack, whatever failed before it" \
  "$(job_block build.yml applications | grep -B1 -F "run: docker build --build-context repository=. -f samples/Todo/src/Todo.Api/Dockerfile samples/Todo" | grep -cF "if: \${{ !cancelled() && steps.pack.outcome == 'success' }}" || true)" 1
text_check "build.yml resolves the commit once, in the pack job, which hands it over" \
  has_all "$(job_block build.yml pack)" "ref: \${{ inputs.ref }}" "commit: \${{ steps.find.outputs.commit }}" "commit=\$(git rev-parse HEAD)"
same "text check: every job that checks the pack, and the proof job, check out that commit and never the ref it came from" \
  "$(grep -cF "ref: \${{ inputs.ref }}" "$workflow/build.yml") $(grep -cF "ref: \${{ needs.pack.outputs.commit }}" "$workflow/build.yml") $(grep -c 'uses: actions/checkout@' "$workflow/build.yml") $(grep -c 'uses: actions/checkout@' <<<"$advisories_job")" "1 7 9 1"
workers_job="$(job_block build.yml template-tests)"
text_check "one red worker stops no other, and each runs the share shards.sh gives it" \
  has_all "$workers_job" "fail-fast: false" "WORKERS: \${{ strategy.job-total }}" "shards.sh assign TestResults/cases.txt \"\$WORKER\" \"\$WORKERS\" > TestResults/assigned.txt" "BDEDEV_TEMPLATE_TESTS_CASES: \${{ github.workspace }}/tests/BdeDev.Templates.Tests/TestResults/assigned.txt"
patch_branch="$(jq -r '(if .separateMinorPatch then "patch-" else "" end) + (.packageRules[] | select(.matchUpdateTypes == ["patch"]) | .groupName | ascii_downcase | gsub("[^a-z0-9]+"; "-"))' "$source_root/renovate.json")"
layer_rule="$(grep -E '^      LAYER: ' "$workflow/build.yml")"
text_check "build.yml runs the full layer for the branch Renovate gives renovate.json's patch group" \
  has_all "$layer_rule" "github.head_ref == 'renovate/$patch_branch'"
text_check "build.yml runs the full layer on the schedule, for a caller that asks and for the label full-layer" \
  has_all "$layer_rule" "github.event_name == 'schedule'" "inputs.full_layer" "contains(github.event.pull_request.labels.*.name, 'full-layer')"
proof_job="$(job_block build.yml proof)"
text_check "the proof job waits for the pack and every job that checks it" grep -qxF "    needs: [pack $checks]" <<<"$(sed '/needs:/s/, / /g' <<<"$proof_job")"
same "text check: the proof job puts the reports together, checks every job passed, then records" \
  "$(grep -oE 'shards.sh merge|select\(.value.result != "success"\)|proof.sh record|path: proof-output/' <<<"$proof_job" | paste -sd' ' -)" \
  "shards.sh merge select(.value.result != \"success\") proof.sh record path: proof-output/"
same "text check: no step of the proof job has a condition, so a red one stops the proof" "$(grep -E '^        if:|continue-on-error' <<<"$proof_job" || true)" ""
same "text check: no other job records or uploads a proof" "$(grep -cE 'scripts/proof.sh record|path: proof-output/' "$workflow/build.yml")" 2
text_check "build.yml's scheduled lookup takes only a proof younger than a day" \
  grep -qF "[[ \"\$GITHUB_EVENT_NAME\" != schedule ]] || age=(--younger-than-days 1)" "$workflow/build.yml"

msbuild_version_env="$(awk '
  match($0, /^ */) { indent = RLENGTH }
  /^ *env: *$/ { in_env = 1; env_indent = indent; next }
  in_env && indent <= env_indent && $0 !~ /^ *$/ { in_env = 0 }
  in_env && tolower($0) ~ /^ *(version|packageversion|versionprefix|versionsuffix|assemblyversion|fileversion|informationalversion|bdedevversion):/ { print FILENAME ":" FNR ":" $0 }
' "$source_root"/.github/workflows/*.yml "$source_root"/.github/actions/*/action.yml)"
same "text check: no workflow sets an environment variable MSBuild reads as a version property, so a candidate's assemblies equal its release's" "$msbuild_version_env" ""

if ((failures > 0)); then
  echo "release-flow: $failures check(s) failed" >&2
  exit 1
fi
echo "release-flow: every check passed"
