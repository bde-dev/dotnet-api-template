#!/usr/bin/env bash
set -euo pipefail

usage="usage: scripts/check-stamped-ci.sh <stamped project dir> [--breaks]"
dir="${1:?$usage}"
mode="${2:-}"
[[ -z "$mode" || "$mode" == --breaks ]] || { echo "$usage" >&2; exit 2; }
cd "$dir"

workflow=.github/workflows/ci.yml
fail=0
problem() { echo "FAIL $*" >&2; fail=1; }

[[ -f "$workflow" ]] || { echo "FAIL the stamp carries no $workflow" >&2; exit 1; }

solutions=(*.slnx)
[[ ${#solutions[@]} -eq 1 && -f "${solutions[0]}" ]] || { echo "FAIL expected exactly one .slnx in $dir" >&2; exit 1; }
name="${solutions[0]%.slnx}"
apps=(src/*/Dockerfile)
[[ ${#apps[@]} -eq 1 && -f "${apps[0]}" ]] || { echo "FAIL expected exactly one project under src/ with a Dockerfile in $dir" >&2; exit 1; }
app="$(basename "$(dirname "${apps[0]}")")"

grep -qE '^  pull_request:[[:space:]]*$' "$workflow" || problem "pull_request is not a trigger of $workflow"
if awk '
  /^  pull_request:/ { inside = 1; next }
  inside && /^[[:space:]]*$/ { next }
  inside { if ($0 ~ /^    /) filtered = 1; inside = 0 }
  END { exit !filtered }' "$workflow"; then
  problem "pull_request carries a filter, so some pull requests would get no check"
fi
grep -A1 -E '^  push:[[:space:]]*$' "$workflow" | grep -qE '^    branches: \[main\]$' || problem "push to main is not a trigger of $workflow"

permissions="$(awk '/^permissions:[[:space:]]*$/ { inside = 1; next } inside && /^[^[:space:]]/ { inside = 0 } inside' "$workflow")"
grep -qE '^  contents: read[[:space:]]*$' <<<"$permissions" || problem "no top-level permissions block granting contents: read, so the token would take the repository default"
if grep -nE ':[[:space:]]*write(-all)?[[:space:]]*$' "$workflow"; then
  problem "the workflow asks for the write permission above"
fi
foreign_secrets="$(grep -oE 'secrets\.[A-Za-z0-9_]+' "$workflow" | sort -u | grep -vx 'secrets.GITHUB_TOKEN' || true)"
[[ -z "$foreign_secrets" ]] || problem "the workflow reads a secret beyond the run's own token: $foreign_secrets"
if grep -nE 'secrets[[:space:]]*\[|secrets:[[:space:]]*inherit' "$workflow"; then
  problem "the workflow reaches secrets by the form above, which this check cannot name"
fi

image_job="$(awk '/^  image:[[:space:]]*$/ { inside = 1; print; next } inside && /^([^[:space:]]|  [^[:space:]])/ { inside = 0 } inside' "$workflow")"
[[ -n "$image_job" ]] || problem "no image job, so a broken Dockerfile would read green"
grep -qE '^[[:space:]]+(-[[:space:]]+)?uses: docker/build-push-action@' <<<"$image_job" || problem "the image job does not build with docker/build-push-action"
grep -qE "^[[:space:]]+file: src/${app//./\\.}/Dockerfile[[:space:]]*$" <<<"$image_job" || problem "the image job does not build src/$app/Dockerfile"
grep -qE '^[[:space:]]+push: false[[:space:]]*$' <<<"$image_job" || problem "the image job does not say push: false"
grep -qE '^[[:space:]]+github_token=\$\{\{ secrets\.GITHUB_TOKEN \}\}[[:space:]]*$' <<<"$image_job" || problem "the image job does not hand the run's token to the build as the github_token secret"
if grep -nE '^[[:space:]]+(-[[:space:]]+)?cache-(from|to):' "$workflow"; then
  problem "the image job keeps a layer cache above; every image build starts from scratch"
fi
if grep -nE '^[[:space:]]+(-[[:space:]]+)?(push: true|tags:|uses: docker/login-action@)' "$workflow"; then
  problem "the workflow pushes, tags or logs in to a registry above"
fi

if grep -nE '^[[:space:]]+(-[[:space:]]+)?(continue-on-error|if):' "$workflow"; then
  problem "a job or step above can be skipped, or can fail without failing the check"
fi
if grep -nE '\|\|[[:space:]]*true' "$workflow"; then
  problem "a command above swallows its own failure"
fi
if grep -nE '^[[:space:]]+(-[[:space:]]+)?run:[[:space:]]*[|>]' "$workflow"; then
  problem "a run step above spans lines, which this check cannot replay"
fi
if grep -nE '^[[:space:]]+(-[[:space:]]+)?working-directory:' "$workflow"; then
  problem "a working-directory above moves where steps run, which this check cannot replay"
fi
run_lines="$(sed -nE 's/^[[:space:]]+(-[[:space:]]+)?run:[[:space:]]+(.*)$/\2/p' "$workflow")" ||
  { echo "FAIL $workflow cannot be read" >&2; exit 1; }
steps=()
[[ -z "$run_lines" ]] || mapfile -t steps <<<"$run_lines"

has_step() { printf '%s\n' "${steps[@]}" | grep -qE "$1"; }
has_step '^bash scripts/check-pins\.sh$' || problem "no pin check step"
has_step '^dotnet restore' || problem "no restore step"
has_step '^dotnet build .*-warnaserror' || problem "no build step with warnings as errors"
has_step '^dotnet format --verify-no-changes' || problem "no format verification step"
has_step "^dotnet test .*--solution ${name//./\\.}\\.slnx" || problem "no test step naming ${name}.slnx"
[[ $fail -eq 0 ]] || exit 1

seed=""
kept=""
output="$(mktemp)"
unseed() {
  [[ -n "$seed" ]] || return 0
  if [[ -z "$kept" ]]; then
    rm -f "$seed"
  elif [[ -e "$kept" ]]; then
    rm -f "$seed"
    mv "$kept" "$seed"
  fi
  seed=""
  kept=""
}
seed_with() {
  local aside="$1.check-stamped-ci-original"
  [[ ! -L "$1" ]] || { echo "FAIL $1 is a symbolic link, and --breaks writes through none" >&2; exit 1; }
  [[ ! -e "$aside" && ! -L "$aside" ]] || { echo "FAIL $aside is in the way of keeping $1" >&2; exit 1; }
  [[ ! -e "$1" ]] || kept="$aside"
  seed="$1"
  [[ -z "$kept" ]] || mv "$seed" "$kept"
  cat > "$seed"
}
trap 'unseed; rm -f "$output"' EXIT
trap 'exit 130' INT TERM

failed=""
run_steps() {
  local filter="$1" step
  failed=""
  for step in "${steps[@]}"; do
    [[ "$step" =~ $filter ]] || continue
    echo "--- $step"
    if ! bash -euo pipefail -c "$step" 2>&1 | tee "$output"; then
      failed="$step"
      return 1
    fi
  done
}

if [[ -z "$mode" ]]; then
  run_steps '.' || { echo "FAIL a fresh stamp fails its own CI at: $failed" >&2; exit 1; }
  echo "check-stamped-ci: OK ${#steps[@]} steps pass on $name"
  exit 0
fi

expect_red() {
  local label="$1" filter="$2" expected="$3" marker="$4"
  if run_steps "$filter"; then
    problem "$label: every step passed"
  elif [[ ! "$failed" =~ $expected ]]; then
    problem "$label: went red at '$failed', expected the step matching '$expected'"
  elif ! grep -qF "$marker" "$output"; then
    problem "$label: '$failed' went red without naming '$marker', so for some other reason"
  else
    echo "OK $label went red at: $failed"
  fi
  unseed
}

seed_with "src/$app/SeededCompileError.cs" <<<"$(printf 'namespace %s;\n\ninternal static class SeededCompileError\n{\n    internal static int Value => Undefined;\n}\n' "$app")"
expect_red "a compile error" '.' '^dotnet build' 'SeededCompileError.cs'

seed_with "src/$app/SeededFormatting.cs" <<<"$(printf 'namespace %s;\ninternal static class SeededFormatting{internal const int Value=1;}\n' "$app")"
expect_red "a formatting violation" '^dotnet (restore|format)' '^dotnet format' 'SeededFormatting.cs'

seed_with "tests/$app.Tests/Infrastructure/SeededFailureTests.cs" <<<"$(printf 'namespace %s.Tests.Infrastructure;\n\npublic sealed class SeededFailureTests\n{\n    [Fact]\n    public void TheSeededTestFails() => Assert.Fail("seeded by check-stamped-ci");\n}\n' "$app")"
expect_red "a failing test" '.' '^dotnet test' 'seeded by check-stamped-ci'

seed_with "Directory.Build.targets" <<<"$(printf '<Project>\n  <ItemGroup>\n    <PackageVersion Include="Seeded.ThirdParty" Version="1.0.0" />\n  </ItemGroup>\n</Project>\n')"
expect_red "a third-party pin" '^bash scripts/check-pins' '^bash scripts/check-pins' 'Seeded.ThirdParty'

[[ $fail -eq 0 ]] || exit 1
echo "check-stamped-ci: OK each seeded break turns $name's CI red"
