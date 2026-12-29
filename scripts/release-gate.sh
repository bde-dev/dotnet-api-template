#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

fail() {
  echo "release-gate: $1" >&2
  exit 1
}

[[ $# -eq 1 ]] || {
  echo "usage: scripts/release-gate.sh v<version>" >&2
  exit 2
}
tag="$1"

evidence_attempts="${EVIDENCE_ATTEMPTS:-6}"
evidence_wait="${EVIDENCE_WAIT:-20}"

canary_of() {
  local rc="$1" head="$2" status records run artifact record attempt retry
  for ((attempt = 1; attempt <= evidence_attempts; attempt++)); do
    status=0
    records="$(scripts/evidence.sh find "canary-${rc#v}" release.yml --or-this-run)" || status=$?
    case "$status" in
      0) ;;
      1) return 1 ;;
      *) return 2 ;;
    esac
    retry=0
    while read -r run artifact; do
      [[ -n "$run" ]] || continue
      status=0
      record="$(scripts/evidence.sh read "$artifact" canary.json)" || status=$?
      case "$status" in
        0) ;;
        3)
          retry=1
          continue
          ;;
        *) return 2 ;;
      esac
      status=0
      jq -e --arg tag "$rc" --arg version "${rc#v}" --arg commit "$head" --arg run "$run" \
        '.tag == $tag and .version == $version and .commit == $commit and (.run | tostring) == $run' <<<"$record" >/dev/null || status=$?
      case "$status" in
        0)
          echo "$run"
          return 0
          ;;
        1) echo "release-gate: the canary record in run $run is not for $rc on $head: $(jq -c . <<<"$record")" >&2 ;;
        *)
          echo "release-gate: the canary record in run $run is not JSON" >&2
          return 2
          ;;
      esac
    done <<<"$records"
    ((retry)) || return 1
    if ((attempt < evidence_attempts)); then
      echo "release-gate: a canary record of $rc is listed but its download failed; listing again, attempt $attempt of $evidence_attempts" >&2
      sleep "$evidence_wait"
    fi
  done
  echo "release-gate: a canary record of $rc is listed but its download kept failing after $evidence_attempts attempt(s)" >&2
  return 2
}

[[ "$tag" == v* ]] || fail "'$tag' is not a release tag v<version>"
scripts/release-version.sh any "${tag#v}" ||
  fail "$tag is not a release tag; a release is v<major>.<minor>.<patch> and a release candidate v<major>.<minor>.<patch>-rc.<n>"
version="$(scripts/version.sh "$tag")"
[[ "$version" == "${tag#v}" ]] || fail "$tag derived the version '$version'"

head="$(git rev-parse HEAD)"
git rev-parse --verify --quiet refs/remotes/origin/main >/dev/null ||
  fail "this clone has no origin/main to check $tag against; fetch it (fetch-depth: 0 in Actions)"
git merge-base --is-ancestor "$head" refs/remotes/origin/main ||
  fail "$tag is on $head, which is not a commit of main; a release is cut only from main"

candidate=""
if [[ "$version" != *-* ]]; then
  superseding="$(scripts/auto-release.sh superseded "$head" "$tag")" ||
    fail "could not tell whether a finished higher release supersedes $tag"
  [[ -z "$superseding" ]] ||
    fail "$tag is superseded by $superseding on $(git rev-parse "$superseding^{commit}"), a finished release on a commit that descends from $head, so $tag is not published"
  tags="$(git -c versionsort.suffix=- tag --points-at "$head" --list "v$version-rc.*" --sort=-version:refname)" ||
    fail "could not list the tags on $head"
  checked=0
  while IFS= read -r rc; do
    [[ -n "$rc" ]] || continue
    scripts/release-version.sh candidate "${rc#v}" 2>/dev/null || continue
    checked=$((checked + 1))
    status=0
    run="$(canary_of "$rc" "$head")" || status=$?
    case "$status" in
      0)
        candidate="$rc"
        echo "release-gate: $rc on $head passed its canary in run $run, the run that published it" >&2
        break
        ;;
      1) ;;
      *) exit "$status" ;;
    esac
  done <<<"$tags"
  [[ -n "$candidate" ]] ||
    fail "$tag publishes only after a release candidate v$version-rc.<n> on the same commit ($head) has a green canary from the Release run that published it; found $checked candidate(s) and none with a green canary"
fi

status=0
scripts/proof.sh find full --or-this-run || status=$?
case "$status" in
  0) proven=true ;;
  1) proven=false ;;
  *) exit "$status" ;;
esac

echo "version=$version"
echo "sha=$head"
echo "candidate=$candidate"
echo "proven=$proven"
