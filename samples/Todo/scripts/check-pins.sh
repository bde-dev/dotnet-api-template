#!/usr/bin/env bash
set -euo pipefail

root="$(cd "${1:-$(dirname "$0")/..}" && pwd)"
cd "$root"
central="$root/Directory.Packages.props"
exceptions=".config/pin-exceptions.tsv"

problems=()
relative() { echo "${1#"$root"/}"; }
problem() { problems+=("FAIL $*"); }
broken() {
  echo "check-pins: $1, so the pins cannot be checked" >&2
  exit 1
}

declare -A listed=()
if [[ -f "$exceptions" ]]; then
  while IFS=$'\t' read -r id reason || [[ -n "${id:-}" ]]; do
    [[ -n "$id" ]] || continue
    [[ -n "${reason:-}" ]] || problem "$exceptions: $id carries no reason"
    listed["${id,,}"]=1
  done < "$exceptions"
fi

allowed() {
  local id="${1,,}"
  [[ "$id" == bdedev.* || -n "${listed[$id]+listed}" ]]
}

found="$(find . \( -name bin -o -name obj -o -name .git \) -prune -o -name '*.csproj' -print)" || broken "could not list the projects"
found="$(sort <<<"$found")"
projects=()
[[ -z "$found" ]] || mapfile -t projects <<<"$found"
for project in "${projects[@]}"; do
  for configuration in Debug Release; do
    evaluated="$(dotnet msbuild "$project" -p:Configuration="$configuration" -getProperty:ManagePackageVersionsCentrally -getProperty:DirectoryPackagesPropsPath -getItem:PackageVersion -getItem:PackageReference -getItem:GlobalPackageReference -getItem:PackageDownload)" ||
      broken "$project does not evaluate in $configuration"
    [[ "$(jq -r '.Properties.ManagePackageVersionsCentrally' <<<"$evaluated")" == true ]] ||
      problem "$project does not manage its package versions centrally"
    [[ "$(jq -r '.Properties.DirectoryPackagesPropsPath' <<<"$evaluated")" == "$central" ]] ||
      problem "$project reads its pins from $(jq -r '.Properties.DirectoryPackagesPropsPath' <<<"$evaluated"), not Directory.Packages.props"
    rows="$(jq -r '(.Items.PackageVersion // [])[] | [.Identity, (.Version // ""), .DefiningProjectFullPath] | @tsv' <<<"$evaluated")" ||
      broken "the pins of $project cannot be read"
    while IFS=$'\t' read -r id version file; do
      [[ -n "$id" ]] || continue
      [[ "$file" == "$central" ]] || problem "$(relative "$file") pins $id $version: every pin lives in Directory.Packages.props"
      allowed "$id" || problem "$(relative "$file") pins $id $version: this service pins only BdeDev.* packages and the entries in $exceptions"
    done <<<"$rows"
    rows="$(jq -r '[(.Items.PackageVersion // [])[].Identity | ascii_downcase] | group_by(.) | map(select(length > 1)[0])[]' <<<"$evaluated")" ||
      broken "the pins of $project cannot be read"
    while read -r id; do
      [[ -n "$id" ]] || continue
      problem "Directory.Packages.props pins $id more than once"
    done <<<"$rows"
    rows="$(jq -r '(.Items | to_entries[] | select(.key != "PackageVersion") | .key as $kind | .value[] | select((.IsImplicitlyDefined // "" | ascii_downcase) != "true") | select((.Version // "") != "" or (.VersionOverride // "") != "") | [$kind, .Identity, ((.Version // "") + (.VersionOverride // "")), .DefiningProjectFullPath]) | @tsv' <<<"$evaluated")" ||
      broken "the references of $project cannot be read"
    while IFS=$'\t' read -r kind id version file; do
      [[ -n "$kind" ]] || continue
      problem "$(relative "$file") gives $kind $id the version $version: a reference takes its version from Directory.Packages.props"
    done <<<"$rows"
  done
done

found="$(find . \( -name bin -o -name obj -o -name .git \) -prune -o -name dotnet-tools.json -print)" || broken "could not list the tool manifests"
found="$(sort <<<"$found")"
manifests=()
[[ -z "$found" ]] || mapfile -t manifests <<<"$found"
for manifest in "${manifests[@]}"; do
  rows="$(jq -r '(.tools // {}) | to_entries[] | [.key, .value.version] | @tsv' "$manifest")" || broken "${manifest#./} cannot be read"
  while IFS=$'\t' read -r id version; do
    [[ -n "$id" ]] || continue
    allowed "$id" || problem "${manifest#./} pins tool $id $version: this service pins only the tools in $exceptions"
  done <<<"$rows"
done

if (( ${#problems[@]} )); then
  printf '%s\n' "${problems[@]}" | sort -u >&2
  echo "check-pins: FAILED" >&2
  exit 1
fi
echo "check-pins: OK, ${#projects[@]} projects pin only BdeDev.* packages and the entries in $exceptions"
