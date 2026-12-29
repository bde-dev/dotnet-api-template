#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export LC_ALL=C

evidence_attempts="${EVIDENCE_ATTEMPTS:-6}"
evidence_wait="${EVIDENCE_WAIT:-20}"
build_theory=EverySupportedCombinationRestoresAndBuildsCleanFromThisPack
stamped_ci_theory=EveryCombinationPassesItsOwnStampedCi

usage() {
  echo "usage: scripts/proof.sh record <report dir> <default|full> <out-dir>" >&2
  echo "       scripts/proof.sh find <default|full> [tree] [--or-this-run] [--younger-than-days <n>]" >&2
  exit 2
}

fail() {
  echo "proof: $1" >&2
  exit 1
}

layer_ok() {
  [[ "$1" == default || "$1" == full ]] || fail "the layer '$1' is neither default nor full"
}

listed_cases() {
  sed -nE 's/^[[:space:]]+(.*[^[:space:]])[[:space:]]*$/\1/p' "$1" | sort
}

case_lines() {
  local elements element name outcome
  elements="$(grep -oE '<UnitTestResult [^>]*>' "$1")" || [[ $? -eq 1 ]] || fail "could not read $1"
  while IFS= read -r element; do
    [[ -n "$element" ]] || continue
    name="$(sed -nE 's/.* testName="([^"]*)".*/\1/p' <<<"$element")"
    outcome="$(sed -nE 's/.* outcome="([^"]*)".*/\1/p' <<<"$element")"
    printf '%s\t%s\n' "$outcome" "$(sed -e 's/&quot;/"/g' -e 's/&lt;/</g' -e 's/&gt;/>/g' -e "s/&apos;/'/g" -e 's/&amp;/\&/g' <<<"$name")"
  done <<<"$elements"
}

count() {
  sed '/^$/d' <<<"$1" | wc -l
}

only_in_first() {
  local first second status=0
  first="$(mktemp)"
  second="$(mktemp)"
  sed '/^$/d' <<<"$1" > "$first"
  sed '/^$/d' <<<"$2" > "$second"
  comm -23 "$first" "$second" || status=$?
  rm -f "$first" "$second"
  return "$status"
}

expected_combinations() {
  local theory="$1" template combinations line
  shopt -s nullglob
  local templates=(templates/*/)
  shopt -u nullglob
  ((${#templates[@]} > 0)) || fail "templates/ holds no template, so there is no combination to prove"
  for template in "${templates[@]}"; do
    combinations="$(scripts/template-combinations.sh "$template")" || fail "the combinations of $template cannot be told, so nothing can be held to them"
    while IFS= read -r line; do
      echo "BdeDev.Templates.Tests.$(basename "$template")ExecutionTests.$theory(args: $line)"
    done <<<"$combinations"
  done
}

hold_to_every_combination() {
  local theory="$1" results="$2" expected passed missing extra
  expected="$(expected_combinations "$theory")" || exit 1
  expected="$(sort <<<"$expected")"
  passed="$(awk -F'\t' -v theory=".$theory(" '$1 == "Passed" && index($2, theory) { print $2 }' <<<"$results" | sort)"
  missing="$(only_in_first "$expected" "$passed")"
  [[ -z "$missing" ]] || fail "$(count "$missing") of the $(count "$expected") combinations template.json produces did not pass $theory: $(paste -sd';' - <<<"$missing")"
  extra="$(only_in_first "$passed" "$expected")"
  [[ -z "$extra" ]] || fail "$theory passed for combinations template.json does not produce: $(paste -sd';' - <<<"$extra")"
}

record() {
  local dir="$1" layer="$2" out="$3"
  local trx="$dir/template-tests.trx" defined_file="$dir/cases.txt" full_file="$dir/full-layer-cases.txt"
  local defined full_only results ran duplicates missing extra unpassed skipped_names stray total passed skipped combinations tree
  layer_ok "$layer"
  for file in "$trx" "$defined_file" "$full_file"; do
    [[ -f "$file" ]] || fail "no $file, so nothing was proven"
  done

  defined="$(listed_cases "$defined_file")"
  full_only="$(listed_cases "$full_file")"
  (($(count "$defined") > 0)) || fail "$defined_file lists no test case, so the tree's test project defines nothing to prove"
  stray="$(only_in_first "$full_only" "$defined")"
  [[ -z "$stray" ]] || fail "$full_file lists cases the test project does not define: $(paste -sd';' - <<<"$stray")"

  results="$(case_lines "$trx")"
  total="$(count "$results")"
  ((total > 0)) || fail "the report at $trx holds no test case, so it proves nothing"
  ran="$(cut -f2 <<<"$results" | sort)"
  duplicates="$(uniq -d <<<"$ran")"
  [[ -z "$duplicates" ]] || fail "the report names these cases more than once: $(paste -sd';' - <<<"$duplicates")"
  missing="$(only_in_first "$defined" "$ran")"
  [[ -z "$missing" ]] || fail "$(count "$missing") of the $(count "$defined") cases this tree's test project defines are not in the report: $(paste -sd';' - <<<"$missing")"
  extra="$(only_in_first "$ran" "$defined")"
  [[ -z "$extra" ]] || fail "the report holds cases this tree's test project does not define: $(paste -sd';' - <<<"$extra")"

  unpassed="$(awk -F'\t' '$1 != "Passed" && $1 != "NotExecuted" { print $2 }' <<<"$results")"
  [[ -z "$unpassed" ]] || fail "$(count "$unpassed") of $total cases neither passed nor were skipped: $(paste -sd';' - <<<"$unpassed")"
  skipped_names="$(awk -F'\t' '$1 == "NotExecuted" { print $2 }' <<<"$results" | sort)"
  skipped="$(count "$skipped_names")"
  if [[ "$layer" == full ]]; then
    ((skipped == 0)) || fail "a full-layer run skipped $skipped of $total cases"
  else
    stray="$(only_in_first "$skipped_names" "$full_only")"
    [[ -z "$stray" ]] || fail "a default-layer run may skip only the cases marked full-layer-only, and it skipped these: $(paste -sd';' - <<<"$stray")"
    stray="$(only_in_first "$full_only" "$skipped_names")"
    [[ -z "$stray" ]] || fail "a default-layer run skips every case marked full-layer-only, and it ran these: $(paste -sd';' - <<<"$stray")"
  fi
  passed=$((total - skipped))
  hold_to_every_combination "$build_theory" "$results"
  [[ "$layer" != full ]] || hold_to_every_combination "$stamped_ci_theory" "$results"
  combinations="$(count "$(expected_combinations "$build_theory")")"

  tree="$(git rev-parse 'HEAD^{tree}')"
  mkdir -p "$out"
  jq -n \
    --arg tree "$tree" \
    --arg commit "$(git rev-parse HEAD)" \
    --arg layer "$layer" \
    --arg run "${GITHUB_RUN_ID:-}" \
    --argjson cases "$total" \
    --argjson passed "$passed" \
    --argjson skipped "$skipped" \
    --argjson combinations "$combinations" \
    '{tree: $tree, commit: $commit, layer: $layer, run: $run, cases: $cases, passed: $passed, skipped: $skipped, combinations: $combinations}' \
    > "$out/proof.json"
  echo "proof: $layer layer of tree $tree, $passed of $total defined cases passed, $skipped skipped, $combinations combinations built" >&2
  echo "proof-$tree-$layer"
}

find_proof() {
  local layer="$1" tree="$2" this_run="$3" days="$4" name status records run artifact content
  layer_ok "$layer"
  [[ -n "$tree" ]] || tree="$(git rev-parse 'HEAD^{tree}')"
  local names=("proof-$tree-full")
  [[ "$layer" == full ]] || names+=("proof-$tree-default")
  local attempt retry find_args
  for name in "${names[@]}"; do
    find_args=("$name" build.yml)
    [[ -z "$this_run" ]] || find_args+=(--or-this-run)
    [[ -z "$days" ]] || find_args+=(--younger-than-days "$days")
    for ((attempt = 1; attempt <= evidence_attempts; attempt++)); do
      status=0
      records="$(scripts/evidence.sh find "${find_args[@]}")" || status=$?
      case "$status" in
        0) ;;
        1) break ;;
        *) exit 2 ;;
      esac
      retry=0
      while read -r run artifact; do
        [[ -n "$run" ]] || continue
        status=0
        content="$(scripts/evidence.sh read "$artifact" proof.json)" || status=$?
        case "$status" in
          0) ;;
          3)
            retry=1
            continue
            ;;
          *) exit 2 ;;
        esac
        status=0
        jq -e --arg tree "$tree" --arg layer "${name##*-}" '.tree == $tree and .layer == $layer' <<<"$content" >/dev/null || status=$?
        case "$status" in
          0)
            echo "proof: tree $tree is proven by $name from run $run" >&2
            return 0
            ;;
          1) echo "proof: $name from run $run records another tree or layer" >&2 ;;
          *)
            echo "proof: $name from run $run is not JSON" >&2
            exit 2
            ;;
        esac
      done <<<"$records"
      ((retry)) || break
      if ((attempt == evidence_attempts)); then
        echo "proof: $name is listed but its download kept failing after $evidence_attempts attempt(s)" >&2
        exit 2
      fi
      echo "proof: $name is listed but its download failed; listing again, attempt $attempt of $evidence_attempts" >&2
      sleep "$evidence_wait"
    done
  done
  echo "proof: tree $tree has no $layer-layer proof${days:+ younger than $days day(s)}" >&2
  return 1
}

case "${1:-}" in
  record)
    [[ $# -eq 4 ]] || usage
    record "$2" "$3" "$4"
    ;;
  find)
    [[ $# -ge 2 ]] || usage
    layer="$2"
    tree=""
    this_run=""
    days=""
    shift 2
    while (($#)); do
      case "$1" in
        --or-this-run)
          this_run=yes
          shift
          ;;
        --younger-than-days)
          [[ "${2:-}" =~ ^[1-9][0-9]*$ ]] || usage
          days="$2"
          shift 2
          ;;
        -*) usage ;;
        *)
          [[ -z "$tree" ]] || usage
          tree="$1"
          shift
          ;;
      esac
    done
    find_proof "$layer" "$tree" "$this_run" "$days"
    ;;
  *) usage ;;
esac
