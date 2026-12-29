#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
central="$root/Directory.Packages.props"
stamp_check="templates/WebApi/scripts/check-pins.sh"
exceptions="templates/WebApi/.config/pin-exceptions.tsv"
lockstep_groups=("xunit.v3 xunit.v3.extensibility.core")
contracts_package="BdeDev.Messaging.Contracts"
contracts_excluded='^(microsoft\.entityframeworkcore|npgsql|serilog|opentelemetry)'
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

problems=()
problem() { problems+=("FAIL $*"); }
broken() {
  echo "check-pins: $1, so the pins cannot be checked" >&2
  exit 1
}

relative() { echo "${1#"$root"/}"; }

tracked() { git ls-files --cached --others --exclude-standard -- "$@"; }

evaluate() {
  dotnet msbuild "$1" -nologo \
    -getProperty:ManagePackageVersionsCentrally -getProperty:DirectoryPackagesPropsPath -getProperty:IsPackable \
    -getItem:PackageVersion -getItem:PackageReference -getItem:GlobalPackageReference -getItem:PackageDownload -getItem:ProjectReference
}

pins_of() {
  jq -r '(.Items.PackageVersion // [])[] | [.Identity, (.Version // "")] | @tsv' <<<"$1"
}

declare -A evaluated=()
listing="$(tracked '*.csproj')" || broken "could not list the tracked projects"
listing="$(grep -v -e '^templates/' -e '^samples/' <<<"$listing")" || [[ $? -eq 1 ]] || broken "could not filter the tracked projects"
repo_projects=()
[[ -z "$listing" ]] || mapfile -t repo_projects <<<"$listing"
for project in "${repo_projects[@]}"; do
  json="$(evaluate "$project")" || broken "$project does not evaluate"
  evaluated["$project"]="$json"
  [[ "$(jq -r '.Properties.ManagePackageVersionsCentrally' <<<"$json")" == true ]] ||
    problem "$project does not manage its package versions centrally"
  source="$(jq -r '.Properties.DirectoryPackagesPropsPath' <<<"$json")" || broken "$project names no pin file"
  [[ "$source" == "$central" ]] || problem "$project reads its pins from $(relative "$source"), not Directory.Packages.props"
  rows="$(jq -r --arg central "$central" '(.Items.PackageVersion // [])[] | select(.DefiningProjectFullPath != $central) | [.Identity, .DefiningProjectFullPath] | @tsv' <<<"$json")" ||
    broken "the pins of $project cannot be read"
  while IFS=$'\t' read -r id file; do
    [[ -n "$id" ]] || continue
    problem "$(relative "$file") pins $id: every third-party version lives in Directory.Packages.props"
  done <<<"$rows"
  rows="$(jq -r '.Items | to_entries[] | select(.key != "PackageVersion" and .key != "ProjectReference") | .key as $kind | .value[] | select((.IsImplicitlyDefined // "" | ascii_downcase) != "true") | select((.Version // "") != "" or (.VersionOverride // "") != "") | [$kind, .Identity, ((.Version // "") + (.VersionOverride // "")), .DefiningProjectFullPath] | @tsv' <<<"$json")" ||
    broken "the references of $project cannot be read"
  while IFS=$'\t' read -r kind id version file; do
    [[ -n "$kind" ]] || continue
    problem "$(relative "$file") gives $kind $id the version $version: a reference takes its version from Directory.Packages.props"
  done <<<"$rows"
  if [[ "$project" == packages/* && "$(jq -r '.Properties.IsPackable' <<<"$json")" != false ]]; then
    rows="$(jq -r '(.Items.PackageReference // [])[] | select((.IsImplicitlyDefined // "" | ascii_downcase) != "true") | select(.Identity | startswith("BdeDev.") | not) | select((.PrivateAssets // "" | ascii_downcase) != "none") | [.Identity, (.PrivateAssets // "default")] | @tsv' <<<"$json")" ||
      broken "the package references of $project cannot be read"
    while IFS=$'\t' read -r id assets; do
      [[ -n "$id" ]] || continue
      problem "$project references $id with PrivateAssets '$assets': an opinion package passes every third-party dependency on whole, PrivateAssets=\"none\""
    done <<<"$rows"
  fi
done

central_json="${evaluated[BdeDev.Templates.csproj]}"
rows="$(jq -r '[(.Items.PackageVersion // [])[].Identity | ascii_downcase] | group_by(.) | map(select(length > 1)[0])[]' <<<"$central_json")" ||
  broken "the central pins cannot be read"
while read -r id; do
  [[ -n "$id" ]] || continue
  problem "Directory.Packages.props pins $id more than once"
done <<<"$rows"

declare -A central_version=()
rows="$(pins_of "$central_json")" || broken "the central pins cannot be read"
while IFS=$'\t' read -r id version; do
  [[ -n "$id" ]] || continue
  central_version["${id,,}"]="$version"
done <<<"$rows"

for group in "${lockstep_groups[@]}"; do
  read -r -a members <<<"$group"
  versions="$(for member in "${members[@]}"; do echo "${central_version[${member,,}]:-missing}"; done | sort -u)"
  (( $(wc -l <<<"$versions") == 1 )) ||
    problem "Directory.Packages.props pins ${members[*]} at different versions ($(paste -sd' ' <<<"$versions")); they release together"
  jq -e --args '[.packageRules[]? | select(.groupName != null) | (.matchPackageNames // [])] | any(.[]; . as $names | all($ARGS.positional[]; . as $member | $names | any(.[]; . == $member)))' "${members[@]}" <"$root/renovate.json" >/dev/null ||
    problem "renovate.json has no rule with a groupName naming ${members[*]}; they release together, so Renovate must move them in one pull request"
done

listing="$(tracked '*.csproj' '*.props' '*.targets')" || broken "could not list the tracked MSBuild files"
awk -v root="$root/" '{ print root $0 }' <<<"$listing" > "$work/scan"
findings="$(dotnet msbuild scripts/PinScan.proj -nologo -t:Scan -p:ScanList="$work/scan" -getItem:Finding)" || broken "scripts/PinScan.proj did not run"
rows="$(jq -r '(.Items.Finding // [])[].Identity' <<<"$findings")" || broken "scripts/PinScan.proj returned no findings list"
while IFS='|' read -r kind file id; do
  [[ -n "$kind" ]] || continue
  file="$(relative "$file")"
  case "$kind" in
    update)
      problem "$file updates package item $id: a pin is an Include in a Directory.Packages.props" ;;
    reference)
      problem "$file gives reference $id a version: a reference takes its version from Directory.Packages.props" ;;
    pin)
      [[ "$file" == Directory.Packages.props || "$file" =~ ^(templates|samples)/[^/]+/Directory\.Packages\.props$ ]] ||
        problem "$file pins $id: every third-party version lives in Directory.Packages.props" ;;
    indirect)
      [[ "$id" == BdeDev.* && ("$file" == Directory.Packages.props || "$file" =~ ^(templates|samples)/[^/]+/Directory\.Packages\.props$) ]] ||
        problem "$file pins $id through a property or an element: a pin names its version literally, in one place" ;;
    underived)
      problem "$file pins $id at a version of its own: every BdeDev.* pin reads \$(BdeDevVersion), which scripts/pack.sh derives from the release tag" ;;
    defined)
      problem "$file defines $id: no tracked file names the BdeDev.* version; scripts/pack.sh derives it from the release tag and writes it to artifacts/version.props" ;;
    versioned)
      [[ "$file" =~ ^(templates|samples)/ ]] ||
        problem "$file sets $id: every package here takes \$(BdeDevVersion), which scripts/pack.sh derives from the release tag" ;;
  esac
done <<<"$rows"

listing="$(tracked '*.cs')" || broken "could not list the tracked C# files"
hits=""
if [[ -n "$listing" ]]; then
  mapfile -t sources <<<"$listing"
  status=0
  hits="$(grep -HnE '(PackageReference|PackageVersion)[^>]*(Include|Update)=\\?"[^"\\]+\\?"[^>]*Version(Override)?=\\?"[^"\\$\{]' "${sources[@]}")" || status=$?
  ((status <= 1)) || broken "could not search the C# files for written versions"
fi
while IFS= read -r hit; do
  [[ -n "$hit" ]] || continue
  problem "$hit: a test writes a package version; read it from Directory.Packages.props"
done <<<"$hits"

declare -A listed=()
while IFS=$'\t' read -r id _ || [[ -n "${id:-}" ]]; do
  if [[ -n "$id" ]]; then
    listed["${id,,}"]=1
  fi
done < "$exceptions"

declare -A listed_versions=() listed_used=()
for id in "${!listed[@]}"; do
  if [[ -n "${central_version[$id]:-}" ]]; then
    listed_versions["$id"]+="${central_version[$id]} Directory.Packages.props"$'\n'
  fi
done

for dir in templates/*/ samples/*/; do
  dir="${dir%/}"
  if ! output="$(bash "$stamp_check" "$dir" 2>&1)"; then
    while IFS= read -r line; do
      if [[ "$line" == FAIL* ]]; then
        problems+=("FAIL $dir/${line#FAIL }")
      fi
    done <<<"$output"
    problem "$dir fails the stamp's own pin check"
  fi
  for copy in scripts/check-pins.sh .config/pin-exceptions.tsv; do
    cmp -s "templates/WebApi/$copy" "$dir/$copy" || problem "$dir/$copy differs from templates/WebApi/$copy"
  done
  listing="$(find "$dir" \( -name bin -o -name obj \) -prune -o -name '*.csproj' -print)" || broken "could not list the projects of $dir"
  stamp_project="$(sort <<<"$listing" | head -1)"
  [[ -n "$stamp_project" ]] || broken "$dir holds no project"
  json="$(evaluate "$stamp_project")" || broken "$stamp_project does not evaluate"
  rows="$(pins_of "$json")" || broken "the pins of $stamp_project cannot be read"
  while IFS=$'\t' read -r id version; do
    [[ -n "$id" ]] || continue
    [[ -n "${listed[${id,,}]+listed}" ]] || continue
    listed_versions["${id,,}"]+="$version $dir/Directory.Packages.props"$'\n'
    listed_used["${id,,}"]=1
  done <<<"$rows"
  listing="$(find "$dir/src" -name '*.Contracts.csproj' -not -path '*/obj/*' -not -path '*/bin/*')" || broken "could not list the Contracts projects of $dir"
  listing="$(sort <<<"$listing")"
  while IFS= read -r contracts; do
    [[ -n "$contracts" ]] || continue
    json="$(evaluate "$contracts")" || broken "$contracts does not evaluate"
    rows="$(jq -r --arg allowed "$contracts_package" '(.Items.PackageReference // [])[].Identity | select(. != $allowed and . != "BdeDev.Build")' <<<"$json")" ||
      broken "the references of $contracts cannot be read"
    while read -r id; do
      [[ -n "$id" ]] || continue
      problem "$contracts references $id: a Contracts project references $contracts_package and nothing else"
    done <<<"$rows"
    rows="$(jq -r '(.Items.ProjectReference // [])[].Identity' <<<"$json")" || broken "the project references of $contracts cannot be read"
    while read -r id; do
      [[ -n "$id" ]] || continue
      problem "$contracts references the project $id: a Contracts project references no other project"
    done <<<"$rows"
  done <<<"$listing"
done

for id in "${!listed[@]}"; do
  [[ -n "${listed_used[$id]+used}" ]] || problem "$exceptions lists $id, which no stamp or sample pins"
  if [[ -n "${listed_versions[$id]:-}" ]] && (( $(awk 'NF { print $1 }' <<<"${listed_versions[$id]}" | sort -u | wc -l) > 1 )); then
    problem "$id is pinned at more than one version: $(awk 'NF { printf "%s in %s; ", $1, $2 }' <<<"${listed_versions[$id]}")"
  fi
done

listing="$(tracked '*dotnet-tools.json')" || broken "could not list the tracked tool manifests"
while IFS= read -r manifest; do
  [[ -n "$manifest" ]] || continue
  problem "$manifest is a local tool manifest: the repository, its stamps and its sample carry none"
done <<<"$listing"

declare -A carried=()
restore_carried() {
  local package="$1"
  [[ -z "${carried[$package]+restored}" ]] || return 0
  if dotnet restore "packages/$package/$package.csproj" -nologo -v quiet > "$work/restore-$package.log" 2>&1; then
    carried["$package"]="$(jq -r '.libraries | to_entries[] | select(.value.type == "package") | .key | split("/")[0] | ascii_downcase' "packages/$package/obj/project.assets.json" | sort -u)"
  else
    problem "packages/$package does not restore, so what it carries is unknown: $(tail -3 "$work/restore-$package.log" | tr '\n' ' ')"
    carried["$package"]=""
  fi
}

for twin in packages/BdeDev.Testing.*/; do
  name="$(basename "$twin")"
  project="packages/$name/$name.csproj"
  json="${evaluated[$project]}"
  rows="$(jq -r '(.Items.ProjectReference // [])[].Identity | split("/") | last | split("\\") | last | sub("\\.csproj$"; "")' <<<"$json")" ||
    broken "the project references of $project cannot be read"
  references=()
  [[ -z "$rows" ]] || mapfile -t references <<<"$rows"
  printf '%s\n' "${references[@]}" | grep -q -x 'BdeDev.Testing' || problem "$project does not reference BdeDev.Testing"
  printf '%s\n' "${references[@]}" | grep -v -x -e 'BdeDev.Testing' -e 'BdeDev\.Testing\..*' | grep -q . || problem "$project references no base opinion package"
  inherited=""
  for reference in "${references[@]}"; do
    [[ -n "$reference" ]] || continue
    restore_carried "$reference"
    inherited+="${carried[$reference]}"$'\n'
  done
  rows="$(jq -r '(.Items.PackageReference // [])[].Identity | select(startswith("BdeDev.") | not)' <<<"$json")" ||
    broken "the package references of $project cannot be read"
  while read -r id; do
    [[ -n "$id" ]] || continue
    if grep -q -x -F "${id,,}" <<<"$inherited"; then
      problem "$project references $id, which a base it references already carries"
    fi
  done <<<"$rows"
done

restore_carried "$contracts_package"
rows="$(grep -E "$contracts_excluded" <<<"${carried[$contracts_package]}")" || [[ $? -eq 1 ]] || broken "could not search what $contracts_package carries"
while read -r id; do
  [[ -n "$id" ]] || continue
  problem "packages/$contracts_package carries $id: a Contracts project must not take EF Core, Npgsql, Serilog or OpenTelemetry"
done <<<"$rows"

if (( ${#problems[@]} )); then
  printf '%s\n' "${problems[@]}" | sort -u >&2
  echo "check-pins: FAILED" >&2
  exit 1
fi
echo "check-pins: OK, ${#repo_projects[@]} repository projects pin through Directory.Packages.props ($(pins_of "$central_json" | wc -l) pins), the stamp and the sample pin only BdeDev.* and ${#listed[@]} listed exceptions, every BdeDev.* pin reads \$(BdeDevVersion) and no tracked file sets a version, $(find packages -maxdepth 1 -name 'BdeDev.Testing.*' | wc -l) testing twins repeat nothing their bases carry, $contracts_package carries no EF Core, Npgsql, Serilog or OpenTelemetry"
