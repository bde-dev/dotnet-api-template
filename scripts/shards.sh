#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

usage() {
  echo "usage: scripts/shards.sh assign <cases file> <worker> <workers>" >&2
  echo "       scripts/shards.sh merge <folder of template-tests-<worker> reports> <workers> <out-dir>" >&2
  exit 2
}

fail() {
  echo "shards: $1" >&2
  exit 1
}

whole_number() {
  [[ "$1" =~ ^[1-9][0-9]*$ ]] || fail "'$1' is not a count of workers"
}

listed_cases() {
  sed -nE 's/^[[:space:]]+(.*[^[:space:]])[[:space:]]*$/\1/p' "$1" | sort
}

assigned() {
  local cases
  cases="$(listed_cases "$1")"
  [[ -n "$cases" ]] || fail "$1 lists no test case, so there is nothing to share out"
  awk -v worker="$2" -v workers="$3" '(NR - 1) % workers == worker - 1' <<<"$cases"
}

results() {
  local elements
  elements="$(grep -oE '<UnitTestResult [^>]*>' "$1")" || [[ $? -eq 1 ]] || fail "could not read $1"
  awk '
    $0 == "" { next }
    {
      element = $0
      sub(/ *\/?>$/, " />", element)
      name = ""
      outcome = ""
      if (match($0, / testName="[^"]*"/)) name = substr($0, RSTART + 11, RLENGTH - 12)
      if (match($0, / outcome="[^"]*"/)) outcome = substr($0, RSTART + 10, RLENGTH - 11)
      gsub(/&quot;/, "\"", name)
      gsub(/&lt;/, "<", name)
      gsub(/&gt;/, ">", name)
      gsub(/&apos;/, "\047", name)
      gsub(/&amp;/, "\\&", name)
      print outcome "\t" name "\t" element
    }
  ' <<<"$elements"
}

merge() {
  local reports="$1" workers="$2" out="$3" worker dir file listing mine ran strangers kept="" expected found
  local read_mine='BEGIN { count = split(ENVIRON["MINE"], names, "\n"); for (i = 1; i <= count; i++) mine[names[i]] = 1 }'
  [[ -d "$reports" ]] || fail "$reports is not a folder"
  expected="$(for ((worker = 1; worker <= workers; worker++)); do echo "template-tests-$worker"; done | sort)"
  found="$(find "$reports" -mindepth 1 -maxdepth 1 -printf '%f\n' | sort)"
  [[ "$found" == "$expected" ]] || fail "$workers worker(s) ran and $reports holds the reports of: $(paste -sd' ' - <<<"$found")"
  for ((worker = 1; worker <= workers; worker++)); do
    dir="$reports/template-tests-$worker"
    for file in template-tests.trx cases.txt full-layer-cases.txt; do
      [[ -f "$dir/$file" ]] || fail "worker $worker left no $file"
    done
    for file in cases.txt full-layer-cases.txt; do
      listing="$(listed_cases "$dir/$file")"
      [[ "$listing" == "$(listed_cases "$reports/template-tests-1/$file")" ]] || fail "worker $worker and worker 1 list different cases in $file"
    done
    mine="$(assigned "$dir/cases.txt" "$worker" "$workers")"
    ran="$(results "$dir/template-tests.trx")"
    strangers="$(MINE="$mine" awk -F'\t' "$read_mine"' $1 != "" && $1 != "NotExecuted" && !($2 in mine) { print $2 }' <<<"$ran")"
    [[ -z "$strangers" ]] || fail "worker $worker ran cases that are another worker's: $(paste -sd';' - <<<"$strangers")"
    kept+="$(MINE="$mine" awk -F'\t' "$read_mine"' $2 in mine { print "    " $3 }' <<<"$ran")"$'\n'
  done
  mkdir -p "$out"
  cp "$reports/template-tests-1/cases.txt" "$reports/template-tests-1/full-layer-cases.txt" "$out/"
  {
    echo '<?xml version="1.0" encoding="utf-8"?>'
    echo '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
    echo '  <Results>'
    sed '/^$/d' <<<"$kept"
    echo '  </Results>'
    echo '</TestRun>'
  } > "$out/template-tests.trx"
  echo "shards: $(grep -c '<UnitTestResult ' "$out/template-tests.trx") cases from $workers worker(s) are in $out/template-tests.trx" >&2
}

case "${1:-}" in
  assign)
    [[ $# -eq 4 ]] || usage
    whole_number "$3"
    whole_number "$4"
    (($3 <= $4)) || fail "there is no worker $3 of $4"
    assigned "$2" "$3" "$4"
    ;;
  merge)
    [[ $# -eq 4 ]] || usage
    whole_number "$3"
    merge "$2" "$3" "$4"
    ;;
  *) usage ;;
esac
