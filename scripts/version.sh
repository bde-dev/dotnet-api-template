#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

semver='^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$'
release_tags='v[0-9]*.[0-9]*.[0-9]*'

fail() {
  echo "version: $1" >&2
  exit 1
}

tag="${1:-}"
head="$(git rev-parse --short HEAD)"

if [[ -n "$tag" ]]; then
  [[ "$tag" == v* && "${tag#v}" =~ $semver ]] || fail "'$tag' is not a release tag of the form v<semver>"
  git tag --points-at HEAD | grep -qxF "$tag" ||
    fail "the release tag $tag is not on the commit checked out ($head); a release packs only the commit its tag names"
  version="${tag#v}"
else
  if ! nearest="$(git describe --tags --abbrev=0 --match "$release_tags" HEAD 2>/dev/null)"; then
    if [[ "$(git rev-parse --is-shallow-repository)" == true ]]; then
      fail "no release tag is reachable from $head because this clone's history stops short of the last release tag; fetch the whole history (git fetch --unshallow --tags, or fetch-depth: 0 in Actions)"
    fi
    if [[ -z "$(git tag --list "$release_tags")" ]]; then
      fail "this clone has no release tags (v<version>), so no version can be derived; fetch them (git fetch --tags)"
    fi
    fail "no release tag is reachable from $head, so no version can be derived"
  fi
  tagged="$(git rev-list -n 1 "$nearest")"
  highest="$(git -c versionsort.suffix=- tag --points-at "$tagged" --list "$release_tags" --sort=-version:refname | sed -n 1p)"
  release="${highest#v}"
  height="$(git rev-list --count "$tagged..HEAD")"
  if ((height == 0)); then
    version="$release"
  elif [[ "$release" == *-* ]]; then
    version="$release.$height"
  else
    IFS=. read -r major minor patch <<<"$release"
    version="$major.$minor.$((patch + 1))-alpha.0.$height"
  fi
fi

[[ "$version" =~ $semver ]] || fail "derived '$version', which is not a semver"

mkdir -p artifacts
cat > artifacts/version.props <<EOF
<Project>
  <PropertyGroup>
    <BdeDevVersion>$version</BdeDevVersion>
  </PropertyGroup>
</Project>
EOF

echo "$version"
