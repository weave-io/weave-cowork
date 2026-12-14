#!/usr/bin/env bash
# Checks build.sh without building anything: each check copies it into a scratch repository with fetch-opencode.sh,
# dotnet and podman stubbed out, runs it, and looks at the tag it asked podman to build.
# Run: bash deploy/sandbox/build.test.sh
set -uo pipefail

BUILD="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/build.sh"
failed=0 passed=0

# Runs build.sh from a scratch repository and prints the -t argument of `podman build`, then build.sh's last line.
build_in_a_scratch_repo() {
  local repo; repo="$(mktemp -d)"
  trap 'rm -rf "$repo"' RETURN
  mkdir -p "$repo/deploy/sandbox" "$repo/bin"
  cp "$BUILD" "$repo/deploy/sandbox/build.sh"
  : > "$repo/deploy/sandbox/Containerfile"; : > "$repo/deploy/sandbox/Containerfile.claude-code"; mkdir -p "$repo/deploy/sandbox/claude-code"
  printf '#!/usr/bin/env bash\n: > "$1"\n' > "$repo/deploy/sandbox/fetch-opencode.sh"
  printf '#!/usr/bin/env bash\nexit 0\n' > "$repo/bin/dotnet"
  printf '#!/usr/bin/env bash\n[ "$1" = build ] && echo "$@" > "%s/podman-build"\nexit 0\n' "$repo" > "$repo/bin/podman"
  chmod +x "$repo/deploy/sandbox/"*.sh "$repo/bin/"*
  local out
  out="$(env -u TAG PATH="$repo/bin:$PATH" CTX="$repo/ctx" bash "$repo/deploy/sandbox/build.sh" "$@" 2>&1)" || {
    echo "build.sh exited $? and said: ${out:-nothing}"; return 1; }
  sed -E 's/.* -t ([^ ]+) .*/\1/' "$repo/podman-build"
  echo "$out" | tail -n 1
}

check() {   # check <name> <expected output> <build.sh arguments…>
  local name="$1" expected="$2"; shift 2
  local out
  if out="$(build_in_a_scratch_repo "$@")" && [ "$out" = "$expected" ]; then
    passed=$((passed + 1)); echo "ok    $name"
  else
    failed=$((failed + 1)); echo "FAIL  $name"; echo "      expected: $expected"; echo "$out" | sed 's/^/      got: /'
  fi
}

check "without --browser it builds the plain image" \
  "$(printf 'cowork-sandbox-opencode:2.4.1\nBuilt cowork-sandbox-opencode:2.4.1')"
check "with --browser it builds the -browser image" \
  "$(printf 'cowork-sandbox-opencode:2.4.1-browser\nBuilt cowork-sandbox-opencode:2.4.1-browser')" --browser

check "with --claude-code it builds the Claude Code image" \
  "$(printf 'cowork-sandbox-claude-code:2.1.341\nBuilt cowork-sandbox-claude-code:2.1.341')" --claude-code

echo "$passed passed, $failed failed"
[ "$failed" = 0 ]
