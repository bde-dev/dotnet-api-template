#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

renovate_email="${RENOVATE_AUTHOR_EMAIL:-bot@renovateapp.com}"
lookup_attempts="${LOOKUP_ATTEMPTS:-6}"
lookup_wait="${LOOKUP_WAIT:-10}"
evidence_attempts="${EVIDENCE_ATTEMPTS:-6}"
evidence_wait="${EVIDENCE_WAIT:-20}"
release_tags='v[0-9]*.[0-9]*.[0-9]*'
non_shipping=(
  ".devcontainer/**"
  ".github/**"
  .gitignore
  README.md
  SECURITY.md
  THIRD-PARTY-NOTICES.md
  "artifacts/**"
  dotnet-templates.slnx
  mise.lock
  mise.toml
  renovate.json
  "samples/**"
  "tests/**"
  "scripts/check-*.sh"
  "scripts/canary-*.sh"
  scripts/auto-release.sh
  scripts/evidence.sh
  scripts/feed.sh
  scripts/NuspecRead.proj
  scripts/packed-digests.sh
  scripts/PinScan.proj
  scripts/PinsRead.proj
  scripts/proof.sh
  scripts/publish.sh
  scripts/release-gate.sh
  scripts/release-version.sh
  scripts/setup
  scripts/shards.sh
  scripts/tag-still.sh
  scripts/take-pack.sh
  scripts/template-combinations.sh
  scripts/urgent-renovate.sh
)

shipping_pathspec=(.)
for path in "${non_shipping[@]}"; do
  shipping_pathspec+=(":(exclude,glob)$path")
done

usage() {
  echo "usage: scripts/auto-release.sh cut" >&2
  echo "       scripts/auto-release.sh promote <candidate tag this run cut> <commit it judged>" >&2
  echo "       scripts/auto-release.sh summary <candidate tag this run cut, or empty> <release tag it promoted, or empty>" >&2
  echo "       scripts/auto-release.sh superseded <commit> v<version>: prints the finished higher release that supersedes it, or nothing" >&2
  exit 2
}

fail() {
  echo "::error::auto-release: $1" >&2
  exit 1
}

hand_step() {
  echo "A release left half-finished is finished by hand: re-run the failed jobs of the run that started $1 while that failed attempt is still its latest and the run is under 30 days old, since GitHub allows re-runs only within 30 days; otherwise cut the next release by hand (README, Versions and releasing)"
}

unfinished() {
  fail "$1. $(hand_step "$2")"
}

decline() {
  echo "::warning::auto-release: $1"
  exit 0
}

output() {
  echo "$1" >> "${GITHUB_OUTPUT:-/dev/null}"
}

declare -A feed_versions=()
packages_scope=""
github_releases=""

read_scope() {
  local owner_type
  [[ -z "$packages_scope" ]] || return 0
  owner_type="$(gh api "repos/$GITHUB_REPOSITORY" --jq .owner.type)" || fail "could not read the owner of $GITHUB_REPOSITORY"
  case "$owner_type" in
    User) packages_scope="users/${GITHUB_REPOSITORY%%/*}" ;;
    Organization) packages_scope="orgs/${GITHUB_REPOSITORY%%/*}" ;;
    *) fail "the owner of $GITHUB_REPOSITORY is a '$owner_type', neither a user nor an organization" ;;
  esac
  github_releases="$(gh api --paginate "repos/$GITHUB_REPOSITORY/releases?per_page=100" --jq '.[].tag_name')" ||
    fail "could not list the GitHub Releases of $GITHUB_REPOSITORY"
}

strict_reads=0
reading_tag=""
read_versions_of() {
  local id="$1" versions errors attempt
  [[ -z "${feed_versions[$id]+read}" ]] || return 0
  errors="$(mktemp)"
  for ((attempt = 1; ; attempt++)); do
    if versions="$(gh api --paginate "$packages_scope/packages/nuget/$id/versions" --jq '.[].name' 2> "$errors")"; then
      break
    fi
    if ((strict_reads)); then
      if ((attempt < evidence_attempts)); then
        sleep "$evidence_wait"
        continue
      fi
      cat "$errors" >&2
      rm -f "$errors"
      fail "the state of $reading_tag, a newer release on a commit that descends from this one, could not be read: the versions of $id did not answer after $evidence_attempts attempt(s). The push stops, since a release that may be superseded is never pushed"
    fi
    if grep -q 'HTTP 404' "$errors"; then
      versions=""
      break
    fi
    cat "$errors" >&2
    rm -f "$errors"
    fail "the workflow token could not read the versions of $id on the feed ($packages_scope/packages/nuget/$id/versions); the job needs packages: read and the package must grant this repository access"
  done
  rm -f "$errors"
  feed_versions[$id]="$versions"
}

