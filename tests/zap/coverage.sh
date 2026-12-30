#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "zap coverage: $1" >&2
  exit 1
}

[[ $# -eq 2 ]] || {
  echo "usage: tests/zap/coverage.sh <openapi.json> <service log of the scan>" >&2
  exit 2
}
[[ -f "$1" ]] || fail "no document at $1"
[[ -f "$2" ]] || fail "no service log at $2"

operations="$(jq -r '
  def pattern: gsub("\\{[^}]+\\}"; "\u0001") | gsub("(?<c>[^A-Za-z0-9/_\u0001-])"; "\\\(.c)") | gsub("\u0001"; "[^/ ]+");
  .paths | to_entries[] | .key as $path | .value | to_entries[]
  | select(.key | IN("get", "put", "post", "delete", "options", "head", "patch", "trace"))
  | [(.key | ascii_upcase), $path, ($path | pattern), ([.value.responses // {} | keys[] | select(test("^2[0-9]{2}$"))] | join("|"))]
  | join("\t")' "$1")" || fail "$1 is not an OpenAPI document"
[[ -n "$operations" ]] || fail "$1 names no operation"

missed=""
count=0
while IFS=$'\t' read -r method path pattern answers; do
  [[ -n "$answers" ]] || fail "$method $path documents no 2xx answer, so nothing shows whether the scan reached it"
  grep -qE "HTTP $method $pattern responded ($answers)( |\$)" "$2" || missed+=", $method $path (${answers//|/ or })"
  count=$((count + 1))
done <<<"$operations"
[[ -z "$missed" ]] || fail "no request in the scan got the success answer of these operations, so they were never attacked: ${missed#, }"
echo "zap coverage: all $count operations of the document answered the scan with success"
