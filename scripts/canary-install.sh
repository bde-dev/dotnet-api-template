#!/usr/bin/env bash
set -euo pipefail

fail() {
  echo "canary-install: $1" >&2
  exit 1
}

[[ $# -le 1 ]] || {
  echo "usage: scripts/canary-install.sh [BdeDev.Templates version]" >&2
  exit 2
}
version="${1:-}"
owner="${GITHUB_REPOSITORY_OWNER:?canary-install: GITHUB_REPOSITORY_OWNER names no feed owner}"
: "${GITHUB_TOKEN:?canary-install: GITHUB_TOKEN is needed to read the feed}"
export GITHUB_TOKEN
feed="${CANARY_FEED:-https://nuget.pkg.github.com/$owner/index.json}"
attempts="${CANARY_ATTEMPTS:-6}"
wait_seconds="${CANARY_WAIT:-30}"

if [[ -n "$version" ]]; then
  "$(dirname "$0")/release-version.sh" any "$version"
fi
source_dir="$(mktemp -d)"
trap 'rm -rf "$source_dir"' EXIT
escaped_feed="$(sed -e 's/&/\&amp;/g' -e 's/</\&lt;/g' -e 's/>/\&gt;/g' -e 's/"/\&quot;/g' <<<"$feed")"
cat > "$source_dir/nuget.config" <<XML
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="feed" value="$escaped_feed" />
  </packageSources>
  <disabledPackageSources>
    <clear />
  </disabledPackageSources>
  <packageSourceMapping>
    <clear />
  </packageSourceMapping>
  <packageSourceCredentials>
    <feed>
      <add key="Username" value="$owner" />
      <add key="ClearTextPassword" value="%GITHUB_TOKEN%" />
    </feed>
  </packageSourceCredentials>
</configuration>
XML

package="BdeDev.Templates${version:+::$version}"
log="$source_dir/install.log"
installed=0
for ((attempt = 1; attempt <= attempts; attempt++)); do
  if (cd "$source_dir" && dotnet new install "$package") > "$log" 2>&1; then
    installed=1
    break
  fi
  cat "$log" >&2
  [[ -n "$version" ]] || break
  if ((attempt < attempts)); then
    echo "canary-install: $package is not on the feed yet; attempt $attempt of $attempts" >&2
    sleep "$wait_seconds"
  fi
done
((installed)) || fail "could not install $package from $feed alone"
cat "$log"

pack="$(grep -ioE 'bdedev\.templates@[^ ]+' "$log" | head -1 | cut -d@ -f2)" || fail "the install named no BdeDev.Templates version"
[[ -n "$pack" ]] || fail "the install named no BdeDev.Templates version"
if [[ -n "$version" && "${pack,,}" != "${version,,}" ]]; then
  fail "asked for BdeDev.Templates $version and the feed installed $pack"
fi
echo "installed pack: $pack"
if [[ -n "${GITHUB_ENV:-}" ]]; then
  echo "PACK_VERSION=$pack" >> "$GITHUB_ENV"
fi
