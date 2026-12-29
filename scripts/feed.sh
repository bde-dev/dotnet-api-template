#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export LC_ALL=C

owner="${GITHUB_REPOSITORY_OWNER:-}"
download="${FEED_DOWNLOAD:-https://nuget.pkg.github.com/$owner/download}"
source_url="${FEED_SOURCE:-https://nuget.pkg.github.com/$owner/index.json}"
attempts="${FEED_ATTEMPTS:-6}"
wait_seconds="${FEED_WAIT:-20}"

usage() {
  cat >&2 <<'EOF'
usage: scripts/feed.sh ids [commit]
       scripts/feed.sh describe <package.nupkg>
       scripts/feed.sh check-set <dir of .nupkg> <version>
       scripts/feed.sh fetch <id> <version> <out.nupkg>
       scripts/feed.sh compare <from.nupkg> <to.nupkg> <from-version> <to-version>
       scripts/feed.sh push <dir of .nupkg>
       scripts/feed.sh verify <dir of .nupkg>
EOF
  exit 2
}

fail() {
  echo "feed: $1" >&2
  exit 1
}

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

ids() {
  local commit="${1:-HEAD}" paths path content id
  paths="$(git ls-tree -r --name-only "$commit" -- packages BdeDev.Templates.csproj)" || fail "could not list the projects of $commit"
  while IFS= read -r path; do
    [[ "$path" =~ ^packages/[^/]+/[^/]+\.csproj$ || "$path" == BdeDev.Templates.csproj ]] || continue
    content="$(git show "$commit:$path")" || fail "could not read $path at $commit"
    id="$(sed -nE 's|.*<PackageId>([^<]+)</PackageId>.*|\1|p' <<<"$content" | head -1)"
    [[ -n "$id" ]] || id="$(basename "$path" .csproj)"
    echo "$id"
  done <<<"$paths" | sort -u
}

nuspec_fields() {
  local list="$work/nuspecs.$RANDOM" json
  printf '%s\n' "$@" > "$list"
  json="$(dotnet msbuild scripts/NuspecRead.proj -nologo -t:Read -p:NuspecList="$list" -getItem:Field)" ||
    fail "could not read the nuspecs as XML: $*"
  jq -r '(.Items.Field // [])[].Identity
    | capture("^(?<file>[^|]*)\\|(?<kind>[^|]*)\\|(?<value>(.|\\n)*)$")
    | .value |= gsub(" xmlns=\"[^\"]*\""; "")
    | if .kind == "metadata" then .value |= (capture("^(?<start><[^>]*>)").start) else . end
    | [.file, .kind, .value]
    | @tsv' <<<"$json" || fail "MSBuild returned no fields for $*"
}

field() {
  awk -F'\t' -v file="$2" -v kind="$3" '$1 == file && $2 == kind { print $3 }' <<<"$1"
}

hold_to_plain_files() {
  local package="$1" listing entries odd paths twice
  listing="$(unzip -Z -s "$package")" || fail "$package is not a package"
  entries="$(sed -nE '2s/.*number of entries: ([0-9]+)$/\1/p' <<<"$listing")"
  [[ "$entries" =~ ^[1-9][0-9]*$ ]] || fail "$package does not say how many entries it holds"
  listing="$(sed '1,2d;$d' <<<"$listing")"
  odd="$(grep -v '^-' <<<"$listing")" || [[ $? -eq 1 ]] || fail "the entries of $package cannot be read"
  [[ -z "$odd" ]] || fail "$package holds an entry that is not a plain file: $(paste -sd';' - <<<"$odd")"
  paths="$(unzip -Z1 "$package" | perl -pe 's/%([0-9A-Fa-f]{2})/chr hex $1/ge')" || fail "the paths of $package cannot be read"
  [[ "$(wc -l <<<"$listing") $(wc -l <<<"$paths")" == "$entries $entries" ]] || fail "$package holds $entries entries and they cannot be read one to a line"
  odd="$(grep -E '\\|^/|/$|//|(^|/)\.\.?(/|$)' <<<"$paths")" || [[ $? -eq 1 ]] || fail "the paths of $package cannot be read"
  [[ -z "$odd" ]] || fail "$package holds a path that is not in its plain form: $(paste -sd';' - <<<"$odd")"
  twice="$(tr '[:upper:]' '[:lower:]' <<<"$paths" | sort | uniq -d)"
  [[ -z "$twice" ]] || fail "$package holds the same path more than once: $(paste -sd';' - <<<"$twice")"
}

