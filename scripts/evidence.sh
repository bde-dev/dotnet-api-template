#!/usr/bin/env bash
set -euo pipefail

usage() {
  echo "usage: scripts/evidence.sh find <artifact-name> <workflow-file> [--or-this-run] [--younger-than-days <n>]" >&2
  echo "       scripts/evidence.sh read <artifact-id> <file-in-artifact>" >&2
  echo "exit: 0 found, 1 none, 2 an error to stop on, 3 a listed artifact whose download failed and may be listed again" >&2
  exit 2
}

error() {
  echo "evidence: $1" >&2
  exit 2
}

repo="${GITHUB_REPOSITORY:?evidence: GITHUB_REPOSITORY names no repository}"
name_form='^[A-Za-z0-9][A-Za-z0-9._-]*$'

find_records() {
  local name="$1" workflow=".github/workflows/$2" this_run="$3" days="$4"
  local pages pairs run artifact meta status found=0
  [[ "$name" =~ $name_form ]] || error "'$name' is not an artifact name"

  pages="$(gh api --paginate "repos/$repo/actions/artifacts?name=$name&per_page=100")" ||
    error "could not list the artifacts named $name"
  pairs="$(jq -r -s --arg name "$name" --arg days "$days" '[.[].artifacts[]] | .[] | select(.name == $name and (.expired | not)) | select($days == "" or now - (.created_at | fromdateiso8601) < ($days | tonumber) * 86400) | "\(.workflow_run.id) \(.id)"' <<<"$pages")" ||
    error "the list of artifacts named $name is not the shape the artifacts API returns"

  while read -r run artifact; do
    [[ -n "$run" ]] || continue
    meta="$(gh api "repos/$repo/actions/runs/$run")" || error "could not read run $run, which uploaded $name"
    status=0
    jq -e --arg path "$workflow" --arg called "$repo/$workflow@" --arg this "$this_run" '
        .head_repository.id == .repository.id
        and (.path == $path or any(.referenced_workflows[]?; .path | startswith($called)))
        and ((.status == "completed" and .conclusion == "success") or ($this != "" and (.id | tostring) == $this))' <<<"$meta" >/dev/null || status=$?
    case "$status" in
      0)
        echo "$run $artifact"
        found=1
        ;;
      1) echo "evidence: run $run uploaded $name but is not a successful run of this repository's $workflow" >&2 ;;
      *) error "run $run is not the shape the runs API returns" ;;
    esac
  done <<<"$pairs"

  ((found)) || exit 1
}

read_record() {
  local artifact="$1" file="$2" zip
  [[ "$artifact" =~ ^[0-9]+$ ]] || error "'$artifact' is not an artifact id"
  zip="$(mktemp)"
  if ! gh api "repos/$repo/actions/artifacts/$artifact/zip" > "$zip" 2> "$zip.err"; then
    cat "$zip.err" >&2
    if grep -qE 'HTTP 40[13]' "$zip.err"; then
      rm -f "$zip" "$zip.err"
      error "the token may not download artifact $artifact"
    fi
    rm -f "$zip" "$zip.err"
    echo "evidence: artifact $artifact is listed but its download failed" >&2
    exit 3
  fi
  rm -f "$zip.err"
  unzip -p "$zip" "$file" || { rm -f "$zip"; error "artifact $artifact holds no $file"; }
  rm -f "$zip"
}

case "${1:-}" in
  find)
    [[ $# -ge 3 ]] || usage
    name="$2"
    workflow_file="$3"
    this_run=""
    days=""
    shift 3
    while (($#)); do
      case "$1" in
        --or-this-run)
          this_run="${GITHUB_RUN_ID:?evidence: --or-this-run needs GITHUB_RUN_ID}"
          shift
          ;;
        --younger-than-days)
          [[ "${2:-}" =~ ^[1-9][0-9]*$ ]] || usage
          days="$2"
          shift 2
          ;;
        *) usage ;;
      esac
    done
    find_records "$name" "$workflow_file" "$this_run" "$days"
    ;;
  read)
    [[ $# -eq 3 ]] || usage
    read_record "$2" "$3"
    ;;
  *) usage ;;
esac
