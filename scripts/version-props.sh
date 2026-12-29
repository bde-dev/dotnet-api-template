#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

[[ $# -eq 1 && "$1" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] || { echo "version-props: '${1:-}' is not a semver" >&2; exit 1; }

mkdir -p artifacts
cat > artifacts/version.props <<EOF
<Project>
  <PropertyGroup>
    <BdeDevVersion>$1</BdeDevVersion>
  </PropertyGroup>
</Project>
EOF
