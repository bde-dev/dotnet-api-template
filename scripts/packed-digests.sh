#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

usage() {
  echo "usage: scripts/packed-digests.sh write <dir>" >&2
  echo "       scripts/packed-digests.sh check <dir> <digests that write printed>" >&2
  exit 2
}

fail() {
  echo "packed-digests: $1" >&2
  exit 1
}

digests() {
  local listing odd files entries sums manifest file sum
  [[ -d "$1" ]] || fail "$1 is not a folder"
  listing="$(cd "$1" && find . -mindepth 1 -printf '%y %P\n' | sort)" || fail "could not list $1"
  entries="$(cd "$1" && find . -mindepth 1 -printf x | wc -c)" || fail "could not count what $1 holds"
  ((entries > 0)) || fail "$1 is empty"
  odd="$(grep -vE '^f [A-Za-z0-9][A-Za-z0-9._-]*\.nupkg$' <<<"$listing")" || [[ $? -eq 1 ]] || fail "could not read the names in $1"
  [[ -z "$odd" ]] || fail "$1 holds something other than a plain file named for a package: $(paste -sd';' - <<<"$odd")"
  files="$(cut -c3- <<<"$listing")"
  sums=""
  while IFS= read -r file; do
    sum="$(sha256sum < "$1/$file")" || fail "could not read $1/$file"
    sums+="${sum%% *} $file"$'\n'
  done <<<"$files"
  manifest="$(jq -Rnc '[inputs | select(. != "") | capture("^(?<value>[0-9a-f]{64}) (?<key>.+)$")] | from_entries' <<<"$sums")" || fail "could not write the digests of $1"
  [[ "$(jq length <<<"$manifest")" == "$entries" ]] || fail "$1 holds $entries entries and only $(jq length <<<"$manifest") have a digest"
  echo "$manifest"
}

case "${1:-}" in
  write)
    [[ $# -eq 2 ]] || usage
    digests "$2"
    ;;
  check)
    [[ $# -eq 3 ]] || usage
    jq -e 'type == "object" and length > 0' <<<"$3" >/dev/null 2>&1 || fail "no digests were handed over, so $2 cannot be held to what was packed"
    found="$(digests "$2")"
    differences="$(jq -rn --argjson packed "$3" --argjson found "$found" '
      ($packed + $found | keys[]) as $file
      | if ($found | has($file) | not) then "\($file) was packed and is missing"
        elif ($packed | has($file) | not) then "\($file) was never packed"
        elif $packed[$file] != $found[$file] then "\($file) is not the file that was packed"
        else empty end')" || fail "the digests handed over cannot be compared"
    [[ -z "$differences" ]] || fail "$2 is not what was packed: $(paste -sd';' - <<<"$differences")"
    echo "packed-digests: $2 holds exactly the $(jq length <<<"$found") files that were packed, byte for byte"
    ;;
  *) usage ;;
esac
