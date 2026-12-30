#!/usr/bin/env bash
set -euo pipefail

[[ $# -eq 2 ]] || {
  echo "usage: scripts/canary-telemetry.sh <stamped project dir> <service.name the stamp reports>" >&2
  exit 2
}
cd "$1"
service_name="$2"
attempts="${TELEMETRY_ATTEMPTS:-60}"
wait_seconds="${TELEMETRY_WAIT:-1}"

run_id="$(cat /proc/sys/kernel/random/uuid)"
export COMPOSE_PROJECT_NAME="canary-telemetry-$run_id"
export DISCORD_TOKEN=not-a-token
export DISCORD_GUILD_ID=123456789012345678

fail() {
  echo "canary-telemetry: $1" >&2
  docker compose logs --no-color --tail 60 >&2 || true
  exit 1
}

signals_received() {
  docker compose logs --no-color --no-log-prefix collector | awk -v wanted="     -> service.name: Str($service_name)" '
    /(^|\t)ResourceSpans #[0-9]+$/ { signal = "traces"; next }
    /(^|\t)ResourceMetrics #[0-9]+$/ { signal = "metrics"; next }
    /(^|\t)ResourceLog #[0-9]+$/ { signal = "logs"; next }
    /^Resource attributes:$/ { in_resource = 1; next }
    in_resource && !/^     -> / { in_resource = 0; signal = "" }
    in_resource && signal != "" && $0 == wanted { seen[signal] = 1 }
    END { for (signal in seen) print signal }
  ' | sort
}

app="$(docker compose config --format json | jq -r '.services | to_entries[] | select(.value.build) | .key')" || fail "compose.yaml in $1 could not be read"
[[ "$app" =~ ^[a-z0-9_-]+$ ]] || fail "expected one service that compose.yaml builds, found: ${app:-none}"

trap 'docker compose down --volumes --remove-orphans --rmi local >/dev/null 2>&1 || true' EXIT
docker compose up --detach --build || fail "docker compose up failed"

container="$(docker compose ps --all --quiet "$app")"
address="$(docker inspect --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$container")" || fail "the $app container could not be inspected"
answered=0
for ((attempt = 1; attempt <= attempts; attempt++)); do
  if curl --silent --fail --max-time 5 --output /dev/null "http://$address:8080/health/live"; then
    answered=1
    break
  fi
  sleep "$wait_seconds"
done
((answered)) || fail "$app never answered /health/live"

docker compose stop "$app" || fail "$app could not be stopped, so what it had buffered may not have been sent"

expected="logs metrics traces"
received=""
for ((attempt = 1; attempt <= attempts; attempt++)); do
  received="$(signals_received | paste -sd' ' -)"
  [[ "$received" != "$expected" ]] || break
  sleep "$wait_seconds"
done
[[ "$received" == "$expected" ]] || fail "the collector's debug output holds, under service.name $service_name, only: ${received:-nothing}; wanted $expected"
echo "canary-telemetry: the collector received $received from $app under service.name $service_name"