read_fresh_before_push() {
  feed_versions=()
  packages_scope=""
  github_releases=""
  strict_reads=1
  git fetch --quiet --force --tags origin || fail "could not fetch the release tags from origin, so supersession cannot be checked; the push stops"
}

newer_than() {
  [[ "$1" != "$2" && "$(printf '%s\n%s\n' "$1" "$2" | sort -V | tail -1)" == "$1" ]]
}

superseding=""
find_superseding() {
  local judged="$1" floor="$2" tags tag tag_commit
  superseding=""
  read_scope
  tags="$(normalised_tags git -c versionsort.suffix=- tag --list "$release_tags" --sort=-version:refname)" ||
    fail "could not list the release tags"
  while IFS= read -r tag; do
    [[ -n "$tag" && "$tag" != *-* ]] || continue
    newer_than "${tag#v}" "$floor" || break
    tag_commit="$(git rev-parse "$tag^{commit}")"
    git merge-base --is-ancestor "$judged" "$tag_commit" || continue
    reading_tag="$tag"
    state_of "$tag"
    [[ "$state" == released ]] || continue
    superseding="$tag"
    return 0
  done <<<"$tags"
}

decline_if_superseded() {
  find_superseding "$1" "$2"
  [[ -z "$superseding" ]] ||
    decline "the changes on $1 were released by $superseding on $(git rev-parse "$superseding^{commit}"), a later commit, which supersedes this run"
}

on_feed=0
package_total=0
count_on_feed() {
  local version="$1" commit="$2" ids id
  on_feed=0
  package_total=0
  ids="$(scripts/feed.sh ids "$commit")" || fail "could not list the packages $commit packs"
  [[ -n "$ids" ]] || fail "$commit packs no package"
  while IFS= read -r id; do
    [[ -n "$id" ]] || continue
    package_total=$((package_total + 1))
    read_versions_of "$id"
    if grep -qxF "$version" <<<"${feed_versions[$id]}"; then
      on_feed=$((on_feed + 1))
    fi
  done <<<"$ids"
}

state=""
state_of() {
  local tag="$1" commit
  commit="$(git rev-parse "$tag^{commit}")"
  count_on_feed "${tag#v}" "$commit"
  if ((on_feed == package_total)) && grep -qxF "$tag" <<<"$github_releases"; then
    state=released
  elif ((on_feed == package_total)); then
    state="$tag on $commit has all $package_total of its packages on the feed but no GitHub Release, which its run writes only after its canary passes"
  elif ((on_feed > 0)); then
    state="$tag on $commit has only $on_feed of its $package_total packages on the feed"
  else
    state="$tag on $commit published none of its $package_total packages"
  fi
}

normalised_tags() {
  local listing tag
  listing="$("$@")" || fail "could not list the release tags"
  while IFS= read -r tag; do
    [[ -n "$tag" ]] || continue
    if scripts/release-version.sh any "${tag#v}" 2>/dev/null; then
      echo "$tag"
    else
      echo "auto-release: $tag is not a release tag in normalised form and is ignored" >&2
    fi
  done <<<"$listing"
}

merged_pull_of() {
  local pulls number
  for ((i = 1; i <= lookup_attempts; i++)); do
    pulls="$(gh api "repos/$GITHUB_REPOSITORY/commits/$1/pulls")" || return 1
    number="$(jq -r '[.[] | select(.merged_at != null and .base.ref == "main")][0].number // empty' <<<"$pulls")" || return 1
    if [[ -n "$number" ]]; then
      echo "$number"
      return 0
    fi
    if ((i < lookup_attempts)); then
      sleep "$lookup_wait"
    fi
  done
}

renovate_alone() {
  local pull commits status=0
  pull="$(gh api "repos/$GITHUB_REPOSITORY/pulls/$1")" || return 2
  jq -e --arg repo "$GITHUB_REPOSITORY" \
    '(.head.ref | startswith("renovate/")) and .head.repo.full_name == $repo' <<<"$pull" >/dev/null || status=$?
  ((status == 0)) || return $((status == 1 ? 1 : 2))
  commits="$(gh api --paginate "repos/$GITHUB_REPOSITORY/pulls/$1/commits")" || return 2
  jq -s -e --arg email "$renovate_email" \
    '[.[][]] | length > 0 and all(.commit.author.email == $email)' <<<"$commits" >/dev/null || status=$?
  ((status == 0)) || return $((status == 1 ? 1 : 2))
}

