#!/usr/bin/env bash
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
reports="$(realpath -m "${1:?usage: tests/zap/scan.sh <folder for the reports>}")"

host=stamp.example.test
port=18443
target="https://$host:$port"
generator=Microsoft.Extensions.ApiDescription.Server

work="$(mktemp -d -p /var/tmp)"
service=""
scanner="zap-$$"
cleanup() {
  local status=$?
  [[ -z "$service" ]] || kill "$service" 2>/dev/null || true
  docker rm --force "$scanner" > /dev/null 2>&1 || true
  cp -R "$work/report/." "$reports/" || { echo "zap: the report could not be copied to $reports" >&2; status=1; }
  rm -rf "$work"
  exit "$status"
}
mkdir -p "$reports" "$work/report"
chmod 777 "$work/report"
trap cleanup EXIT
fail() {
  echo "zap: $1" >&2
  exit 1
}

docker build --quiet --tag bdedev-zap "$here" > "$work/image.log" 2>&1 &
image=$!

"$root/scripts/pack.sh" > "$work/pack.log" 2>&1 || { cat "$work/pack.log" >&2; fail "the packages did not pack"; }

export DOTNET_CLI_HOME="$work/home" NUGET_PACKAGES="$root/obj/packages" LOCAL_SHIPPING_PATH="$root/artifacts"
export RestoreConfigFile="$root/tests/BdeDev.Templates.Tests/Infrastructure/TemplateSandbox/nuget.config"
stamp="$work/stamp"
dotnet new install "$root"/artifacts/BdeDev.Templates.*.nupkg > /dev/null
dotnet new bde-webapi -n Scanned -o "$stamp" > /dev/null

pin="$(grep -F "Include=\"$generator\"" "$root/Directory.Packages.props")" || fail "Directory.Packages.props pins no $generator"
sed "s|<ItemGroup>|&\n    $pin|" "$here/OpenApiDocument.targets" > "$stamp/Directory.Build.targets"
dotnet build "$stamp/src/Scanned.Api" -c Release -warnaserror -p:OpenApiDocumentsDirectory="$work/openapi" > "$work/build.log" || { cat "$work/build.log" >&2; fail "the stamp did not build"; }
[[ -f "$work/openapi/Scanned.Api.json" ]] || fail "the build wrote no OpenAPI document"
cp "$here/rules.tsv" "$work/report/rules.tsv"

openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj "/CN=$host" -keyout "$work/key.pem" -out "$work/cert.pem" 2> /dev/null
(
  cd "$stamp/src/Scanned.Api"
  ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS="https://127.0.0.1:$port" \
    ASPNETCORE_Kestrel__Certificates__Default__Path="$work/cert.pem" \
    ASPNETCORE_Kestrel__Certificates__Default__KeyPath="$work/key.pem" \
    HttpFloor__RequestsPerMinutePerAddress=2147483647 \
    exec dotnet bin/Release/net*/Scanned.Api.dll
) > "$work/report/service.log" 2>&1 &
service=$!
request() { curl --silent --insecure --max-time 5 --resolve "$host:$port:127.0.0.1" "$@"; }
for _ in $(seq 60); do
  ! request --fail --output /dev/null "$target/health/live" || break
  kill -0 "$service" 2> /dev/null || { cat "$work/report/service.log" >&2; fail "the stamp did not start"; }
  sleep 0.5
done
headers="$(request --head "$target/todos")" || fail "the stamp does not answer"
grep -qi '^strict-transport-security:' <<<"$headers" || fail "the stamp is not running as Production over HTTPS: it sends no Strict-Transport-Security"

created="$(request --json '{"title":"Scanned"}' "$target/todos" | jq -er .id)" || fail "the stamp created no todo for the scan to ask for"
jq --arg id "$created" '(.paths[][].parameters[]? | select(.schema.format == "uuid")).example = $id' "$work/openapi/Scanned.Api.json" > "$work/report/openapi.json"

wait "$image" || { cat "$work/image.log" >&2; fail "the scanner's image did not build"; }
before="$(wc -l < "$work/report/service.log")"
status=0
docker run --rm --name "$scanner" --network host --add-host "$host:127.0.0.1" --volume "$work/report:/zap/wrk" bdedev-zap \
  zap-api-scan.py -t openapi.json -f openapi -O "$target" -c rules.tsv -z "-silent -Xmx512m" -J zap.json -r zap.html || status=$?

case "$status" in
  0) ;;
  1 | 2) fail "an alert not on tests/zap/rules.tsv fails the scan; the report names it" ;;
  *) fail "the scanner stopped with $status before it finished" ;;
esac
scanned="$(tail -n "+$((before + 1))" "$work/report/service.log" | grep -oE 'HTTP (GET|POST|PUT) /todos[^ ]* responded 2[0-9]{2}' | sort -u)" || fail "no request in the scan reached a handler"
for answer in "HTTP GET /todos responded 200" "HTTP POST /todos responded 201" "HTTP GET /todos/$created responded 200" "HTTP PUT /todos/$created/complete responded 204"; do
  grep -qxF "$answer" <<<"$scanned" || fail "no request in the scan got '$answer', so that operation was never attacked"
done
echo "zap: every operation was scanned, and no alert is outside tests/zap/rules.tsv"