unpack() {
  local package="$1" into="$2" specs entries unpacked
  hold_to_plain_files "$package"
  mkdir -p "$into"
  unzip -q -o "$package" -d "$into" || fail "$package is not a package"
  entries="$(unzip -Z1 "$package" | wc -l)" || fail "the entries of $package cannot be counted"
  unpacked="$(find "$into" -type f -printf x | wc -c)" || fail "what $package unpacks to cannot be counted"
  [[ "$entries" == "$unpacked" ]] || fail "$package holds $entries entries and unpacks to $unpacked files"
  specs="$(find "$into" -maxdepth 1 -name '*.nuspec')"
  [[ "$(sed '/^$/d' <<<"$specs" | wc -l)" == 1 ]] || fail "$package holds $(sed '/^$/d' <<<"$specs" | wc -l) nuspecs at its root, not one"
  echo "$specs"
}

check_set() {
  local dir="$1" version="$2" expected found packages package spec fields file id spec_version problems=0
  scripts/release-version.sh any "$version"
  expected="$(ids HEAD)"
  [[ -n "$expected" ]] || fail "the tree checked out defines no package"
  shopt -s nullglob
  packages=("$dir"/*.nupkg)
  shopt -u nullglob
  ((${#packages[@]} > 0)) || fail "no .nupkg in $dir"
  local specs=()
  for package in "${packages[@]}"; do
    spec="$(unpack "$package" "$work/set/$(basename "$package")")"
    specs+=("$spec")
  done
  fields="$(nuspec_fields "${specs[@]}")"
  found=""
  for index in "${!packages[@]}"; do
    package="${packages[$index]}"
    file="${specs[$index]}"
    id="$(field "$fields" "$file" id)"
    spec_version="$(field "$fields" "$file" version)"
    if [[ "$spec_version" != "$version" ]]; then
      echo "feed: $(basename "$package") is $id at '$spec_version', not $version" >&2
      problems=$((problems + 1))
    fi
    if [[ "$(basename "$package")" != "$id.$version.nupkg" ]]; then
      echo "feed: $(basename "$package") is not named for $id $version" >&2
      problems=$((problems + 1))
    fi
    found+="$id"$'\n'
  done
  found="$(sed '/^$/d' <<<"$found" | sort)"
  local missing extra duplicates
  duplicates="$(uniq -d <<<"$found")"
  printf '%s\n' "$expected" > "$work/expected"
  printf '%s\n' "$found" | sort -u > "$work/found"
  missing="$(comm -23 "$work/expected" "$work/found")"
  extra="$(comm -13 "$work/expected" "$work/found")"
  [[ -z "$duplicates" ]] || { echo "feed: $dir holds more than one package for $(paste -sd' ' - <<<"$duplicates")" >&2; problems=$((problems + 1)); }
  [[ -z "$missing" ]] || { echo "feed: $dir is missing $(paste -sd' ' - <<<"$missing"), which this tree packs" >&2; problems=$((problems + 1)); }
  [[ -z "$extra" ]] || { echo "feed: $dir holds $(paste -sd' ' - <<<"$extra"), which this tree does not pack" >&2; problems=$((problems + 1)); }
  ((problems == 0)) || fail "$problems problem(s) with the packages in $dir; nothing is pushed"
  echo "feed: $dir holds exactly the $(wc -l <<<"$expected") packages this tree packs, each at $version"
}

fetch() {
  local id="$1" version="$2" out="$3" url
  url="$download/${id,,}/${version,,}/${id,,}.${version,,}.nupkg"
  for ((i = 1; i <= attempts; i++)); do
    if [[ -n "${GITHUB_TOKEN:-}" && "$url" == https://* ]]; then
      if printf 'user = "%s:%s"\n' "${owner:-token}" "$GITHUB_TOKEN" |
        curl --fail --silent --show-error --location --max-time 120 --config - --output "$out" "$url"; then
        return 0
      fi
    elif curl --fail --silent --show-error --location --max-time 120 --output "$out" "$url"; then
      return 0
    fi
    if ((i < attempts)); then
      sleep "$wait_seconds"
    fi
  done
  echo "feed: could not fetch $id $version from $download after $attempts attempt(s)" >&2
  return 1
}

compare() {
  local from="$1" to="$2" from_version="$3" to_version="$4"
  local commit from_dir="$work/compare-from.$RANDOM" to_dir="$work/compare-to.$RANDOM" from_spec to_spec fields problems=0 file
  scripts/release-version.sh any "$from_version"
  scripts/release-version.sh any "$to_version"
  commit="$(git rev-parse HEAD)"
  from_spec="$(unpack "$from" "$from_dir")" || return 1
  to_spec="$(unpack "$to" "$to_dir")" || return 1

  (cd "$from_dir" && find . -type f | sort) > "$work/from-files"
  (cd "$to_dir" && find . -type f | sort) > "$work/to-files"
  if ! diff "$work/from-files" "$work/to-files" > "$work/file-diff"; then
    echo "feed: $(basename "$to") and $(basename "$from") hold different files (< $(basename "$from"), > $(basename "$to")):" >&2
    cat "$work/file-diff" >&2
    problems=$((problems + 1))
  fi

  while IFS= read -r file; do
    [[ -n "$file" && "$file" != "./$(basename "$from_spec")" ]] || continue
    [[ -f "$to_dir/$file" ]] || continue
    case "$file" in
      ./package/services/metadata/core-properties/*.psmdcp)
        FROM="$from_version" TO="$to_version" perl -0777 -pe 's{<version>\Q$ENV{FROM}\E</version>}{<version>$ENV{TO}</version>}' "$from_dir/$file" > "$work/expected-file"
        ;;
      ./content/templates/*/Directory.Packages.props)
        FROM="$from_version" TO="$to_version" perl -0777 -pe 's{(<PackageVersion\s+Include\s*=\s*(["\x27])BdeDev\.[^"\x27]*\2\s+Version\s*=\s*(["\x27]))\Q$ENV{FROM}\E(\3)}{$1$ENV{TO}$4}g' "$from_dir/$file" > "$work/expected-file"
        ;;
      *) cp "$from_dir/$file" "$work/expected-file" ;;
    esac
    if ! cmp -s "$work/expected-file" "$to_dir/$file"; then
      echo "feed: ${file#./} differs between $(basename "$from") and $(basename "$to") by more than the package's own version" >&2
      problems=$((problems + 1))
    fi
  done < "$work/from-files"

  fields="$(nuspec_fields "$from_spec" "$to_spec")"
  [[ "$(field "$fields" "$from_spec" version)" == "$from_version" ]] || { echo "feed: $(basename "$from") is not at $from_version" >&2; problems=$((problems + 1)); }
  [[ "$(field "$fields" "$to_spec" version)" == "$to_version" ]] || { echo "feed: $(basename "$to") is not at $to_version" >&2; problems=$((problems + 1)); }
  [[ "$(field "$fields" "$from_spec" id)" == "$(field "$fields" "$to_spec" id)" ]] || { echo "feed: $(basename "$from") and $(basename "$to") are different packages" >&2; problems=$((problems + 1)); }
  for spec in "$from_spec" "$to_spec"; do
    if [[ "$(field "$fields" "$spec" commit)" != "$commit" ]]; then
      echo "feed: $(basename "$spec") names commit '$(field "$fields" "$spec" commit)', not $commit, the commit checked out" >&2
      problems=$((problems + 1))
    fi
  done
  {
    field "$fields" "$from_spec" metadata
    field "$fields" "$from_spec" element
  } | FROM="$from_version" TO="$to_version" perl -pe 's{^<version>\Q$ENV{FROM}\E</version>$}{<version>$ENV{TO}</version>}; s{(<dependency id="BdeDev\.[^"]*" version=")\Q$ENV{FROM}\E(")}{$1$ENV{TO}$2}g' > "$work/from-elements"
  {
    field "$fields" "$to_spec" metadata
    field "$fields" "$to_spec" element
  } > "$work/to-elements"
  if ! diff "$work/from-elements" "$work/to-elements" > "$work/element-diff"; then
    echo "feed: the nuspec of $(basename "$to") differs from $(basename "$from") by more than the version (< $(basename "$from"), > $(basename "$to")):" >&2
    cat "$work/element-diff" >&2
    problems=$((problems + 1))
  fi

  ((problems == 0)) || fail "$(basename "$to") is not $(basename "$from") at $to_version: $problems difference(s)"
  echo "feed: $(basename "$to") holds the same files and metadata as $(basename "$from"), but for the version"
}