cut() {
  local judged tags last="" tag on_judged rc log sha number status major minor patch next stable rcs n highest candidate count=0
  judged="$(git rev-parse HEAD)"
  read_scope

  tags="$(normalised_tags git -c versionsort.suffix=- tag --merged "$judged" --list "$release_tags" --sort=-version:refname)" ||
    fail "could not list the release tags reachable from $judged"
  while IFS= read -r tag; do
    [[ -n "$tag" && "$tag" != *-* ]] || continue
    state_of "$tag"
    [[ "$state" == released ]] || unfinished "$state" "$tag"
    last="$tag"
    break
  done <<<"$tags"
  [[ -n "$last" ]] || decline "no release tag is reachable from $judged; release the first one by hand"

  decline_if_superseded "$judged" "${last#v}"

  on_judged="$(normalised_tags git tag --points-at "$judged" --list "$release_tags")" || fail "could not list the tags on $judged"
  while IFS= read -r rc; do
    [[ -n "$rc" && "$rc" == *-rc.* ]] || continue
    git rev-parse --verify --quiet "refs/tags/${rc%-rc.*}" >/dev/null && continue
    count_on_feed "${rc#v}" "$judged"
    ((on_feed == 0)) ||
      unfinished "$rc on $judged has $on_feed of its $package_total packages on the feed but was never promoted to ${rc%-rc.*}" "$rc"
  done <<<"$on_judged"

  log="$(git log --first-parent --format=%H "$last..$judged" -- "${shipping_pathspec[@]}")" ||
    fail "could not read the history from $last to $judged"
  [[ -n "$log" ]] || decline "nothing a consumer receives changed since $last"

  while IFS= read -r sha; do
    [[ -n "$sha" ]] || continue
    count=$((count + 1))
    number="$(merged_pull_of "$sha")" || fail "could not read the pull requests of $sha"
    [[ -n "$number" ]] || decline "$sha came from no merged pull request since $last; release it by hand"
    status=0
    renovate_alone "$number" || status=$?
    case "$status" in
      0) ;;
      1) decline "$sha (pull request #$number) is not Renovate's work alone since $last; release it by hand" ;;
      *) fail "could not read pull request #$number" ;;
    esac
  done <<<"$log"

  IFS=. read -r major minor patch <<<"${last#v}"
  next="$major.$minor.$((patch + 1))"
  stable="v$next"
  if git rev-parse --verify --quiet "refs/tags/$stable" >/dev/null; then
    state_of "$stable"
    if [[ "$state" == released ]] && ! git merge-base --is-ancestor "$stable^{commit}" "$judged"; then
      decline "the changes on $judged were released by $stable on $(git rev-parse "$stable^{commit}"), a later commit, which supersedes this run"
    fi
    [[ "$state" != released ]] || fail "$stable is released on $(git rev-parse "$stable^{commit}") yet is not the newest release reachable from $judged"
    unfinished "$state, so no candidate of $next can be cut" "$stable"
  fi

  rcs="$(normalised_tags git tag --list "$stable-rc.*")" || fail "could not list the candidates of $stable"
  highest=0
  while IFS= read -r rc; do
    [[ -n "$rc" ]] || continue
    n="${rc##*-rc.}"
    if ((n > highest)); then
      highest="$n"
    fi
  done <<<"$rcs"
  candidate="$stable-rc.$((highest + 1))"

  git tag "$candidate" "$judged"
  git push --quiet origin "refs/tags/$candidate" || fail "could not push $candidate for $judged"
  output "tag=$candidate"
  output "sha=$judged"
  echo "auto-release: cut $candidate on $judged from $count Renovate change(s) since $last"
}

