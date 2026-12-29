#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
root="$(cd "$(dirname "$0")/.." && pwd)"

(($#)) || set -- "$root"/templates/*/

stands_in_one_pair_of_parentheses() {
  local expression="$1" depth=0 i
  [[ "$expression" == "("*")" ]] || return 1
  for ((i = 0; i < ${#expression}; i++)); do
    case "${expression:i:1}" in
      "(") depth=$((depth + 1)) ;;
      ")") depth=$((depth - 1)) ;;
    esac
    ((depth > 0 || i == ${#expression} - 1)) || return 1
  done
  ((depth == 0))
}

conditions=0
misread=0
for template in "$@"; do
  template="${template%/}"
  [[ -f "$template/.template.config/template.json" ]] || {
    echo "check-template-conditions: $template holds no .template.config/template.json" >&2
    exit 1
  }
  lines="$(grep -rnIE --exclude-dir=bin --exclude-dir=obj '#(if|elif|elseif)([[:space:]]+[A-Za-z_(!]|[(!])' "$template")" || [[ $? -eq 1 ]] || {
    echo "check-template-conditions: $template cannot be read" >&2
    exit 1
  }
  while IFS=: read -r file line text; do
    [[ -n "$file" ]] || continue
    conditions=$((conditions + 1))
    [[ "$text" =~ \#(if|elif|elseif)(.*)$ ]]
    directive="${BASH_REMATCH[1]}"
    expression="$(sed -E 's/-->.*$//; s/^[[:space:]]+//; s/[[:space:]]+$//' <<<"${BASH_REMATCH[2]}")"
    [[ "$expression" == *[!A-Za-z0-9_]* ]] || continue
    if [[ "$file" == *.cs ]]; then
      echo "${file#"$root"/}:$line: '#$directive $expression' is more than one symbol, which the template engine misreads bare and the build refuses in parentheses; use #if … #else, or a computed symbol in template.json" >&2
    elif ! stands_in_one_pair_of_parentheses "$expression"; then
      echo "${file#"$root"/}:$line: the template engine can misread '#$directive $expression'; write '#$directive ($expression)'" >&2
    else
      continue
    fi
    misread=$((misread + 1))
  done <<<"$lines"
done

if ((misread)); then
  echo "check-template-conditions: FAILED, $misread condition(s) in a form the template engine misreads or the build refuses" >&2
  exit 1
fi
echo "check-template-conditions: OK, $conditions condition(s) in $# template(s)"
