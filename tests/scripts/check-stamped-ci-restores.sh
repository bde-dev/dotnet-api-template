#!/usr/bin/env bash
set -euo pipefail

script="$(cd "$(dirname "$0")/../.." && pwd)/scripts/check-stamped-ci.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
fail=0

make_stamp() {
  local dir="$1" pins="$2"
  mkdir -p "$dir/.github/workflows" "$dir/src/Fx.Api" "$dir/tests/Fx.Api.Tests/Infrastructure" "$dir/scripts" "$dir/bin"
  touch "$dir/Fx.slnx" "$dir/src/Fx.Api/Dockerfile"
  cat > "$dir/.github/workflows/ci.yml" <<'YAML'
name: ci
on:
  pull_request:
  push:
    branches: [main]
permissions:
  contents: read
jobs:
  backend:
    runs-on: ubuntu-latest
    steps:
      - run: bash scripts/check-pins.sh
      - run: dotnet restore
      - run: dotnet build -warnaserror
      - run: dotnet format --verify-no-changes
      - run: dotnet test --solution Fx.slnx
  image:
    runs-on: ubuntu-latest
    steps:
      - uses: docker/build-push-action@v6
        with:
          file: src/Fx.Api/Dockerfile
          push: false
          secrets: |
            github_token=${{ secrets.GITHUB_TOKEN }}
YAML
  cat > "$dir/bin/dotnet" <<'SH'
#!/usr/bin/env bash
[[ -n "${STUB_SLEEP:-}" && "$1" == test ]] && sleep "$STUB_SLEEP"
case "$1" in
  build) ! grep -qs Undefined src/Fx.Api/SeededCompileError.cs || { echo "SeededCompileError.cs: error"; exit 1; } ;;
  format) [[ ! -e src/Fx.Api/SeededFormatting.cs ]] || { echo "SeededFormatting.cs: whitespace"; exit 1; } ;;
  test) [[ ! -e tests/Fx.Api.Tests/Infrastructure/SeededFailureTests.cs ]] || { echo "seeded by check-stamped-ci"; exit 1; } ;;
esac
SH
  if [[ "$pins" == honest ]]; then
    printf '#!/usr/bin/env bash\n! grep -q Seeded.ThirdParty Directory.Build.targets || { echo Seeded.ThirdParty; exit 1; }\n' > "$dir/scripts/check-pins.sh"
  else
    printf '#!/usr/bin/env bash\ntrue\n' > "$dir/scripts/check-pins.sh"
  fi
  chmod +x "$dir/bin/dotnet"
  printf '<Project>\n  <PropertyGroup>\n    <Original>kept</Original>\n  </PropertyGroup>\n</Project>\n' > "$dir/Directory.Build.targets"
  printf 'namespace Fx.Api;\ninternal static class SeededCompileError;\n' > "$dir/src/Fx.Api/SeededCompileError.cs"
  (cd "$dir" && find . -type f -not -path './bin/*' -print0 | sort -z | xargs -0 sha256sum) > "$dir.before"
}

unchanged() {
  local label="$1" dir="$2" after
  if ! after="$(cd "$dir" && find . -type f -not -path './bin/*' -print0 | sort -z | xargs -0 sha256sum)"; then
    echo "FAIL $label: the target's files cannot be hashed" >&2
    fail=1
    return
  fi
  if diff - "$dir.before" <<<"$after" >/dev/null; then
    echo "OK $label: every file is as it was"
  else
    echo "FAIL $label: the target's files changed" >&2
    fail=1
  fi
}

make_stamp "$work/green" honest
PATH="$work/green/bin:$PATH" bash "$script" "$work/green" --breaks >/dev/null 2>&1 || { echo "FAIL the green run did not pass" >&2; fail=1; }
unchanged "a run where every break goes red" "$work/green"

make_stamp "$work/red" lax
if PATH="$work/red/bin:$PATH" bash "$script" "$work/red" --breaks >/dev/null 2>&1; then
  echo "FAIL a pin check that never fails passed --breaks" >&2
  fail=1
fi
unchanged "a run where a break stays green" "$work/red"

make_stamp "$work/killed" honest
STUB_SLEEP=5 PATH="$work/killed/bin:$PATH" bash "$script" "$work/killed" --breaks >/dev/null 2>&1 &
pid=$!
for _ in $(seq 50); do
  [[ -e "$work/killed/tests/Fx.Api.Tests/Infrastructure/SeededFailureTests.cs" ]] && break
  sleep 0.1
done
if [[ -e "$work/killed/tests/Fx.Api.Tests/Infrastructure/SeededFailureTests.cs" ]]; then
  kill -TERM "$pid"
  status=0
  wait "$pid" || status=$?
  if [[ "$status" -eq 130 ]]; then
    unchanged "a run interrupted mid-check" "$work/killed"
  else
    echo "FAIL the interrupted run exited $status, not 130, so it finished or died some other way" >&2
    fail=1
  fi