package_id_and_version() {
  local spec fields
  spec="$(unpack "$1" "$work/idv.$RANDOM")" || return 1
  fields="$(nuspec_fields "$spec")"
  printf '%s %s\n' "$(field "$fields" "$spec" id)" "$(field "$fields" "$spec" version)"
}

push() {
  local dir="$1" package id version output existing
  [[ -n "${GITHUB_TOKEN:-}" ]] || fail "push needs GITHUB_TOKEN"
  shopt -s nullglob
  local packages=("$dir"/*.nupkg)
  shopt -u nullglob
  ((${#packages[@]} > 0)) || fail "no .nupkg in $dir"
  for package in "${packages[@]}"; do
    idv="$(package_id_and_version "$package")"
    read -r id version <<<"$idv"
    if output="$(dotnet nuget push "$package" --source "$source_url" --api-key "$GITHUB_TOKEN" 2>&1)"; then
      echo "feed: pushed $id $version"
      continue
    fi
    grep -qE '409|[Cc]onflict|already exists' <<<"$output" || fail "could not push $id $version: $output"
    existing="$work/existing-$id.nupkg"
    fetch "$id" "$version" "$existing" || fail "$id $version is already on the feed and could not be fetched to hold it against this one"
    (compare "$existing" "$package" "$version" "$version") || fail "$id $version is already on the feed with other contents; nothing replaces it"
    echo "feed: $id $version was already on the feed, the same as this one"
  done
}

verify() {
  local dir="$1" package id version copy
  shopt -s nullglob
  local packages=("$dir"/*.nupkg)
  shopt -u nullglob
  ((${#packages[@]} > 0)) || fail "no .nupkg in $dir"
  for package in "${packages[@]}"; do
    idv="$(package_id_and_version "$package")"
    read -r id version <<<"$idv"
    copy="$work/feed-$id.nupkg"
    fetch "$id" "$version" "$copy" || fail "$id $version is not on the feed after publish"
    (compare "$copy" "$package" "$version" "$version") || fail "$id $version on the feed is not the package published"
  done
  echo "feed: all ${#packages[@]} packages in $dir are on the feed as published"
}

case "${1:-}" in
  ids) [[ $# -le 2 ]] || usage; ids "${2:-HEAD}" ;;
  describe) [[ $# -eq 2 ]] || usage; package_id_and_version "$2" ;;
  check-set) [[ $# -eq 3 ]] || usage; check_set "$2" "$3" ;;
  fetch) [[ $# -eq 4 ]] || usage; fetch "$2" "$3" "$4" ;;
  compare) [[ $# -eq 5 ]] || usage; compare "$2" "$3" "$4" "$5" ;;
  push) [[ $# -eq 2 ]] || usage; push "$2" ;;
  verify) [[ $# -eq 2 ]] || usage; verify "$2" ;;
  *) usage ;;
esac
