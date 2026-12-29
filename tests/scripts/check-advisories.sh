#!/usr/bin/env bash
set -euo pipefail

script="$(cd "$(dirname "$0")/../.." && pwd)/scripts/check-advisories.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
fail=0

mkdir -p "$work/bin" "$work/service" "$work/empty"
printf '<Solution>\n  <Project Path="src/A/A.csproj" />\n  <Project Path="src/B/B.csproj" />\n</Solution>\n' > "$work/service/Service.slnx"
printf '#!/usr/bin/env bash\ncat "$LISTING"\nexit "${LISTING_STATUS:-0}"\n' > "$work/bin/dotnet"
chmod +x "$work/bin/dotnet"

source='"sources": ["https://api.nuget.org/v3/index.json"]'
clean_b='{ "path": "B.csproj" }'
listing() { printf '{ "version": 1, %s, "projects": [%s] }\n' "$1" "$2"; }
vulnerable() {
  printf '{ "path": "A.csproj", "frameworks": [{ "framework": "net11.0", "%s": [{ "id": "Some.Package", "resolvedVersion": "1.2.3", "vulnerabilities": [{ "severity": "%s", "advisoryurl": "https://github.com/advisories/GHSA-aaaa" }] }] }] }' "$1" "$2"
}

expect() {
  local label="$1" expected_status="$2" expected_text="$3" status=0 output
  shift 3
  output="$("$@" 2>&1)" || status=$?
  if [[ "$status" -eq "$expected_status" ]] && grep -qF -- "$expected_text" <<<"$output"; then
    echo "OK $label"
  else
    echo "FAIL $label: exited $status, expected $expected_status naming '$expected_text': $output" >&2
    fail=1
  fi
}

check_listing() {
  local label="$1" expected_status="$2" expected_text="$3"
  cat > "$work/listing"
  expect "$label" "$expected_status" "$expected_text" \
    env PATH="$work/bin:$PATH" LISTING="$work/listing" LISTING_STATUS="${listing_status:-0}" bash "$script" "$work/service"
}

check_listing "a clean graph passes" 0 "2 projects" \
  < <(listing "$source" "{ \"path\": \"A.csproj\" }, $clean_b")
for severity in Low Moderate High Critical Unheard; do
  for kind in topLevelPackages transitivePackages; do
    check_listing "a ${severity,,} advisory in $kind fails, named" 1 "Some.Package 1.2.3: ${severity,,}, https://github.com/advisories/GHSA-aaaa" \
      < <(listing "$source" "$(vulnerable "$kind" "$severity"), $clean_b")
  done
done

unknown="its advisories are unknown"
listing_status=1 check_listing "a listing that exits non-zero fails" 1 "$unknown" \
  < <(listing "$source" "{ \"path\": \"A.csproj\" }, $clean_b")
check_listing "an empty listing fails" 1 "$unknown" </dev/null
check_listing "a listing that is not JSON fails" 1 "$unknown" <<<"error: the source could not be reached"
check_listing "a listing that leaves a project out fails" 1 "$unknown" \
  < <(listing "$source" "$clean_b")
check_listing "a listing with a problem in it fails" 1 "$unknown" \
  < <(listing "$source, \"problems\": [{ \"level\": \"error\", \"text\": \"No assets file was found\" }]" "{ \"path\": \"A.csproj\" }, $clean_b")
check_listing "a listing read from another source fails" 1 "$unknown" \
  < <(listing '"sources": ["/a/folder"]' "{ \"path\": \"A.csproj\" }, $clean_b")
check_listing "a listing in another shape fails" 1 "$unknown" \
  < <(listing "$source" "{ \"path\": \"A.csproj\", \"frameworks\": [{ \"framework\": \"net11.0\", \"topLevelPackages\": [{ \"id\": \"Some.Package\" }] }] }, $clean_b")

expect "no folder given fails" 2 "usage:" bash "$script"
expect "a folder with no solution fails" 1 "expected exactly one .slnx" bash "$script" "$work/empty"

real="$work/real"
mkdir -p "$real/App"
printf '<Solution>\n  <Project Path="App/App.csproj" />\n</Solution>\n' > "$real/Real.slnx"
printf '<configuration>\n  <packageSources>\n    <clear />\n    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />\n  </packageSources>\n</configuration>\n' > "$real/nuget.config"
real_graph() {
  printf '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>%s</ItemGroup>\n</Project>\n' "$1" > "$real/App/App.csproj"
  dotnet restore "$real/Real.slnx" --nologo >/dev/null
}
expect "a graph never restored fails" 1 "$unknown" bash "$script" "$real"
real_graph ''
expect "a real clean graph passes" 0 "1 projects" bash "$script" "$real"
real_graph '<PackageReference Include="Azure.Identity" Version="1.11.0" />'
expect "a real low advisory on a transitive package fails, named" 1 "Microsoft.Identity.Client 4.60.1: low, https://github.com/advisories/GHSA-x674-v45j-fwxw" bash "$script" "$real"
expect "a real moderate advisory fails, named" 1 "Azure.Identity 1.11.0: moderate, https://github.com/advisories/GHSA-m5vv-6r4h-3vj9" bash "$script" "$real"

exit "$fail"
