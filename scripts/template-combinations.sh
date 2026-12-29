#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

fail() {
  echo "template-combinations: $1" >&2
  exit 1
}

[[ $# -eq 1 ]] || {
  echo "usage: scripts/template-combinations.sh <template dir>" >&2
  exit 2
}
template="${1%/}"
definition="$template/.template.config/template.json"
[[ -f "$definition" ]] || fail "$template holds no .template.config/template.json"

select_symbols() {
  jq -r "(.symbols // {}) | to_entries[] | select($1) | .key" "$definition"
}
choices="$(select_symbols '.value.type == "parameter" and .value.datatype == "choice"')" || fail "$definition cannot be read"
parameters="$(select_symbols '.value.type == "parameter"')" || fail "$definition cannot be read"
computed="$(select_symbols '.value.type == "computed"')" || fail "$definition cannot be read"
[[ -n "$choices" ]] || fail "$definition has no choice symbol, so it has no combinations to list"

identifiers() {
  sed -E 's/"[^"]*"//g' <<<"$1" | grep -oE '[A-Za-z_][A-Za-z0-9_]*' || [[ $? -eq 1 ]]
}

only_listed() {
  grep -xF -f <(printf '%s\n' "$2") <<<"$1" | sort -u || [[ $? -eq 1 ]]
}

translated=""
translate() {
  local name="$1" expression="$2" known="$3" unread tokens token
  unread="$(sed -E 's/"[^"]*"|==|!=|&&|\|\||[()]|[A-Za-z_][A-Za-z0-9_]*//g; s/[[:space:]]//g' <<<"$expression")"
  [[ -z "$unread" ]] || fail "$definition computes $name as '$expression', and '$unread' in it cannot be read"
  tokens="$(grep -oE '"[^"]*"|==|!=|&&|\|\||[()]|[A-Za-z_][A-Za-z0-9_]*' <<<"$expression")" || fail "$definition computes $name from nothing"
  translated=""
  while IFS= read -r token; do
    case "$token" in
      '&&') translated+=" and" ;;
      '||') translated+=" or" ;;
      '"'* | '==' | '!=' | '(' | ')' | true | false) translated+=" $token" ;;
      *)
        grep -qxF -- "$token" <<<"$known" || fail "$definition computes $name from $token, which no symbol before it defines"
        translated+=" .[\"$token\"]"
        ;;
    esac
  done <<<"$tokens"
}

evaluate="."
known="$parameters"
read_by_computed=""
while IFS= read -r name; do
  [[ -n "$name" ]] || continue
  expression="$(jq -r --arg name "$name" '.symbols[$name].value' "$definition")"
  translate "$name" "$expression" "$known"
  evaluate+=" | .[\"$name\"] = ($translated)"
  known+=$'\n'"$name"
  read_by_computed+="$(identifiers "$expression")"$'\n'
done <<<"$computed"

conditions="$(jq -r '[.. | objects | .condition? // empty | strings][]' "$definition")" || fail "the conditions of $definition cannot be read"
lines="$(grep -rhE --exclude-dir=bin --exclude-dir=obj --exclude-dir=.template.config '#(if|elif|elseif)[[:space:]]*[(!A-Za-z_]' "$template")" || [[ $? -eq 1 ]] || fail "the conditions in $template cannot be read"
lines="$(sed -E 's/^.*#(if|elif|elseif)//; s/-->.*$//' <<<"$lines")"
read_directly="$(only_listed "$(identifiers "$conditions"$'\n'"$lines")" "$choices")"
unread_choices="$(grep -vxF -f <(printf '%s\n' "$read_by_computed" | sed '/^$/d') <<<"$choices" || [[ $? -eq 1 ]])"

as_array() {
  jq -Rnc '[inputs | select(. != "")]' <<<"$1"
}

combinations="$(jq -r \
  --argjson choices "$(as_array "$choices")" \
  --argjson computed "$(as_array "$computed")" \
  --argjson direct "$(as_array "$read_directly"$'\n'"$unread_choices")" "
  .symbols as \$symbols
  | (\$symbols | with_entries(select(.value.type == \"parameter\"))
      | map_values(if .datatype == \"bool\" then (.defaultValue | tostring) == \"true\" else .defaultValue end)) as \$defaults
  | [reduce \$choices[] as \$choice ([{}]; [.[] as \$picked | \$symbols[\$choice].choices[].choice as \$value | \$picked + {(\$choice): \$value}]) | .[]
      | . as \$picked
      | (\$defaults + \$picked | $evaluate) as \$all
      | {
          stamps: [(\$computed[] | \$all[.]), (\$direct[] | \$picked[.])],
          named: ([\$choices[] | select(\$picked[.] != \$defaults[.])] | length),
          args: (\"[\" + ([\$choices[] | \"\\\"--\\(.)=\\(\$picked[.])\\\"\"] | join(\", \")) + \"]\")
        }]
  | group_by(.stamps)[]
  | (map(.named) | max) as \$most
  | map(select(.named == \$most))
  | if length == 1 then .[0].args else error(\"these stamp the same project and none says so more plainly: \" + (map(.args) | join(\" \"))) end
" "$definition")" || fail "the combinations of $definition cannot be worked out"
sort <<<"$combinations"