else
  wait "$pid" || true
  echo "FAIL the interrupt case never saw its seed land, so it proved nothing" >&2
  fail=1
fi

make_stamp "$work/linked" honest
printf "shared\n" > "$work/shared.targets"
ln -sf "$work/shared.targets" "$work/linked/Directory.Build.targets"
(cd "$work/linked" && find . -type f -not -path "./bin/*" -print0 | sort -z | xargs -0 sha256sum) > "$work/linked.before"
if PATH="$work/linked/bin:$PATH" bash "$script" "$work/linked" --breaks >/dev/null 2>&1; then
  echo "FAIL --breaks wrote through a symbolic link" >&2
  fail=1
fi
if [[ -L "$work/linked/Directory.Build.targets" && "$(cat "$work/shared.targets")" == shared ]]; then
  echo "OK a symbolic link: left in place, its target untouched"
else
  echo "FAIL a symbolic link: replaced, or its target changed" >&2
  fail=1
fi
unchanged "a run against a symbolic link" "$work/linked"

make_stamp "$work/hard" honest
printf "shared\n" > "$work/hard-shared.targets"
ln -f "$work/hard-shared.targets" "$work/hard/Directory.Build.targets"
(cd "$work/hard" && find . -type f -not -path "./bin/*" -print0 | sort -z | xargs -0 sha256sum) > "$work/hard.before"
PATH="$work/hard/bin:$PATH" bash "$script" "$work/hard" --breaks >/dev/null 2>&1 || { echo "FAIL the hard-linked run did not pass" >&2; fail=1; }
if [[ "$(cat "$work/hard-shared.targets")" == shared && "$work/hard-shared.targets" -ef "$work/hard/Directory.Build.targets" ]]; then
  echo "OK a hard link: its other path untouched and still the same file"
else
  echo "FAIL a hard link: its other path changed, or the link was broken" >&2
  fail=1
fi
unchanged "a run against a hard link" "$work/hard"

make_stamp "$work/stray" honest
awk '/^  image:/ { print; print "    runs-on: ubuntu-latest"; print "    steps:"; print "      - uses: actions/checkout@v4"; skip = 1; next } skip && /^  [^ ]/ { skip = 0 } !skip' "$work/stray/.github/workflows/ci.yml" > "$work/stray.yml"
sed -i 's|^      - run: dotnet test --solution Fx.slnx$|      - run: dotnet test --solution Fx.slnx\n      - uses: docker/build-push-action@v6\n        with:\n          file: src/Fx.Api/Dockerfile\n          push: false\n          secrets: \|\n            github_token=${{ secrets.GITHUB_TOKEN }}|' "$work/stray.yml"
mv "$work/stray.yml" "$work/stray/.github/workflows/ci.yml"
stray_status=0
stray_output="$(PATH="$work/stray/bin:$PATH" bash "$script" "$work/stray" 2>&1)" || stray_status=$?
if [[ "$stray_status" -ne 0 ]] && grep -q "the image job does not build with docker/build-push-action" <<<"$stray_output"; then
  echo "OK an image job that builds nothing is refused, though another job builds"
else
  echo "FAIL an image job that builds nothing passed because another job builds" >&2
  fail=1
fi

make_stamp "$work/moved" honest
sed -i 's|^    runs-on: ubuntu-latest$|    runs-on: ubuntu-latest\n    defaults:\n      run:\n        working-directory: src/Fx.Api|' "$work/moved/.github/workflows/ci.yml"
moved_status=0
moved_output="$(PATH="$work/moved/bin:$PATH" bash "$script" "$work/moved" 2>&1)" || moved_status=$?
if [[ "$moved_status" -ne 0 ]] && grep -q "working-directory above moves where steps run" <<<"$moved_output"; then
  echo "OK a working-directory the replay cannot follow is refused"
else
  echo "FAIL a working-directory passed, so the replay ran steps from the wrong place" >&2
  fail=1
fi

for count in none two; do
  make_stamp "$work/$count" honest
  if [[ "$count" == none ]]; then
    rm "$work/$count/src/Fx.Api/Dockerfile"
  else
    mkdir -p "$work/$count/src/Fx.Worker"
    touch "$work/$count/src/Fx.Worker/Dockerfile"
  fi
  count_status=0
  count_output="$(PATH="$work/$count/bin:$PATH" bash "$script" "$work/$count" 2>&1)" || count_status=$?
  if [[ "$count_status" -ne 0 ]] && grep -q "exactly one project under src/ with a Dockerfile" <<<"$count_output"; then
    echo "OK a stamp with $count Dockerfiles is refused"
  else
    echo "FAIL a stamp with $count Dockerfiles passed, so nothing says which project is the app" >&2
    fail=1
  fi
done

exit "$fail"
