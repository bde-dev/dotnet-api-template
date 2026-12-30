#!/usr/bin/env bash
# Checks the agent files of one stamped project against the symbols it was cut with.
#
#   scripts/check-agent-files.sh <dir> [--database=<value> --auth=<value> --cache=<value> --messaging=<value>]
#   scripts/check-agent-files.sh probe --database=none --auth=jwt --cache=hybrid --messaging=none
#
# Fails, naming each problem, when a file is missing, a markdown conditional survived
# stamping, a backticked relative path does not resolve, a symbol's terms appear on a
# stamp without that symbol (or are absent from one with it), the files restate a rule
# the build enforces, or the stamp carries a comment-review skill.
set -euo pipefail

dir="$1"
shift
database=none; auth=none; cache=none; messaging=none
if [[ $# -gt 0 ]]; then
  given="$(printf '%s\n' "${@%%=*}" | sort | paste -sd' ' -)"
  [[ "$given" == "--auth --cache --database --messaging" ]] || { echo "FAIL give every symbol of the stamp, --database, --auth, --cache and --messaging, or none for a template that has none; got: $*" >&2; exit 2; }
  for symbol in "$@"; do declare "${symbol:2}"; done
fi
cd "$dir"

discord=false; grep -q '"BdeDev.Discord"' Directory.Packages.props && discord=true
skills=(.claude/skills/add-*/SKILL.md)
[[ ${#skills[@]} -eq 1 && -f "${skills[0]}" ]] || { echo "FAIL expected exactly one add-a-handler skill in $dir" >&2; exit 1; }
skill="${skills[0]}"

postgres=false; [[ "$database" == postgres || "$messaging" == wolverine ]] && postgres=true
jwt=false;      [[ "$auth" == jwt ]] && jwt=true
caching=false;  [[ "$cache" != none ]] && caching=true
wolverine=false; [[ "$messaging" == wolverine ]] && wolverine=true

fail=0
problem() { echo "FAIL $*" >&2; fail=1; }

files=(AGENTS.md CLAUDE.md "$skill")
for f in "${files[@]}"; do [[ -f "$f" ]] || problem "missing $f"; done
[[ ! -e .claude/skills/comment-review ]] || problem "the stamp carries a comment-review skill, which the build rules replace"
[[ $fail -eq 0 ]] || exit 1

[[ "$(head -1 CLAUDE.md)" == "@AGENTS.md" ]] || problem "CLAUDE.md does not open with @AGENTS.md"
grep -qF "$skill" CLAUDE.md || problem "CLAUDE.md does not list $skill"
! grep -q "comment-review" CLAUDE.md || problem "CLAUDE.md lists a comment-review skill"

if grep -rn '<!--#' --include='*.md' AGENTS.md CLAUDE.md .claude; then
  problem "template conditionals survived in the markdown above"
fi

# Backticked relative paths outside fenced blocks: a token with a slash or a file
# extension, no spaces or placeholders. Each resolves from the stamp root or from
# the directory of the file that quotes it.
for doc in "${files[@]}"; do
  base="$(dirname "$doc")"
  if ! unfenced="$(awk '/^[[:space:]]*```/ { fenced = !fenced; next } !fenced' "$doc")"; then
    problem "$doc cannot be read"
    continue
  fi
  status=0
  tokens="$(grep -oE '`[^` ]+`' <<<"$unfenced" | tr -d '`' |
    grep -E '^[A-Za-z0-9_.][A-Za-z0-9_./-]*$' |
    grep -E '/|[A-Za-z0-9_-]\.(cs|md|json|sh|txt|slnx|csproj|props|yaml|config|http)$' |
    sort -u)" || status=$?
  if ((status > 1)); then
    problem "the quoted paths of $doc cannot be read"
    continue
  fi
  while IFS= read -r token; do
    [[ -n "$token" ]] || continue
    path="${token%/}"
    [[ -e "$path" || -e "$base/$path" ]] || problem "$doc quotes \`$token\`, which does not exist"
  done <<<"$tokens"
done

# Each symbol's terms appear exactly on the stamps cut with it.
terms() {
  local on="$1" pattern="$2" count
  count="$(cat "${files[@]}" | grep -ciE "$pattern" || true)"
  if [[ "$on" == true && "$count" -eq 0 ]]; then problem "no /$pattern/ on a stamp with its symbol"; fi
  if [[ "$on" == false && "$count" -gt 0 ]]; then
    grep -niE "$pattern" "${files[@]}" >&2 || true
    problem "/$pattern/ on a stamp without its symbol"
  fi
}
terms "$postgres" 'Idempotency|FluentMigrator'
terms "$jwt" 'CurrentUser|owner'
terms "$caching" 'HybridCache'
terms "$wolverine" 'Wolverine|Contracts'
terms "$discord" 'Discord'

if grep -niE 'csharp_|dotnet_style|dotnet_diagnostic|IDE0|CA1|MA0|file-scoped|use var|primary constructor|collection expression' "${files[@]}"; then
  problem "the agent files restate a build-enforced rule (above)"
fi
grep -q 'dotnet format --verify-no-changes' AGENTS.md || problem "AGENTS.md does not name dotnet format --verify-no-changes"

[[ $fail -eq 0 ]] && echo "agent files OK: database=$database auth=$auth cache=$cache messaging=$messaging"
exit $fail