promote() {
  local candidate="$1" judged="$2" stable status records run artifact record found="" attempt
  if [[ "$candidate" != v* ]] || ! scripts/release-version.sh candidate "${candidate#v}"; then
    fail "'$candidate' is not a release candidate tag"
  fi
  [[ "$(git rev-parse HEAD)" == "$judged" ]] || fail "this checkout is $(git rev-parse HEAD), not $judged, the commit this run judged"
  git rev-parse --verify --quiet "refs/tags/$candidate" >/dev/null || fail "$candidate is not a tag here"
  [[ "$(git rev-parse "$candidate^{commit}")" == "$judged" ]] ||
    fail "$candidate is on $(git rev-parse "$candidate^{commit}"), not on $judged, the commit this run judged"

  stable="${candidate%-rc.*}"
  if git rev-parse --verify --quiet "refs/tags/$stable" >/dev/null; then
    unfinished "$stable is already tagged on $(git rev-parse "$stable^{commit}"), so $candidate cannot be promoted" "$stable"
  fi

  for ((attempt = 1; attempt <= evidence_attempts; attempt++)); do
    status=0
    records="$(scripts/evidence.sh find "canary-${candidate#v}" release.yml --or-this-run)" || status=$?
    case "$status" in
      0 | 1) ;;
      *) fail "could not read the canary of $candidate" ;;
    esac
    while read -r run artifact; do
      [[ -n "$run" ]] || continue
      if [[ "$run" != "${GITHUB_RUN_ID:?auto-release: promote needs GITHUB_RUN_ID}" ]]; then
        echo "auto-release: the canary of $candidate in run $run is not from this run, which cut and published it" >&2
        continue
      fi
      status=0
      record="$(scripts/evidence.sh read "$artifact" canary.json)" || status=$?
      case "$status" in
        0) ;;
        3)
          echo "auto-release: the canary record of $candidate is listed but its download failed; listing again" >&2
          continue
          ;;
        *) fail "could not read the canary record of $candidate" ;;
      esac
      status=0
      jq -e --arg tag "$candidate" --arg version "${candidate#v}" --arg commit "$judged" --arg run "$run" \
        '.tag == $tag and .version == $version and .commit == $commit and (.run | tostring) == $run' <<<"$record" >/dev/null || status=$?
      case "$status" in
        0)
          found="$run"
          break
          ;;
        1) echo "auto-release: the canary record in run $run is not for $candidate on $judged: $(jq -c . <<<"$record")" >&2 ;;
        *) fail "the canary record in run $run is not JSON" ;;
      esac
    done <<<"$records"
    [[ -z "$found" ]] || break
    if ((attempt < evidence_attempts)); then
      echo "auto-release: no readable canary record of $candidate from this run yet; attempt $attempt of $evidence_attempts" >&2
      sleep "$evidence_wait"
    fi
  done
  [[ -n "$found" ]] || unfinished "$candidate was published in this run but no green canary record of it from this run was found after $evidence_attempts attempt(s), so it is not promoted" "$candidate"

  read_fresh_before_push
  decline_if_superseded "$judged" "${stable#v}"
  git tag "$stable" "$judged"
  git push --quiet origin "refs/tags/$stable" || fail "could not push $stable for $judged"
  output "tag=$stable"
  echo "auto-release: promoted $candidate to $stable on $judged after its canary passed in this run ($found)"
}

summary() {
  local candidate="$1" stable="$2" tag lookup status
  if [[ -z "$candidate" ]]; then
    fail "this run failed before it cut a candidate, so it published nothing; the failed job above says why"
  fi
  echo "::error::auto-release: this run cut $candidate${stable:+ and promoted it to $stable} and then failed. $(hand_step "${stable:-$candidate}")"
  for tag in "$stable" "$candidate"; do
    [[ -n "$tag" ]] || continue
    git rev-parse --verify --quiet "refs/tags/$tag" >/dev/null || continue
    status=0
    lookup="$(read_scope && state_of "$tag" && echo "$state" 2>&1)" || status=$?
    if ((status != 0)); then
      echo "::error::auto-release: the state of $tag could not be read; the hand step above still applies"
    elif [[ "$lookup" == released ]]; then
      echo "::error::auto-release: $tag is a finished release, but a later step of this run failed"
    else
      echo "::error::auto-release: $lookup"
    fi
  done
  exit 1
}

superseded_command() {
  local judged="$1" tag="$2"
  if [[ "$tag" != v* ]] || ! scripts/release-version.sh any "${tag#v}"; then
    fail "'$tag' is not a release tag"
  fi
  read_fresh_before_push
  find_superseding "$judged" "${tag#v}"
  [[ -z "$superseding" ]] || echo "$superseding"
}

case "${1:-}" in
  cut)
    [[ $# -eq 1 ]] || usage
    cut
    ;;
  summary)
    [[ $# -eq 3 ]] || usage
    summary "$2" "$3"
    ;;
  superseded)
    [[ $# -eq 3 ]] || usage
    superseded_command "$2" "$3"
    ;;
  promote)
    [[ $# -eq 3 ]] || usage
    promote "$2" "$3"
    ;;
  *) usage ;;
esac
